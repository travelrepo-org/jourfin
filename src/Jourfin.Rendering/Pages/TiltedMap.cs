using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Tracks;
using Jourfin.Rendering.Maps;
using SkiaSharp;

namespace Jourfin.Rendering.Pages;

/// <summary>
/// The tilted map (TRACKS.md §5.3, T10): the ordinary map drawn as a plane in perspective with a fixed camera, the track
/// lifted by its elevation (exaggerated) with a translucent curtain down to the ground, drawn far to near. Everything is
/// geometry, so a PDF keeps the map, the curtain and the line as vectors; only photos would be pictures. No terrain lies
/// under the plane in this version (OPEN_QUESTIONS #44).
/// </summary>
internal static class TiltedMap
{
    /// <summary>How much larger than the frame the plane is drawn, so it reaches the frame's edges when tilted.</summary>
    private const double Reach = 2.4;

    /// <summary>Draws a tilted map into a frame of a size in pixels, origin at its top left.</summary>
    public static void Draw(SKCanvas canvas, PageRenderContext context, MapScene top, MapPerspective view, IReadOnlyList<(Track Track, BuiltTrack Built)> tracks, Jourfin.Geo.GeoBounds region)
    {
        var (width, height) = (top.Width, top.Height);
        var planeWidth = (int)Math.Ceiling(width * Reach);
        var planeHeight = (int)Math.Ceiling(height * Reach);
        var plane = top with { Width = planeWidth, Height = planeHeight, Lines = [], Markers = [], Labels = false, Credit = false };
        var camera = new Camera(plane, view, Math.Max(width, height) * 1.6);

        // What the camera frames: the lifted track, or the region's corners; then fitted into the frame.
        var sections = tracks.SelectMany(t => t.Built.Sections).Where(s => s.Count > 1).ToList();
        var lowest = sections.SelectMany(s => s).Select(p => p.Elevation).OfType<double>().DefaultIfEmpty(0).Min();
        var metresPerPixel = 40_075_016.686 * Math.Cos(top.Camera.Center.Latitude * Math.PI / 180) / MapRenderer.WorldPixels(top.Camera.Zoom);
        double Lift(BuiltPoint p) => view.Lift <= 0 || p.Elevation is not { } e ? 0 : (e - lowest) * view.Lift / metresPerPixel;
        var framed = view.FitTrack && sections.Count > 0
            ? sections.SelectMany(s => s).SelectMany(p => new[] { camera.Raw(MapRenderer.ToScreen(plane, new GeoPoint(p.Latitude, p.Longitude)), Lift(p)), camera.Raw(MapRenderer.ToScreen(plane, new GeoPoint(p.Latitude, p.Longitude)), 0) }).ToList()
            : [.. new[] { new GeoPoint(region.North, region.West), new GeoPoint(region.North, region.East), new GeoPoint(region.South, region.West), new GeoPoint(region.South, region.East) }
                .Select(g => camera.Raw(MapRenderer.ToScreen(plane, g), 0))];
        camera.Fit(framed, width, height, padding: 0.1);

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, width, height));
        using (var sky = new SKPaint { Color = PageRenderer.Color(context.Theme, "@bg") ?? SKColors.White })
        {
            canvas.DrawRect(new SKRect(0, 0, width, height), sky);
        }
        canvas.Save();
        canvas.Concat(camera.Ground);
        var drawn = MapRenderer.Draw(canvas, plane);
        canvas.Restore();

        // The curtain, quad by quad from far to near, then the lifted line above it.
        var ppp = (float)top.PixelsPerPoint;
        var trackColor = PageRenderer.Color(context.Theme, "@track") ?? SKColors.Teal;
        var quads = new List<(double Depth, SKPoint[] Corners)>();
        foreach (var section in sections)
        {
            var ground = section.Select(p => MapRenderer.ToScreen(plane, new GeoPoint(p.Latitude, p.Longitude))).ToList();
            for (var i = 0; i + 1 < section.Count; i++)
            {
                if (!view.Curtain || view.Lift <= 0) break;
                var (a, b) = (section[i], section[i + 1]);
                var corners = new[] { camera.Screen(ground[i], 0), camera.Screen(ground[i + 1], 0), camera.Screen(ground[i + 1], Lift(b)), camera.Screen(ground[i], Lift(a)) };
                quads.Add((camera.Depth(ground[i], 0) + camera.Depth(ground[i + 1], 0), corners));
            }
        }
        using (var curtain = new SKPaint { Color = trackColor.WithAlpha(56), IsAntialias = true, Style = SKPaintStyle.Fill })
        {
            foreach (var (_, corners) in quads.OrderByDescending(q => q.Depth))
            {
                using var path = new SKPath();
                path.AddPoly(corners, close: true);
                canvas.DrawPath(path, curtain);
            }
        }
        using (var shadow = new SKPaint { Color = trackColor.WithAlpha(90), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f * ppp, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
        using (var line = new SKPaint { Color = trackColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.0f * ppp, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
        using (var dashed = new SKPaint { Color = trackColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f * ppp, StrokeCap = SKStrokeCap.Round, PathEffect = SKPathEffect.CreateDash([4 * ppp, 3 * ppp], 0) })
        {
            foreach (var section in sections)
            {
                using var groundPath = new SKPath();
                var ground = section.Select(p => MapRenderer.ToScreen(plane, new GeoPoint(p.Latitude, p.Longitude))).ToList();
                groundPath.AddPoly([.. ground.Select(g => camera.Screen(g, 0))], close: false);
                if (view.Lift > 0) canvas.DrawPath(groundPath, shadow);
                // Provenance stays visible: recorded parts solid, the rest dashed.
                for (var i = 0; i + 1 < section.Count; i++)
                {
                    var measured = section[i + 1].Provenance == Provenance.Measured;
                    canvas.DrawLine(camera.Screen(ground[i], Lift(section[i])), camera.Screen(ground[i + 1], Lift(section[i + 1])), measured ? line : dashed);
                }
            }
        }
        // Photos as upright dots on the ground, open where the position is not measured.
        using (var ring = new SKPaint { Color = SKColors.White, IsAntialias = true })
        using (var dot = new SKPaint { Color = PageRenderer.Color(context.Theme, "@accent") ?? SKColors.Teal, IsAntialias = true })
        {
            foreach (var marker in top.Markers)
            {
                var at = camera.Screen(MapRenderer.ToScreen(plane, marker.At), 0);
                canvas.DrawCircle(at, 3.2f * ppp, ring);
                dot.Style = marker.Inferred ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
                dot.StrokeWidth = 1.2f * ppp;
                canvas.DrawCircle(at, 2.4f * ppp, dot);
            }
        }
        MapRenderer.DrawCredit(canvas, top, drawn);
        canvas.Restore();
    }

    /// <summary>
    /// The fixed camera: the plane's centre turned so the bearing points away, tilted by the pitch, seen from a distance in
    /// perspective; then scaled and moved so what it frames fits.
    /// </summary>
    private sealed class Camera
    {
        private readonly double cx;
        private readonly double cy;
        private readonly double cos;
        private readonly double sin;
        private readonly double pitchCos;
        private readonly double pitchSin;
        private readonly double distance;
        private double scale = 1;
        private double offsetX;
        private double offsetY;

        public Camera(MapScene plane, MapPerspective view, double distance)
        {
            (cx, cy) = (plane.Width / 2.0, plane.Height / 2.0);
            var bearing = view.Bearing * Math.PI / 180;
            (cos, sin) = (Math.Cos(bearing), Math.Sin(bearing));
            var pitch = Math.Clamp(view.Pitch, 0, MapPerspective.MaxPitch) * Math.PI / 180;
            (pitchCos, pitchSin) = (Math.Cos(pitch), Math.Sin(pitch));
            this.distance = distance;
        }

        /// <summary>The plane's points on the screen: one projective matrix, so the map stays vector under it.</summary>
        public SKMatrix Ground
        {
            get
            {
                var move = SKMatrix.CreateTranslation((float)-cx, (float)-cy);
                var turn = new SKMatrix((float)cos, (float)sin, 0, (float)-sin, (float)cos, 0, 0, 0, 1);
                var tilt = new SKMatrix(1, 0, 0, 0, (float)pitchCos, 0, 0, (float)(-pitchSin / distance), 1);
                var fit = new SKMatrix((float)scale, 0, (float)offsetX, 0, (float)scale, (float)offsetY, 0, 0, 1);
                return SKMatrix.Concat(fit, SKMatrix.Concat(tilt, SKMatrix.Concat(turn, move)));
            }
        }

        /// <summary>A point of the plane, lifted by some pixels, before fitting.</summary>
        public SKPoint Raw(SKPoint p, double lift)
        {
            var (x, y) = (p.X - cx, p.Y - cy);
            var (tx, ty) = (x * cos + y * sin, -x * sin + y * cos);
            var u = tx;
            var v = ty * pitchCos - lift * pitchSin;
            var w = 1 + (-ty * pitchSin - lift * pitchCos) / distance;
            w = Math.Max(w, 0.05);
            return new SKPoint((float)(u / w), (float)(v / w));
        }

        /// <summary>How far away a point is: larger is farther, for drawing far to near.</summary>
        public double Depth(SKPoint p, double lift)
        {
            var (x, y) = (p.X - cx, p.Y - cy);
            var ty = -x * sin + y * cos;
            return 1 + (-ty * pitchSin - lift * pitchCos) / distance;
        }

        /// <summary>A point of the plane, lifted, on the screen.</summary>
        public SKPoint Screen(SKPoint p, double lift)
        {
            var r = Raw(p, lift);
            return new SKPoint((float)(r.X * scale + offsetX), (float)(r.Y * scale + offsetY));
        }

        /// <summary>Scales and moves the view so the points fit the frame with a margin.</summary>
        public void Fit(IReadOnlyList<SKPoint> points, int width, int height, double padding)
        {
            if (points.Count == 0) return;
            var (left, right) = (points.Min(p => p.X), points.Max(p => p.X));
            var (top, bottom) = (points.Min(p => p.Y), points.Max(p => p.Y));
            var w = Math.Max(right - left, 1e-3);
            var h = Math.Max(bottom - top, 1e-3);
            scale = Math.Min(width * (1 - 2 * padding) / w, height * (1 - 2 * padding) / h);
            offsetX = width / 2.0 - (left + right) / 2.0 * scale;
            offsetY = height / 2.0 - (top + bottom) / 2.0 * scale;
        }
    }
}
