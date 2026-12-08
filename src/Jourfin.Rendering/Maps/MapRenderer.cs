using Jourfin.Geo;
using Jourfin.Templates;
using SkiaSharp;

namespace Jourfin.Rendering.Maps;

/// <summary>
/// Draws maps from the bundled Natural Earth data in a declarative style (docs/GEO.md §8): the same call for the
/// app's map views, bitmaps and later the pages of outputs. Deterministic for a given scene.
/// </summary>
public static class MapRenderer
{
    private static readonly string[] AreaLayers = ["land", "lakes"];
    private static readonly string[] LineLayers = ["rivers", "coastline", "regions", "borders"];

    /// <summary>The camera that shows <paramref name="bounds"/> in a viewport, with padding in pixels.</summary>
    /// <param name="bounds">What to show.</param>
    /// <param name="width">Viewport width in pixels.</param>
    /// <param name="height">Viewport height in pixels.</param>
    /// <param name="padding">Free space on every side in pixels.</param>
    /// <param name="projection">The projection; Mercator by default.</param>
    public static MapCamera Fit(GeoBounds bounds, int width, int height, double padding = 24, IProjection? projection = null)
    {
        projection ??= Projections.Mercator;
        var (x0, y0) = projection.Forward(bounds.North, bounds.West);
        var (x1, y1) = projection.Forward(bounds.South, bounds.East);
        var (cx, cy) = ((x0 + x1) / 2, (y0 + y1) / 2);
        var spanX = Math.Max(Math.Abs(x1 - x0), 1e-9);
        var spanY = Math.Max(Math.Abs(y1 - y0), 1e-9);
        var world = Math.Min((width - 2 * padding) / spanX, (height - 2 * padding) / spanY);
        var zoom = Math.Clamp(Math.Log2(Math.Max(world, 1) / 256), MapCamera.MinZoom, MapCamera.MaxZoom);
        var center = projection.Inverse(cx, cy);
        return new MapCamera(center with { Longitude = Geodesy.Normalize(center.Longitude) }, zoom);
    }

    /// <summary>The pixel position of a point in a scene; longitudes are taken in the world copy nearest the centre.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="point">The point.</param>
    public static SKPoint ToScreen(MapScene scene, GeoPoint point)
    {
        var lon = Geodesy.Unwrap([scene.Camera.Center.Longitude, point.Longitude]).Last();
        var (x, y) = scene.Projection.Forward(point.Latitude, lon);
        var (cx, cy) = scene.Projection.Forward(scene.Camera.Center.Latitude, scene.Camera.Center.Longitude);
        var world = WorldPixels(scene.Camera.Zoom);
        return new SKPoint((float)((x - cx) * world + scene.Width / 2.0), (float)((y - cy) * world + scene.Height / 2.0));
    }

    /// <summary>The position under a pixel of a scene.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="pixel">The pixel.</param>
    public static GeoPoint FromScreen(MapScene scene, SKPoint pixel)
    {
        var (cx, cy) = scene.Projection.Forward(scene.Camera.Center.Latitude, scene.Camera.Center.Longitude);
        var world = WorldPixels(scene.Camera.Zoom);
        var p = scene.Projection.Inverse(cx + (pixel.X - scene.Width / 2.0) / world, cy + (pixel.Y - scene.Height / 2.0) / world);
        return p with { Longitude = Geodesy.Normalize(p.Longitude) };
    }

    /// <summary>The camera moved by a number of pixels; positive values move the view east and south.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="dx">Pixels east.</param>
    /// <param name="dy">Pixels south.</param>
    public static MapCamera Pan(MapScene scene, double dx, double dy)
    {
        var center = FromScreen(scene, new SKPoint((float)(scene.Width / 2.0 + dx), (float)(scene.Height / 2.0 + dy)));
        return scene.Camera with { Center = center with { Latitude = Math.Clamp(center.Latitude, -84, 84) } };
    }

    /// <summary>The camera zoomed by <paramref name="delta"/> levels, keeping the position under <paramref name="anchor"/> in place.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="delta">Levels in (positive) or out (negative).</param>
    /// <param name="anchor">The pixel that stays put; the centre when null.</param>
    public static MapCamera ZoomAt(MapScene scene, double delta, SKPoint? anchor = null)
    {
        var zoom = Math.Clamp(scene.Camera.Zoom + delta, MapCamera.MinZoom, MapCamera.MaxZoom);
        var at = anchor ?? new SKPoint(scene.Width / 2f, scene.Height / 2f);
        var fixedPoint = FromScreen(scene, at);
        var (fx, fy) = scene.Projection.Forward(fixedPoint.Latitude, Geodesy.Unwrap([scene.Camera.Center.Longitude, fixedPoint.Longitude]).Last());
        var world = WorldPixels(zoom);
        var center = scene.Projection.Inverse(fx - (at.X - scene.Width / 2.0) / world, fy - (at.Y - scene.Height / 2.0) / world);
        return new MapCamera(center with { Longitude = Geodesy.Normalize(center.Longitude), Latitude = Math.Clamp(center.Latitude, -84, 84) }, zoom);
    }

    /// <summary>The whole world's width in pixels at a zoom.</summary>
    /// <param name="zoom">The zoom.</param>
    public static double WorldPixels(double zoom) => 256 * Math.Pow(2, zoom);

    /// <summary>Which Natural Earth scale the data comes from at a zoom: coarse for the world, detailed close up.</summary>
    /// <param name="zoom">The zoom.</param>
    public static int ScaleAt(double zoom) => zoom < 2.5 ? 110 : zoom < 5.5 ? 50 : 10;

    /// <summary>Draws a scene onto a canvas, filling (0, 0, width, height).</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="scene">The scene.</param>
    /// <returns>Whether a style drawn from tiles found any.</returns>
    public static bool Draw(SKCanvas canvas, MapScene scene)
    {
        var view = new View(scene);
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, scene.Width, scene.Height));
        // A rectangle, not a clear: under a tilted map's perspective the plane keeps its edges.
        using (var ground = new SKPaint { Color = Color(scene, scene.Style.Background) ?? SKColors.White })
        {
            canvas.DrawRect(new SKRect(0, 0, scene.Width, scene.Height), ground);
        }
        var data = MapData.Default;
        var scale = ScaleAt(scene.Camera.Zoom);
        var vector = scene.Style.Vector.Count > 0;
        var online = scene.Style.Tiles is not null;
        var tilesDrawn = false;
        List<VectorName>? names = null;
        if (vector)
        {
            // Drawn by Jourfin from the vector tiles at hand; their names go on top of the overlays.
            if (scene.VectorTiles is { } source) (tilesDrawn, names) = DrawVector(canvas, view, source);
        }
        else if (online)
        {
            // The tiles carry land, water, roads and names; only the overlays are drawn on top.
            if (scene.Tiles is { } tiles) DrawTiles(canvas, view, tiles);
        }
        else
        {
            foreach (var name in AreaLayers) DrawLayer(canvas, view, data, name, scale);
            foreach (var name in LineLayers) DrawLayer(canvas, view, data, name, scale);
        }
        foreach (var line in scene.Lines) DrawLine(canvas, view, line);
        foreach (var marker in scene.Markers) DrawMarker(canvas, view, marker);
        if (scene.Labels && !online) DrawLabels(canvas, view, data, scale);
        if (scene.Labels && names is not null) DrawVectorNames(canvas, view, names);
        if (scene.Credit) DrawAttribution(canvas, view, Credit(scene, tilesDrawn));
        canvas.Restore();
        return tilesDrawn;
    }

    private static string? Credit(MapScene scene, bool tilesDrawn) =>
        scene.Style.Vector.Count > 0 ? (tilesDrawn ? scene.Style.Attribution : null) : scene.Style.Tiles is not null ? scene.Tiles?.Attribution : scene.Style.Attribution;

    /// <summary>Draws only a scene's credit in its bottom right, as a tilted map does over its plane.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="scene">The scene, sized as the frame.</param>
    /// <param name="tilesDrawn">Whether tiles were drawn, for styles that credit them.</param>
    public static void DrawCredit(SKCanvas canvas, MapScene scene, bool tilesDrawn) => DrawAttribution(canvas, new View(scene), Credit(scene, tilesDrawn));

    /// <summary>Renders a scene into a new bitmap.</summary>
    /// <param name="scene">The scene.</param>
    public static SKBitmap Render(MapScene scene)
    {
        var bitmap = new SKBitmap(new SKImageInfo(scene.Width, scene.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        Draw(canvas, scene);
        return bitmap;
    }

    private static SKColor? Color(MapScene scene, string? value) =>
        scene.Theme.Resolve(value) is { } hex && SKColor.TryParse(hex, out var c) ? c : null;

    private static float Points(MapScene scene, double pt) => (float)(pt * scene.PixelsPerPoint);

    private static void DrawLayer(SKCanvas canvas, View view, MapData data, string name, int scale)
    {
        if (!view.Scene.Style.Layers.TryGetValue(name, out var style) || !style.VisibleAt(view.Scene.Camera.Zoom)) return;
        var layer = data.Layer(name, scale);
        if (layer is null) return;
        var fill = Color(view.Scene, style.Fill);
        var stroke = Color(view.Scene, style.Stroke);
        if (fill is null && stroke is null) return;
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        foreach (var offset in view.Copies)
        {
            foreach (var feature in layer.Features)
            {
                if (!view.Intersects(feature, offset)) continue;
                foreach (var part in feature.Parts) view.Append(path, part, offset, close: layer.Geometry == MapGeometry.Polygon);
            }
        }
        if (layer.Geometry == MapGeometry.Polygon && fill is { } f)
        {
            using var paint = new SKPaint { Color = f, IsAntialias = true, Style = SKPaintStyle.Fill };
            canvas.DrawPath(path, paint);
        }
        // Areas cut into grid cells (land everywhere, lakes at 1:10m) are never outlined: their cell edges are not shores.
        // Lines are stroked, and so are the uncut lakes of the coarser scales.
        if (stroke is { } s && (layer.Geometry == MapGeometry.Line || name == "lakes" && layer.Scale != 10))
        {
            using var paint = Stroke(view.Scene, s, style.WidthPt, style.Dash);
            canvas.DrawPath(path, paint);
        }
    }

    private static SKPaint Stroke(MapScene scene, SKColor color, double widthPt, IReadOnlyList<double> dash)
    {
        var width = Points(scene, widthPt);
        var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        if (dash.Count > 0) paint.PathEffect = SKPathEffect.CreateDash([.. dash.Select(d => (float)(d * width))], 0);
        return paint;
    }

    private static void DrawLine(SKCanvas canvas, View view, MapLine line)
    {
        if (line.Points.Count < 2) return;
        var key = line.Kind switch
        {
            MapLineKind.Interpolated => "path_interpolated",
            MapLineKind.Inferred => "path_inferred",
            MapLineKind.Manual => "path_manual",
            MapLineKind.Leg => "legs",
            _ => "track",
        };
        if (!view.Scene.Style.Layers.TryGetValue(key, out var style) && !view.Scene.Style.Layers.TryGetValue("track", out style)) return;
        if (Color(view.Scene, line.Color ?? style.Stroke) is not { } color) return;
        var points = line.Kind == MapLineKind.Leg && line.Points.Count == 2
            ? Geodesy.GreatCircle(line.Points[0], line.Points[1], 96)
            : line.Points;
        var lons = Geodesy.Unwrap(points.Select(p => p.Longitude)).ToList();
        using var path = new SKPath();
        foreach (var offset in view.Copies)
        {
            for (var i = 0; i < points.Count; i++)
            {
                var p = view.Project(points[i].Latitude, lons[i] + offset * 360);
                if (i == 0) path.MoveTo(p);
                else path.LineTo(p);
            }
        }
        using var paint = Stroke(view.Scene, color, style.WidthPt, style.Dash);
        canvas.DrawPath(path, paint);
    }

    private static void DrawMarker(SKCanvas canvas, View view, MapMarker marker)
    {
        if (!view.Scene.Style.Layers.TryGetValue("media_markers", out var style) || Color(view.Scene, style.Fill) is not { } color) return;
        var r = Points(view.Scene, style.SizePt) / 2 + 1;
        foreach (var offset in view.Copies)
        {
            var p = view.Project(marker.At.Latitude, view.Near(marker.At.Longitude) + offset * 360);
            using var ring = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Fill };
            canvas.DrawCircle(p, r + 1.5f, ring);
            using var dot = new SKPaint { Color = color, IsAntialias = true, Style = marker.Inferred ? SKPaintStyle.Stroke : SKPaintStyle.Fill, StrokeWidth = 1.6f };
            canvas.DrawCircle(p, marker.Inferred ? r - 0.8f : r, dot);
            if (marker.Thumbnail is { } image) DrawThumbnail(canvas, view, image, p, r);
        }
    }

    /// <summary>A photo above its point: a small square, cropped to fill, with a white frame and a stem.</summary>
    private static void DrawThumbnail(SKCanvas canvas, View view, SKImage image, SKPoint at, float dotRadius)
    {
        var size = Points(view.Scene, 22);
        var frame = Points(view.Scene, 1.5);
        var box = SKRect.Create(at.X - size / 2, at.Y - dotRadius - 3 - size, size, size);
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 40), IsAntialias = true };
        canvas.DrawRoundRect(new SKRoundRect(SKRect.Inflate(box, frame + 0.8f, frame + 0.8f), 3), shadow);
        canvas.DrawRoundRect(new SKRoundRect(SKRect.Inflate(box, frame, frame), 3), white);
        using var stem = new SKPaint { Color = SKColors.White, StrokeWidth = frame, IsAntialias = true };
        canvas.DrawLine(at.X, box.Bottom + frame, at.X, at.Y - dotRadius, stem);
        var side = Math.Min(image.Width, image.Height);
        var source = SKRect.Create((image.Width - side) / 2f, (image.Height - side) / 2f, side, side);
        canvas.Save();
        canvas.ClipRoundRect(new SKRoundRect(box, 2), antialias: true);
        canvas.DrawImage(image, source, box, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.Restore();
    }

    private static void DrawLabels(SKCanvas canvas, View view, MapData data, int scale)
    {
        var taken = new List<SKRect>();
        var zoom = view.Scene.Camera.Zoom;
        if (view.Scene.Style.Layers.TryGetValue("country_labels", out var countryStyle) && countryStyle.VisibleAt(zoom) && data.Layer("countries", 50) is { } countries)
        {
            foreach (var feature in countries.Features.OrderBy(f => double.TryParse(countries.Property(f, "min_label"), System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 99))
            {
                if (!double.TryParse(countries.Property(feature, "min_label"), System.Globalization.CultureInfo.InvariantCulture, out var minLabel) || minLabel > zoom + 1.5) continue;
                if (!double.TryParse(countries.Property(feature, "label_x"), System.Globalization.CultureInfo.InvariantCulture, out var lx) ||
                    !double.TryParse(countries.Property(feature, "label_y"), System.Globalization.CultureInfo.InvariantCulture, out var ly)) continue;
                var name = view.Scene.Language == "de" ? countries.Property(feature, "name_de") ?? countries.Property(feature, "name") : countries.Property(feature, "name");
                if (name is not null) Label(canvas, view, countryStyle, name, new GeoPoint(ly, lx), taken, semiBold: true, dot: false);
            }
        }
        if (view.Scene.Style.Layers.TryGetValue("place_labels", out var placeStyle) && placeStyle.VisibleAt(zoom) && data.Layer("places", 10) is { } places)
        {
            var limit = (int)Math.Floor(zoom * 1.4 - 4);
            var shown = places.Features
                .Select(f => (f, rank: int.TryParse(places.Property(f, "scalerank"), out var r) ? r : 10))
                .Where(x => x.rank <= limit)
                .OrderBy(x => x.rank).ThenByDescending(x => double.TryParse(places.Property(x.f, "pop_max"), System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 0);
            foreach (var (feature, _) in shown)
            {
                var at = new GeoPoint(feature.South * MapData.Quantum, feature.West * MapData.Quantum);
                var name = view.Scene.Language == "de" ? places.Property(feature, "name_de") ?? places.Property(feature, "name") : places.Property(feature, "name");
                if (name is not null) Label(canvas, view, placeStyle, name, at, taken, semiBold: false, dot: true);
            }
        }
    }

    private static void Label(SKCanvas canvas, View view, LayerStyle style, string text, GeoPoint at, List<SKRect> taken, bool semiBold, bool dot) =>
        Label(canvas, view, style, text, view.Project(at.Latitude, view.Near(at.Longitude)), taken, semiBold, dot);

    private static void Label(SKCanvas canvas, View view, LayerStyle style, string text, SKPoint anchor, List<SKRect> taken, bool semiBold, bool dot)
    {
        if (Color(view.Scene, style.Text) is not { } color) return;
        using var font = new SKFont(semiBold ? Fonts.SemiBold : Fonts.Regular, Points(view.Scene, style.SizePt));
        var width = font.MeasureText(text);
        var x = dot ? anchor.X + 5 : anchor.X - width / 2;
        var y = dot ? anchor.Y + font.Size / 3 : anchor.Y;
        var box = new SKRect(x - 2, y - font.Size, x + width + 2, y + font.Size * 0.35f);
        // Only labels that fit whole: a name cut at the edge reads as another name.
        if (box.Left < 2 || box.Right > view.Scene.Width - 2 || box.Top < 2 || box.Bottom > view.Scene.Height - 2) return;
        if (taken.Any(t => t.IntersectsWith(box))) return;
        taken.Add(box);
        if (Color(view.Scene, style.Halo) is { } halo)
        {
            using var haloPaint = new SKPaint { Color = halo, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.6f, StrokeJoin = SKStrokeJoin.Round };
            canvas.DrawText(text, x, y, font, haloPaint);
        }
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        if (dot) canvas.DrawCircle(anchor, 2.2f, paint);
        canvas.DrawText(text, x, y, font, paint);
    }

    private static void DrawAttribution(SKCanvas canvas, View view, string? text)
    {
        if (text is not { Length: > 0 } || !view.Scene.Style.Layers.TryGetValue("attribution", out var style) || Color(view.Scene, style.Text) is not { } color) return;
        using var font = new SKFont(Fonts.Regular, Points(view.Scene, style.SizePt));
        var width = font.MeasureText(text);
        var x = view.Scene.Width - width - 6;
        var y = view.Scene.Height - 6;
        if (view.Scene.Style.Tiles is not null)
        {
            // On tiles the credit sits on a plate, so it is always readable; a printed one is dark on light either way.
            using var plate = new SKPaint { Color = new SKColor(255, 255, 255, 200), IsAntialias = true };
            canvas.DrawRect(new SKRect(x - 4, y - font.Size, view.Scene.Width, view.Scene.Height), plate);
            color = new SKColor(40, 40, 40);
        }
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, x, y, font, paint);
    }

    /// <summary>
    /// Draws the raster tiles that cover the view, at the zoom nearest the camera's. A tile not at hand yet is drawn from
    /// a parent tile, scaled up, while it loads.
    /// </summary>
    private static void DrawTiles(SKCanvas canvas, View view, IMapTileSource tiles)
    {
        if (view.Scene.Projection != Projections.Mercator) return;
        var zoom = Math.Clamp((int)Math.Round(view.Scene.Camera.Zoom), 0, tiles.MaxZoom);
        var count = 1 << zoom;
        var size = view.World / count;
        var x0 = (int)Math.Floor(view.OriginX / size);
        var x1 = (int)Math.Floor((view.OriginX + view.Scene.Width) / size);
        var y0 = Math.Max(0, (int)Math.Floor(view.OriginY / size));
        var y1 = Math.Min(count - 1, (int)Math.Floor((view.OriginY + view.Scene.Height) / size));
        using var paint = new SKPaint { IsAntialias = false };
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        for (var ty = y0; ty <= y1; ty++)
        {
            for (var tx = x0; tx <= x1; tx++)
            {
                var wrapped = ((tx % count) + count) % count;
                var target = SKRect.Create((float)(tx * size - view.OriginX), (float)(ty * size - view.OriginY), (float)size, (float)size);
                if (tiles.Tile(zoom, wrapped, ty) is { } image)
                {
                    canvas.DrawImage(image, target, sampling, paint);
                    continue;
                }
                // A coarser tile stands in, cut to this one's part, until it arrives.
                for (var up = 1; up <= 3 && zoom - up >= 0; up++)
                {
                    var factor = 1 << up;
                    if (tiles.Tile(zoom - up, wrapped / factor, ty / factor) is not { } parent) continue;
                    var part = (float)parent.Width / factor;
                    var source = SKRect.Create(wrapped % factor * part, ty % factor * part, part, part);
                    canvas.DrawImage(parent, source, target, sampling, paint);
                    break;
                }
            }
        }
    }

    /// <summary>A name from a vector tile, placed after the overlays.</summary>
    private sealed record VectorName(VectorLayerStyle Style, string Text, SKPoint At, int Rank);

    /// <summary>The tiles that cover a scene at the zoom its detail asks for: zoom, column (wrapped) and row.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="maxZoom">The server's highest zoom.</param>
    public static IReadOnlyList<(int Zoom, int X, int Y)> VectorTilesFor(MapScene scene, int maxZoom)
    {
        if (scene.Projection != Projections.Mercator) return [];
        var view = new View(scene);
        var (zoom, x0, x1, y0, y1, count, _) = TileRange(view, maxZoom);
        var list = new List<(int, int, int)>();
        for (var ty = y0; ty <= y1; ty++)
        {
            for (var tx = x0; tx <= x1; tx++) list.Add((zoom, ((tx % count) + count) % count, ty));
        }
        return [.. list.Distinct()];
    }

    private static (int Zoom, int X0, int X1, int Y0, int Y1, int Count, double Size) TileRange(View view, int maxZoom)
    {
        var zoom = Math.Clamp((int)Math.Round(view.Scene.DetailZoom), 0, maxZoom);
        var count = 1 << zoom;
        var size = view.World / count;
        var x0 = (int)Math.Floor(view.OriginX / size);
        var x1 = (int)Math.Floor((view.OriginX + view.Scene.Width) / size);
        var y0 = Math.Max(0, (int)Math.Floor(view.OriginY / size));
        var y1 = Math.Min(count - 1, (int)Math.Floor((view.OriginY + view.Scene.Height) / size));
        return (zoom, x0, x1, y0, y1, count, size);
    }

    /// <summary>
    /// Draws a vector style's areas and lines from the tiles at hand, layer by layer across the tiles, each tile clipped
    /// to its square so the tiles' overlapping margins are not drawn twice. Returns whether any tile was there, and the
    /// names to place later.
    /// </summary>
    private static (bool Drawn, List<VectorName> Names) DrawVector(SKCanvas canvas, View view, IVectorTileSource source)
    {
        var scene = view.Scene;
        var names = new List<VectorName>();
        if (scene.Projection != Projections.Mercator) return (false, names);
        var (zoom, x0, x1, y0, y1, count, size) = TileRange(view, source.MaxZoom);
        var tiles = new List<(VectorTile Tile, SKRect Box)>();
        for (var ty = y0; ty <= y1; ty++)
        {
            for (var tx = x0; tx <= x1; tx++)
            {
                if (source.Tile(zoom, ((tx % count) + count) % count, ty) is { } tile)
                {
                    tiles.Add((tile, SKRect.Create((float)(tx * size - view.OriginX), (float)(ty * size - view.OriginY), (float)size, (float)size)));
                }
            }
        }
        if (tiles.Count == 0) return (false, names);
        var detail = scene.DetailZoom;
        var rank = 0;
        foreach (var style in scene.Style.Vector)
        {
            rank++;
            if (!style.VisibleAt(detail)) continue;
            if (style.Type == "symbol")
            {
                foreach (var (tile, box) in tiles)
                {
                    if (!tile.Layers.TryGetValue(style.SourceLayer, out var layer)) continue;
                    foreach (var feature in layer.Features)
                    {
                        if (!style.Accepts(feature.Text) || Name(feature, style, scene.Language) is not { } text) continue;
                        var at = feature.Geometry == VectorGeometry.Point ? feature.Parts.FirstOrDefault()?.FirstOrDefault() : Middle(feature);
                        if (at is not { } p) continue;
                        if (p.X < 0 || p.Y < 0 || p.X > layer.Extent || p.Y > layer.Extent) continue;
                        names.Add(new VectorName(style, text, new SKPoint(box.Left + p.X * box.Width / layer.Extent, box.Top + p.Y * box.Height / layer.Extent), rank));
                    }
                }
                continue;
            }
            var fill = style.Type == "fill" ? Color(scene, style.Fill) : null;
            var stroke = Color(scene, style.Stroke);
            if (fill is null && stroke is null) continue;
            using var fillPaint = fill is { } fc ? new SKPaint { Color = fc, IsAntialias = true, Style = SKPaintStyle.Fill } : null;
            using var strokePaint = stroke is { } sc ? Stroke(scene, sc, style.WidthAt(detail), style.Dash) : null;
            foreach (var (tile, box) in tiles)
            {
                if (!tile.Layers.TryGetValue(style.SourceLayer, out var layer)) continue;
                using var path = new SKPath { FillType = SKPathFillType.Winding };
                var scale = box.Width / layer.Extent;
                foreach (var feature in layer.Features)
                {
                    if (feature.Geometry == VectorGeometry.Point || !style.Accepts(feature.Text)) continue;
                    if (style.Type == "fill" && feature.Geometry != VectorGeometry.Polygon) continue;
                    foreach (var part in feature.Parts)
                    {
                        for (var i = 0; i < part.Count; i++)
                        {
                            var q = new SKPoint(box.Left + part[i].X * scale, box.Top + part[i].Y * scale);
                            if (i == 0) path.MoveTo(q);
                            else path.LineTo(q);
                        }
                        if (feature.Geometry == VectorGeometry.Polygon) path.Close();
                    }
                }
                if (path.IsEmpty) continue;
                canvas.Save();
                canvas.ClipRect(box);
                if (fillPaint is not null) canvas.DrawPath(path, fillPaint);
                if (strokePaint is not null) canvas.DrawPath(path, strokePaint);
                canvas.Restore();
            }
        }
        return (true, names);

        static (int X, int Y)? Middle(VectorFeature f) =>
            f.Parts.OrderByDescending(p => p.Count).FirstOrDefault() is { Count: > 0 } longest ? longest[longest.Count / 2] : null;
    }

    /// <summary>A feature's name in the scene's language, else in Latin letters, else as it is.</summary>
    private static string? Name(VectorFeature feature, VectorLayerStyle style, string language) =>
        feature.Text($"{style.Field}:{language}") ?? feature.Text($"{style.Field}_{language}") ?? feature.Text($"{style.Field}:latin") ?? feature.Text(style.Field);

    /// <summary>Names from the tiles, once each, the more important layers (cities after water) placed first where they collide.</summary>
    private static void DrawVectorNames(SKCanvas canvas, View view, List<VectorName> names)
    {
        var taken = new List<SKRect>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names.OrderByDescending(n => n.Rank))
        {
            if (!seen.Add(name.Style.Id + "|" + name.Text)) continue;
            var style = new LayerStyle(null, null, 1, [], name.Style.Text, name.Style.Halo, name.Style.SizePt, double.NegativeInfinity, double.PositiveInfinity);
            Label(canvas, view, style, name.Text, name.At, taken, semiBold: name.Style.SourceLayer == "place", dot: false);
        }
    }

    /// <summary>The projected view: world pixel origin and the world copies a scene shows.</summary>
    private sealed class View
    {
        private readonly double world;
        private readonly double originX;
        private readonly double originY;

        public View(MapScene scene)
        {
            Scene = scene;
            world = WorldPixels(scene.Camera.Zoom);
            var (cx, cy) = scene.Projection.Forward(scene.Camera.Center.Latitude, scene.Camera.Center.Longitude);
            originX = cx * world - scene.Width / 2.0;
            originY = cy * world - scene.Height / 2.0;
            // Mercator repeats east and west; every copy that touches the view is drawn, so the date line is seamless.
            var first = (int)Math.Floor(originX / world);
            var last = (int)Math.Floor((originX + scene.Width) / world);
            Copies = scene.Projection == Projections.Mercator ? [.. Enumerable.Range(first, last - first + 1)] : [0];
            (Left, Top, Right, Bottom) = (originX / world, originY / world, (originX + scene.Width) / world, (originY + scene.Height) / world);
        }

        public MapScene Scene { get; }

        public IReadOnlyList<int> Copies { get; }

        public double World => world;

        public double OriginX => originX;

        public double OriginY => originY;

        private double Left { get; }

        private double Top { get; }

        private double Right { get; }

        private double Bottom { get; }

        public SKPoint Project(double latitude, double longitude)
        {
            var (x, y) = Scene.Projection.Forward(latitude, longitude);
            return new SKPoint((float)(x * world - originX), (float)(y * world - originY));
        }

        public double Near(double longitude) => Geodesy.Unwrap([Scene.Camera.Center.Longitude, longitude]).Last();

        public bool Intersects(MapFeature f, int copy)
        {
            if (Scene.Projection != Projections.Mercator) return true;
            var (x0, y0) = Scene.Projection.Forward(f.North * MapData.Quantum, f.West * MapData.Quantum);
            var (x1, y1) = Scene.Projection.Forward(f.South * MapData.Quantum, f.East * MapData.Quantum);
            return x1 + copy >= Left && x0 + copy <= Right && y1 >= Top && y0 <= Bottom;
        }

        public void Append(SKPath path, int[] coords, int copy, bool close)
        {
            for (var i = 0; i < coords.Length; i += 2)
            {
                var p = Project(coords[i + 1] * MapData.Quantum, coords[i] * MapData.Quantum + copy * 360);
                if (i == 0) path.MoveTo(p);
                else path.LineTo(p);
            }
            if (close) path.Close();
        }
    }
}
