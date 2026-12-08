using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Tracks;
using Jourfin.Templates;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Rendering.Pages;

/// <summary>
/// The elevation profile element (TRACKS.md §5.2): height over distance, or over time with trimmed pauses left out,
/// filled to the base, with the highest point, photos and pauses marked and the start, end and highest labelled.
/// Without heights it draws nothing invented and reports it; with time asked of an untimed track it falls back to distance.
/// </summary>
internal static class ProfileDrawer
{
    private readonly record struct Sample(double X, double Elevation, Instant? Time);

    public static void Draw(SKCanvas canvas, PageRenderContext context, Page page, ElevationProfileElement e, List<RenderProblem> problems)
    {
        var tracks = PageRenderer.TracksFor(context, page, e.Tracks);
        var byTime = e.X == "time";
        if (byTime && tracks.Any(t => t.Built.Points.Any() && t.Built.Points.All(p => p.Time is null)))
        {
            problems.Add(new RenderProblem("profile.untimed", e.Id.Value, string.Join(", ", tracks.Select(t => t.Track.Name))));
            byTime = false;
        }
        var samples = new List<Sample>();
        var offset = 0.0;
        foreach (var (_, built) in tracks)
        {
            var first = built.Points.FirstOrDefault(p => p.Time is not null).Time;
            var along = 0.0;
            var end = offset;
            foreach (var section in built.Sections)
            {
                for (var i = 0; i < section.Count; i++)
                {
                    var p = section[i];
                    if (i > 0) along += Geodesy.DistanceKm(new GeoPoint(section[i - 1].Latitude, section[i - 1].Longitude), new GeoPoint(p.Latitude, p.Longitude));
                    double x;
                    if (byTime)
                    {
                        if (p.Time is not { } t || first is not { } start) continue;
                        x = offset + (e.Pauses == "trim" ? built.Axis(t) : t - start).TotalHours;
                    }
                    else x = offset + along;
                    end = Math.Max(end, x);
                    if (p.Elevation is { } elevation) samples.Add(new Sample(x, elevation, p.Time));
                }
            }
            offset = end;
        }
        if (samples.Count < 2)
        {
            problems.Add(new RenderProblem("profile.no-elevation", e.Id.Value, string.Join(", ", tracks.Select(t => t.Track.Name))));
            return;
        }

        var imperial = e.Units == "imperial";
        double Height(double metres) => imperial ? metres * 3.28084 : metres;
        var culture = Bindings.Culture(context.Project.Language);
        var theme = context.Theme;
        var unit = context.Production.Unit;
        var frame = new SKRect((float)e.Frame.X, (float)e.Frame.Y, (float)(e.Frame.X + e.Frame.Width), (float)(e.Frame.Y + e.Frame.Height));
        var caption = theme.Role("caption");
        var (face, problem) = context.Fonts.Resolve(caption.Font, caption.Weight);
        if (problem is not null) problems.Add(new RenderProblem(problem, e.Id.Value, caption.Font));
        var size = (float)LayoutResolver.Points(caption.SizePt, unit);
        var labelBand = e.Labels.Count > 0 ? size * 1.6f : 0;
        var plot = new SKRect(frame.Left, frame.Top + (e.Labels.Contains("highest") ? size * 1.4f : 0), frame.Right, frame.Bottom - labelBand);

        var (x0, x1) = (samples.Min(s => s.X), samples.Max(s => s.X));
        var (lo, hi) = (samples.Min(s => s.Elevation), samples.Max(s => s.Elevation));
        // A fitted range is at least 200 m ÷ exaggeration, so a flat walk stays flat; fixed ends are taken as they are.
        var least = 200 / Math.Max(0.01, e.Exaggeration);
        if (hi - lo < least) (lo, hi) = ((lo + hi - least) / 2, (lo + hi + least) / 2);
        var pad = (hi - lo) * 0.1;
        (lo, hi) = (e.YFrom ?? lo - pad, e.YTo ?? hi + pad);
        if (hi <= lo) hi = lo + 1;
        float Px(double x) => plot.Left + (float)((x - x0) / Math.Max(1e-9, x1 - x0)) * plot.Width;
        float Py(double y) => plot.Bottom - (float)(Math.Clamp((y - lo) / (hi - lo), 0, 1) * plot.Height);

        using var line = new SKPath();
        using var area = new SKPath();
        area.MoveTo(Px(samples[0].X), plot.Bottom);
        for (var i = 0; i < samples.Count; i++)
        {
            var point = new SKPoint(Px(samples[i].X), Py(samples[i].Elevation));
            if (i == 0) line.MoveTo(point);
            else line.LineTo(point);
            area.LineTo(point);
        }
        area.LineTo(Px(samples[^1].X), plot.Bottom);
        area.Close();
        using (var fill = new SKPaint { Color = PageRenderer.Color(theme, e.Fill ?? "@track-soft") ?? new SKColor(0xE0, 0xF2, 0xF0), IsAntialias = true }) canvas.DrawPath(area, fill);
        using (var stroke = new SKPaint
        {
            Color = PageRenderer.Color(theme, e.Stroke ?? "@track") ?? SKColors.Teal,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)LayoutResolver.Points(e.WidthPt, unit),
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round,
        })
        {
            canvas.DrawPath(line, stroke);
        }
        using var muted = new SKPaint { Color = PageRenderer.Color(theme, "@muted") ?? SKColors.Gray, IsAntialias = true };
        using (var baseline = new SKPaint { Color = PageRenderer.Color(theme, "@muted") ?? SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = (float)LayoutResolver.Points(0.4, unit) })
        {
            canvas.DrawLine(plot.Left, plot.Bottom, plot.Right, plot.Bottom, baseline);
        }

        var highest = samples.MaxBy(s => s.Elevation);
        var mark = (float)LayoutResolver.Points(2.2, unit);
        if (e.Markers.Contains("highest"))
        {
            using var triangle = new SKPath();
            var (hx, hy) = (Px(highest.X), Py(highest.Elevation));
            triangle.MoveTo(hx, hy - mark * 0.4f);
            triangle.LineTo(hx - mark, hy - mark * 2);
            triangle.LineTo(hx + mark, hy - mark * 2);
            triangle.Close();
            canvas.DrawPath(triangle, muted);
        }
        if (e.Markers.Contains("photos"))
        {
            var timed = samples.Where(s => s.Time is not null).ToList();
            using var dot = new SKPaint { Color = PageRenderer.Color(theme, "@accent") ?? SKColors.Teal, IsAntialias = true };
            foreach (var photo in context.Project.Library.Where(m => m.Taken?.Instant is not null))
            {
                var t = photo.Taken!.Instant!.Value;
                if (timed.Count == 0 || t < timed[0].Time || t > timed[^1].Time) continue;
                var near = timed.MinBy(s => Math.Abs((s.Time!.Value - t).TotalSeconds));
                canvas.DrawCircle(Px(near.X), plot.Bottom - mark, mark * 0.6f, dot);
            }
        }
        if (e.Markers.Contains("pauses"))
        {
            using var band = new SKPaint { Color = (PageRenderer.Color(theme, "@muted") ?? SKColors.Gray).WithAlpha(40) };
            foreach (var pause in tracks.SelectMany(t => t.Built.Pauses))
            {
                var at = samples.Where(s => s.Time is not null).MinBy(s => Math.Abs((s.Time!.Value - pause.From).TotalSeconds));
                canvas.DrawRect(SKRect.Create(Px(at.X) - mark * 0.3f, plot.Top, mark * 0.6f, plot.Height), band);
            }
        }

        if (e.Labels.Count == 0) return;
        string Along(double x) => byTime
            ? $"{(int)x}:{(int)Math.Round(x % 1 * 60):00}"
            : (imperial ? x * 0.621371 : x).ToString(x < 10 ? "0.0" : "#,0", culture) + (imperial ? " mi" : " km");
        string Up(double metres) => Height(metres).ToString("#,0", culture) + (imperial ? " ft" : " m");
        void Label(string text, float x, float y, float align)
        {
            using var layout = new TextLayout(text, face, size, frame.Width, 1.2f);
            var width = layout.Lines.Count > 0 ? layout.Lines[0].Width : 0;
            var left = Math.Clamp(x - width * align, frame.Left, frame.Right - width);
            layout.Draw(canvas, SKRect.Create(left, y, width + 1, size * 1.3f), 0, 0, muted);
        }
        // Start and end carry the name of a trip place within a kilometre where there is one (TRACKS.md §5.2).
        var places = context.Project.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null && p.Longitude is not null).ToList();
        string? Near(BuiltPoint? at) => at is null ? null : places
            .Select(p => (p.Name, Km: Geodesy.DistanceKm(new GeoPoint(p.Latitude!.Value, p.Longitude!.Value), new GeoPoint(at.Value.Latitude, at.Value.Longitude))))
            .Where(p => p.Km <= 1).OrderBy(p => p.Km).Select(p => p.Name).FirstOrDefault();
        var firstPoint = tracks.SelectMany(t => t.Built.Points).Cast<BuiltPoint?>().FirstOrDefault();
        var lastPoint = tracks.SelectMany(t => t.Built.Points).Cast<BuiltPoint?>().LastOrDefault();
        var labelsTop = plot.Bottom + size * 0.3f;
        if (e.Labels.Contains("start")) Label(Near(firstPoint) is { } from ? from : Along(0), plot.Left, labelsTop, 0);
        if (e.Labels.Contains("end")) Label(Near(lastPoint) is { } to ? $"{to} · {Along(x1 - x0)}" : Along(x1 - x0), plot.Right, labelsTop, 1);
        if (e.Labels.Contains("highest")) Label(Up(highest.Elevation), Px(highest.X), Py(highest.Elevation) - mark * 2 - size * 1.4f, 0.5f);
    }
}
