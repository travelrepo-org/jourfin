using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Tracks;
using Jourfin.Rendering.Maps;
using Jourfin.Templates;
using NodaTime;
using SkiaSharp;
using Theme = Jourfin.Templates.Theme;

namespace Jourfin.Rendering.Pages;

/// <summary>Pictures of media items at a size: from the thumbnail cache for the canvas, the original for print.</summary>
public interface IMediaImages
{
    /// <summary>
    /// The item's picture with its longest side at least the given size where it has that many pixels, or null when there
    /// is none. With a still, the frame at that time of the video or of the motion photo's clip.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="longestSide">The pixels the frame needs.</param>
    /// <param name="still">The time in the clip, or null for the picture itself.</param>
    SKImage? Image(MediaItem item, int longestSide, Duration? still = null);
}

/// <summary>Which picture of an item an element shows (VIDEO_AND_360.md §2).</summary>
public static class Stills
{
    /// <summary>
    /// The time in the clip: the element's still; else a third into a video; a motion photo shows the photo itself (null)
    /// unless a frame was chosen; a photo has none.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="item">The item.</param>
    public static Duration? For(MediaElement element, MediaItem item) => item.Kind switch
    {
        MediaKind.Video => element.Still ?? (item.Duration is { } d ? d / 3 : Duration.Zero),
        _ when item.Motion is not null => element.Still,
        _ => null,
    };
}

/// <summary>Something a render could not do as asked: a stable code, the element, and what.</summary>
/// <param name="Code">Such as <c>media.missing</c>, <c>font.system</c>, <c>text.overflow</c>, <c>profile.no-elevation</c>.</param>
/// <param name="Element">The element, or null.</param>
/// <param name="Detail">The name, font or value concerned.</param>
public sealed record RenderProblem(string Code, Guid? Element, string Detail);

/// <summary>What a page render needs besides the page.</summary>
public sealed class PageRenderContext
{
    /// <summary>The project.</summary>
    public required Project Project { get; init; }

    /// <summary>The production the page belongs to.</summary>
    public required Production Production { get; init; }

    /// <summary>The production's theme.</summary>
    public required Theme Theme { get; init; }

    /// <summary>The templates as the project sees them, for map styles.</summary>
    public required TemplateCatalog Templates { get; init; }

    /// <summary>Pictures of the media.</summary>
    public required IMediaImages Images { get; init; }

    /// <summary>The fonts.</summary>
    public FontLibrary Fonts { get; init; } = FontLibrary.Default;

    /// <summary>Vector tiles at hand for street maps (T10), from the local cache only; null draws them without streets.</summary>
    public Maps.IVectorTileSource? VectorTiles { get; init; }

    /// <summary>Built tracks, from a cache when there is one.</summary>
    public Func<Track, BuiltTrack>? Tracks { get; init; }

    /// <summary>
    /// For outputs: the pixels per inch pictures are resampled to. Each photo then carries only its visible part at that
    /// resolution (or less, if it has fewer pixels), re-encoded without its metadata. Null draws pictures at the canvas's scale.
    /// </summary>
    public int? PixelsPerInch { get; init; }

    /// <summary>The language of map labels.</summary>
    public string Language => Project.Language;
}

/// <summary>
/// The one scene renderer for pages (ARCHITECTURE §9): a page and its elements drawn onto any Skia canvas, the editor's
/// raster, the PDF document or a video frame, the same way. Drawing happens in the production's unit, scaled to the
/// canvas; deterministic for the same inputs.
/// </summary>
public static class PageRenderer
{
    /// <summary>Draws a page.</summary>
    /// <param name="canvas">The canvas; its origin is the page's top left, or the bleed's when <paramref name="bleed"/>.</param>
    /// <param name="context">What the render needs.</param>
    /// <param name="page">The page.</param>
    /// <param name="scale">Canvas pixels (or PDF points) per production unit.</param>
    /// <param name="bleed">Whether to draw the bleed around the page.</param>
    public static IReadOnlyList<RenderProblem> Draw(SKCanvas canvas, PageRenderContext context, Page page, float scale, bool bleed = false, ICollection<Pdf.PdfTag>? tags = null)
    {
        var problems = new List<RenderProblem>();
        var production = context.Production;
        var bleedUnits = bleed ? (float)LayoutResolver.Millimetres(production.BleedMm ?? 0, production.Unit) : 0;
        canvas.Save();
        canvas.Scale(scale);
        canvas.Translate(bleedUnits, bleedUnits);
        using (var background = new SKPaint { Color = Color(context.Theme, "@bg") ?? SKColors.White })
        {
            canvas.DrawRect(new SKRect(-bleedUnits, -bleedUnits, (float)production.PageSize.Width + bleedUnits, (float)production.PageSize.Height + bleedUnits), background);
        }
        foreach (var element in page.Elements)
        {
            if (tags is not null && Tag(context, element) is var (role, alt)) tags.Add(new Pdf.PdfTag(canvas.TotalMatrix.MapRect(RectOf(element.Frame)), role, alt));
            canvas.Save();
            try
            {
                switch (element)
                {
                    case MediaElement media:
                        DrawPhoto(canvas, context, media, scale, problems);
                        break;
                    case TextElement text:
                        DrawText(canvas, context, text, problems);
                        break;
                    case ShapeElement shape:
                        DrawShape(canvas, context, shape);
                        break;
                    case MapElement map:
                        DrawMap(canvas, context, page, map, scale, problems);
                        break;
                    case ElevationProfileElement profile:
                        ProfileDrawer.Draw(canvas, context, page, profile, problems);
                        break;
                    case CalendarGridElement grid:
                        CalendarGridDrawer.Draw(canvas, context, page, grid, problems);
                        break;
                }
            }
            finally
            {
                canvas.Restore();
            }
        }
        canvas.Restore();
        return problems;
    }

    /// <summary>
    /// How an element is tagged in a PDF (ADR-006): a photo is a figure with its description (the element's own, else the
    /// item's alt text, else its caption), a text a paragraph, a map, shape or profile decoration.
    /// </summary>
    private static (string Role, string? Alt) Tag(PageRenderContext context, Element element)
    {
        switch (element)
        {
            case MediaElement m:
                var item = m.Media is { } id ? context.Project.Library.FirstOrDefault(x => x.Id == id) : null;
                var own = m.Alt is { Length: > 0 } a && !a.Contains("{{", StringComparison.Ordinal) ? a : null;
                return ("Figure", own ?? item?.Alt ?? item?.Caption);
            case TextElement:
                return ("P", null);
            default:
                return ("Artifact", null);
        }
    }

    /// <summary>Renders a page to a bitmap of a width in pixels.</summary>
    /// <param name="context">What the render needs.</param>
    /// <param name="page">The page.</param>
    /// <param name="width">The bitmap's width.</param>
    /// <param name="bleed">Whether to include the bleed.</param>
    public static (SKBitmap Bitmap, IReadOnlyList<RenderProblem> Problems) Render(PageRenderContext context, Page page, int width, bool bleed = false)
    {
        var production = context.Production;
        var bleedUnits = bleed ? LayoutResolver.Millimetres(production.BleedMm ?? 0, production.Unit) : 0;
        var units = (production.PageSize.Width + 2 * bleedUnits, production.PageSize.Height + 2 * bleedUnits);
        var scale = (float)(width / units.Item1);
        var bitmap = new SKBitmap(new SKImageInfo(width, (int)Math.Round(units.Item2 * scale), SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        var problems = Draw(canvas, context, page, scale, bleed);
        return (bitmap, problems);
    }

    // ---- elements ----

    internal static SKRect RectOf(Rect r) => new((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height));

    /// <summary>A colour from a theme token or a literal, or null for none.</summary>
    public static SKColor? Color(Theme theme, string? value) => theme.Resolve(value) is { } hex && SKColor.TryParse(hex, out var c) ? c : null;

    private static void Clip(SKCanvas canvas, MediaElement e, SKRect frame)
    {
        switch (e.Mask)
        {
            case "circle" or "ellipse":
                using (var path = new SKPath())
                {
                    path.AddOval(frame);
                    canvas.ClipPath(path, antialias: true);
                }
                break;
            case "rounded" when e.CornerRadius > 0:
                canvas.ClipRoundRect(new SKRoundRect(frame, (float)e.CornerRadius), antialias: true);
                break;
            default:
                canvas.ClipRect(frame, antialias: true);
                break;
        }
    }

    private static void DrawPhoto(SKCanvas canvas, PageRenderContext context, MediaElement e, float scale, List<RenderProblem> problems)
    {
        var frame = RectOf(e.Frame);
        var item = e.Media is { } id ? context.Project.Library.FirstOrDefault(m => m.Id == id) : null;
        Clip(canvas, e, frame);
        // Pixels per unit: the canvas's scale, or the output's resolution.
        if (context.PixelsPerInch is { } ppi) scale = (float)(ppi / 25.4 / LayoutResolver.Millimetres(1, context.Production.Unit));
        var longest = (int)Math.Ceiling(Math.Max(frame.Width, frame.Height) * scale * Math.Max(1, e.Transform.Scale) * (e.Transform.Rotate % 180 == 0 ? 1 : 1.5));
        var still = item is null ? null : Stills.For(e, item);
        SKImage? image;
        var owned = false;
        if (item is not null && item.Projection.Value == Projection.Equirectangular)
        {
            // A 360° picture: projected at the frame's size in pixels, then drawn like any picture.
            var view = SphericalViews.For(e, item);
            var (width, height) = ((int)Math.Ceiling(frame.Width * scale), (int)Math.Ceiling(frame.Height * scale));
            var sphere = context.Images.Image(item, Spherical.SourceWidthFor(view, width, frame.Width / frame.Height), still);
            image = sphere is null ? null : Spherical.Project(sphere, view, width, height);
            owned = image is not null;
        }
        else image = item is null ? null : context.Images.Image(item, longest, still);
        if (image is null)
        {
            // An empty slot or a missing picture: a quiet placeholder, and for a missing one a problem with its name.
            using var fill = new SKPaint { Color = Color(context.Theme, "@accent-soft") ?? new SKColor(0xE0, 0xF2, 0xF0) };
            canvas.DrawRect(frame, fill);
            if (item is not null) problems.Add(new RenderProblem("media.missing", e.Id.Value, item.Name));
            return;
        }
        // The crop is the part of the picture shown; the whole picture means "fill the frame", centred.
        var crop = e.Crop;
        SKRect source;
        if (crop == new Rect(0, 0, 1, 1))
        {
            var frameAspect = frame.Width / frame.Height;
            var imageAspect = (float)image.Width / image.Height;
            source = imageAspect > frameAspect
                ? SKRect.Create((image.Width - image.Height * frameAspect) / 2, 0, image.Height * frameAspect, image.Height)
                : SKRect.Create(0, (image.Height - image.Width / frameAspect) / 2, image.Width, image.Width / frameAspect);
        }
        else
        {
            source = SKRect.Create((float)(crop.X * image.Width), (float)(crop.Y * image.Height), (float)(crop.Width * image.Width), (float)(crop.Height * image.Height));
        }
        // Scale 1 fills the frame, turned or not: a turned picture grows until no corner of the frame is left empty.
        var angle = e.Transform.Rotate * Math.PI / 180;
        var (cos, sin) = (Math.Abs(Math.Cos(angle)), Math.Abs(Math.Sin(angle)));
        var cover = (float)(Math.Max((frame.Width * cos + frame.Height * sin) / frame.Width, (frame.Width * sin + frame.Height * cos) / frame.Height) * e.Transform.Scale);
        canvas.Translate(frame.MidX, frame.MidY);
        canvas.RotateDegrees((float)e.Transform.Rotate);
        canvas.Scale(e.Transform.MirrorX ? -cover : cover, cover);
        var destination = SKRect.Create(-frame.Width / 2, -frame.Height / 2, frame.Width, frame.Height);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        if (context.PixelsPerInch is not null)
        {
            // Only the visible part, at the output's resolution or the picture's own if that is less; no metadata goes along.
            var factor = Math.Min(1, frame.Width * scale * e.Transform.Scale / source.Width);
            var (w, h) = ((int)Math.Max(1, Math.Round(source.Width * factor)), (int)Math.Max(1, Math.Round(source.Height * factor)));
            using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            surface.Canvas.DrawImage(image, source, SKRect.Create(w, h), sampling);
            using var visible = surface.Snapshot();
            using var raster = visible.ToRasterImage(ensurePixelData: true);
            canvas.DrawImage(raster, destination, sampling);
        }
        else canvas.DrawImage(image, source, destination, sampling);
        if (owned) image.Dispose();
    }

    private static void DrawText(SKCanvas canvas, PageRenderContext context, TextElement e, List<RenderProblem> problems)
    {
        var text = e.ResolvedText ?? e.Text;
        if (string.IsNullOrEmpty(text)) return;
        var frame = RectOf(e.Frame);
        var (face, problem) = context.Fonts.Resolve(e.Style.Font, e.Style.Weight);
        if (problem is not null) problems.Add(new RenderProblem(problem, e.Id.Value, e.Style.Font));
        var unit = context.Production.Unit;
        var size = (float)LayoutResolver.Points(e.Style.SizePt, unit);
        var role = context.Theme.Type.Values.FirstOrDefault(r => r.Font == e.Style.Font && Math.Abs(r.SizePt - e.Style.SizePt) < 0.01);
        using var layout = new TextLayout(text, face, size, frame.Width, (float)(role?.LineHeight ?? 1.3));
        if (layout.Height > frame.Height + size * 0.25f) problems.Add(new RenderProblem("text.overflow", e.Id.Value, text.Length > 40 ? text[..40] + "…" : text));
        canvas.ClipRect(SKRect.Inflate(frame, size * 0.2f, size * 0.2f));
        using var paint = new SKPaint { Color = Color(context.Theme, e.Style.Color) ?? Color(context.Theme, "@text") ?? SKColors.Black, IsAntialias = true };
        static float Of(Alignment a) => a switch { Alignment.Center => 0.5f, Alignment.End => 1, _ => 0 };
        layout.Draw(canvas, frame, Of(e.Align.Horizontal), Of(e.Align.Vertical), paint);
    }

    private static void DrawShape(SKCanvas canvas, PageRenderContext context, ShapeElement e)
    {
        var frame = RectOf(e.Frame);
        var unit = context.Production.Unit;
        using var fill = Color(context.Theme, e.Fill) is { } f ? new SKPaint { Color = f, IsAntialias = true } : null;
        using var stroke = Color(context.Theme, e.Stroke) is { } s ? new SKPaint { Color = s, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)LayoutResolver.Points(0.75, unit) } : null;
        switch (e.Shape)
        {
            case "ellipse" or "circle":
                if (fill is not null) canvas.DrawOval(frame, fill);
                if (stroke is not null) canvas.DrawOval(frame, stroke);
                break;
            case "line":
                if ((stroke ?? fill) is { } line)
                {
                    line.Style = SKPaintStyle.Stroke;
                    canvas.DrawLine(frame.Left, frame.MidY, frame.Right, frame.MidY, line);
                }
                break;
            case "rounded":
                var radius = (float)LayoutResolver.Millimetres(context.Theme.PhotoRadiusMm, unit);
                if (fill is not null) canvas.DrawRoundRect(frame, radius, radius, fill);
                if (stroke is not null) canvas.DrawRoundRect(frame, radius, radius, stroke);
                break;
            default:
                if (fill is not null) canvas.DrawRect(frame, fill);
                if (stroke is not null) canvas.DrawRect(frame, stroke);
                break;
        }
    }

    // ---- maps ----

    /// <summary>The tracks an element shows: its own list, else those of the page's chapter, else all.</summary>
    internal static IReadOnlyList<(Track Track, BuiltTrack Built)> TracksFor(PageRenderContext context, Page page, IReadOnlyList<Id<Track>> chosen)
    {
        var project = context.Project;
        var build = context.Tracks ?? (t => TrackBuilder.Instance.Build(t, project));
        IEnumerable<Track> tracks;
        if (chosen.Count > 0) tracks = project.Tracks.Where(t => chosen.Contains(t.Id));
        else if (ChapterSpan(project, page) is { } span)
        {
            var chapter = page.Chapter;
            tracks = project.Tracks.Where(t => t.Chapter == chapter || build(t).Points.Any(p => p.Time is { } time && time >= span.From && time < span.To));
        }
        else tracks = project.Tracks;
        return [.. tracks.Select(t => (t, build(t)))];
    }

    /// <summary>The time the page's chapter covers, in the trip's zone, or null.</summary>
    internal static (Instant From, Instant To)? ChapterSpan(Project project, Page page)
    {
        if (page.Chapter is not { } id || project.Storyboard.Chapters.FirstOrDefault(c => c.Id == id) is not { } chapter || chapter.Span.Value.Days.Count == 0) return null;
        var zone = project.TripSnapshots.FirstOrDefault()?.Zone is { } z && DateTimeZoneProviders.Tzdb.GetZoneOrNull(z) is { } tz ? tz : DateTimeZone.Utc;
        var days = chapter.Span.Value.Days;
        return (days.Min().AtStartOfDayInZone(zone).ToInstant(), days.Max().PlusDays(1).AtStartOfDayInZone(zone).ToInstant());
    }

    /// <summary>The area a map shows: its fixed region, else its content with the padding, else the world.</summary>
    private static Jourfin.Geo.GeoBounds Region(MapElement e, IReadOnlyList<GeoPoint> points) =>
        !e.Region.Auto && e.Region.Bounds is { } f ? new Jourfin.Geo.GeoBounds(f.South, f.West, f.North, f.East)
        : Jourfin.Geo.GeoBounds.Of(points) is { } bounds ? bounds.Pad(e.Region.Padding, 0.002)
        : new Jourfin.Geo.GeoBounds(-50, -170, 72, 190);

    /// <summary>
    /// The area a map element shows now, as the editor needs it to pan and zoom by hand: the same the renderer fits,
    /// before the frame's aspect widens it.
    /// </summary>
    /// <param name="context">What the render needs.</param>
    /// <param name="page">The page.</param>
    /// <param name="e">The map.</param>
    public static Jourfin.Geo.GeoBounds MapRegion(PageRenderContext context, Page page, MapElement e)
    {
        var (_, lines, markers) = MapContent(context, page, e);
        return Region(e, [.. lines.SelectMany(l => l.Points), .. markers.Select(m => m.At)]);
    }

    /// <summary>
    /// The vector tiles a street map on a page needs (T10): the same area and detail the export draws, whatever the
    /// output's resolution. Empty for a style without vector tiles.
    /// </summary>
    /// <param name="context">What the render needs.</param>
    /// <param name="page">The page.</param>
    /// <param name="e">The map.</param>
    /// <param name="maxZoom">The tile server's highest zoom.</param>
    public static IReadOnlyList<(int Zoom, int X, int Y)> VectorTilesFor(PageRenderContext context, Page page, MapElement e, int maxZoom)
    {
        var style = context.Templates.MapStyle(e.Style) ?? BuiltInTemplates.MapStyle(e.Style);
        if (style is not { Vector.Count: > 0 }) return [];
        var scale = (float)(96.0 / 72.0 / LayoutResolver.Points(1, context.Production.Unit));
        var frame = RectOf(e.Frame);
        var (width, height) = ((int)Math.Max(1, Math.Round(frame.Width * scale)), (int)Math.Max(1, Math.Round(frame.Height * scale)));
        var region = MapRegion(context, page, e);
        var scene = new MapScene(MapRenderer.Fit(region, width, height, 0), width, height, style, context.Theme) { PixelsPerPoint = 96.0 / 72.0 };
        return MapRenderer.VectorTilesFor(scene, maxZoom);
    }

    /// <summary>What a map shows: its tracks, the trip's legs in the chapter's time, and the markers of the photos.</summary>
    private static (IReadOnlyList<(Track Track, BuiltTrack Built)> Tracks, List<MapLine> Lines, List<MapMarker> Markers) MapContent(PageRenderContext context, Page page, MapElement e)
    {
        var tracks = TracksFor(context, page, e.Tracks);
        var lines = tracks.SelectMany(t => t.Built.Sections).SelectMany(TrackLines.Of).ToList();
        var span = ChapterSpan(context.Project, page);
        foreach (var trip in context.Project.TripSnapshots)
        {
            var places = trip.Places.Where(p => p.Latitude is not null && p.Longitude is not null).ToDictionary(p => p.Id);
            foreach (var leg in trip.Legs.Where(l => span is null || l.Start < span.Value.To && l.End > span.Value.From))
            {
                if (!places.TryGetValue(leg.From, out var a) || !places.TryGetValue(leg.To, out var b)) continue;
                var (from, to) = (new GeoPoint(a.Latitude!.Value, a.Longitude!.Value), new GeoPoint(b.Latitude!.Value, b.Longitude!.Value));
                lines.Add(new MapLine(leg.Kind == "flight" ? Geodesy.GreatCircle(from, to, 64) : [from, to], MapLineKind.Leg));
            }
        }
        var chapterMedia = page.Chapter is { } cid && context.Project.Storyboard.Chapters.FirstOrDefault(c => c.Id == cid) is { } ch ? ch.Media.Value.ToHashSet() : null;
        var markers = context.Project.Library
            .Where(m => m.Position is { } p && !(p.Provenance == Provenance.Inferred && p.AccuracyMetres >= 1000) && (chapterMedia is null ? page.Elements.OfType<MediaElement>().Any(x => x.Media == m.Id) : chapterMedia.Contains(m.Id)))
            .Select(m => new MapMarker(new GeoPoint(m.Position!.Latitude, m.Position.Longitude), m.Position.Provenance is not (Provenance.Measured or Provenance.Manual))).ToList();

        return (tracks, lines, markers);
    }

    private static void DrawMap(SKCanvas canvas, PageRenderContext context, Page page, MapElement e, float scale, List<RenderProblem> problems)
    {
        var frame = RectOf(e.Frame);
        var (width, height) = ((int)Math.Max(1, Math.Round(frame.Width * scale)), (int)Math.Max(1, Math.Round(frame.Height * scale)));
        var style = context.Templates.MapStyle(e.Style) ?? BuiltInTemplates.MapStyle(e.Style) ?? BuiltInTemplates.MapStyle("jourfin.maps.outline")!;
        if (!style.ForOutputs) problems.Add(new RenderProblem("map.editor-only-style", e.Id.Value, e.Style));
        if (e.Layers.Count > 0) style = style with { Layers = style.Layers.Where(l => e.Layers.Contains(l.Key) || l.Key is "land" or "lakes" or "coastline" && e.Layers.Contains("land")).ToDictionary() };

        var (tracks, lines, markers) = MapContent(context, page, e);
        var points = lines.SelectMany(l => l.Points).Concat(markers.Select(m => m.At)).ToList();
        // Nothing has a place and no region is set: the map steps aside rather than show an arbitrary part of the world.
        if (points.Count == 0 && (e.Region.Auto || e.Region.Bounds is null)) return;
        var pixelsPerPoint = scale * LayoutResolver.Points(1, context.Production.Unit);
        var camera = MapRenderer.Fit(Region(e, points), width, height, 0);
        var scene = new MapScene(camera, width, height, style, context.Theme) { Lines = lines, Markers = markers, Language = context.Language, PixelsPerPoint = pixelsPerPoint, VectorTiles = context.VectorTiles };

        canvas.ClipRect(frame);
        canvas.Translate(frame.Left, frame.Top);
        canvas.Scale(1 / scale);
        if (e.View is { Mode: MapViewMode.Tilted } tilted)
        {
            TiltedMap.Draw(canvas, context, scene, tilted, tracks, Region(e, points));
            return;
        }
        MapRenderer.Draw(canvas, scene);
        // Where the route starts and ends, and where it paused: drawn over the map, with shapes, not colour alone.
        var radius = (float)(2.2 * pixelsPerPoint);
        using var ring = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var dark = new SKPaint { Color = Color(context.Theme, "@text") ?? SKColors.Black, IsAntialias = true };
        using var accent = new SKPaint { Color = Color(context.Theme, "@track") ?? SKColors.Teal, IsAntialias = true };
        foreach (var (_, built) in tracks)
        {
            if (built.Points.FirstOrDefault() is { } first && built.Points.LastOrDefault() is { } last && built.Points.Any())
            {
                var start = MapRenderer.ToScreen(scene, new GeoPoint(first.Latitude, first.Longitude));
                var end = MapRenderer.ToScreen(scene, new GeoPoint(last.Latitude, last.Longitude));
                canvas.DrawCircle(start, radius + 1, ring);
                canvas.DrawCircle(start, radius, accent);
                canvas.DrawRect(SKRect.Create(end.X - radius - 1, end.Y - radius - 1, 2 * radius + 2, 2 * radius + 2), ring);
                canvas.DrawRect(SKRect.Create(end.X - radius, end.Y - radius, 2 * radius, 2 * radius), dark);
            }
            foreach (var pause in built.Pauses)
            {
                var at = MapRenderer.ToScreen(scene, new GeoPoint(pause.At.Latitude, pause.At.Longitude));
                canvas.DrawCircle(at, radius + 1, ring);
                canvas.DrawRect(SKRect.Create(at.X - radius * 0.55f, at.Y - radius * 0.6f, radius * 0.35f, radius * 1.2f), dark);
                canvas.DrawRect(SKRect.Create(at.X + radius * 0.2f, at.Y - radius * 0.6f, radius * 0.35f, radius * 1.2f), dark);
            }
        }
    }
}

/// <summary>A built track's sections as map lines, one per stretch of the same provenance, so the pattern shows how it is known.</summary>
public static class TrackLines
{
    /// <summary>The lines of one section.</summary>
    /// <param name="section">The section.</param>
    public static IEnumerable<MapLine> Of(ValueList<BuiltPoint> section)
    {
        if (section.Count < 2) yield break;
        static MapLineKind Kind(BuiltPoint p) => p.Lead switch
        {
            Provenance.Interpolated => MapLineKind.Interpolated,
            Provenance.Inferred => MapLineKind.Leg,
            Provenance.Manual => MapLineKind.Manual,
            _ => p.Provenance switch { Provenance.Inferred => MapLineKind.Leg, Provenance.Manual => MapLineKind.Manual, _ => MapLineKind.Measured },
        };
        var current = new List<GeoPoint> { new(section[0].Latitude, section[0].Longitude) };
        var kind = Kind(section[1]);
        for (var i = 1; i < section.Count; i++)
        {
            var k = Kind(section[i]);
            if (k != kind)
            {
                yield return new MapLine(current, kind);
                current = [current[^1]];
                kind = k;
            }
            current.Add(new GeoPoint(section[i].Latitude, section[i].Longitude));
        }
        yield return new MapLine(current, kind);
    }
}
