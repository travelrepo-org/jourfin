using System.Globalization;
using Jourfin.Core;
using Jourfin.Core.Model;

namespace Jourfin.Templates;

/// <summary>Which side of a spread a page is on; the binding is on the other side.</summary>
public enum PageSide
{
    /// <summary>A single page, not part of a spread.</summary>
    Single,

    /// <summary>A left page: the binding is on its right.</summary>
    Left,

    /// <summary>A right page: the binding is on its left.</summary>
    Right,
}

/// <summary>The page a layout is resolved for.</summary>
/// <param name="Size">The page size in the production's unit, without bleed.</param>
/// <param name="Unit">The production's unit.</param>
/// <param name="Bleed">The bleed in the production's unit; full-bleed slots reach into it.</param>
/// <param name="Side">The page's side in a spread.</param>
public sealed record PageGeometry(Size Size, PageUnit Unit, double Bleed = 0, PageSide Side = PageSide.Single);

/// <summary>A slot placed on a page: its template and its frame in the production's unit.</summary>
/// <param name="Slot">The slot.</param>
/// <param name="Frame">Where it is.</param>
public sealed record ResolvedSlot(SlotTemplate Slot, Rect Frame);

/// <summary>
/// Turns a layout into frames (TEMPLATES.md §3, layout language): a grid of tracks in <c>fr</c>, <c>auto</c> and lengths with
/// gaps and a margin, or free frames; lengths in mm, pt, px and % of the page; slots whose <c>visible</c> is false left out.
/// </summary>
public static class LayoutResolver
{
    /// <summary>Points per millimetre.</summary>
    public const double PointsPerMm = 72 / 25.4;

    /// <summary>Pixels per millimetre for lengths in mm on a page measured in pixels (96 per inch).</summary>
    public const double PixelsPerMm = 96 / 25.4;

    /// <summary>The frames of a layout's visible slots, in their order.</summary>
    /// <param name="layout">The layout.</param>
    /// <param name="page">The page.</param>
    /// <param name="scope">Parameters and bindings for expressions.</param>
    /// <param name="theme">The theme, for the height of text rows sized <c>auto</c>.</param>
    public static IReadOnlyList<ResolvedSlot> Resolve(LayoutTemplate layout, PageGeometry page, BindingScope scope, Theme? theme = null)
    {
        var (w, h) = (page.Size.Width, page.Size.Height);
        var margin = Length(Expressions.Interpolate(layout.Margin, scope), page, w);
        var gutter = layout.GutterSafe is { } g && page.Side != PageSide.Single ? Length(Expressions.Interpolate(g, scope), page, w) : 0;
        var left = margin + (page.Side == PageSide.Right ? gutter : 0);
        var right = margin + (page.Side == PageSide.Left ? gutter : 0);
        var box = new Rect(left, margin, Math.Max(0, w - left - right), Math.Max(0, h - 2 * margin));
        var visible = layout.Slots.Where(s => s.Visible is not { } v || Expressions.Truthy(Expressions.Value(v, scope))).ToList();

        double[] columns = [], rows = [];
        if (layout.Columns.Count > 0 || layout.Rows.Count > 0)
        {
            var gap = Length(Expressions.Interpolate(layout.Gap, scope), page, w);
            columns = Tracks(layout.Columns.Count > 0 ? layout.Columns : ["1fr"], box.Width, gap, page, w, _ => 0);
            rows = Tracks(layout.Rows.Count > 0 ? layout.Rows : ["1fr"], box.Height, gap, page, h, row => AutoHeight(visible, row, page, theme));
            columns = Offsets(columns, gap, box.X);
            rows = Offsets(rows, gap, box.Y);
            double[] Offsets(double[] sizes, double gapSize, double start)
            {
                // Start and size per track, as pairs in one array: [start0, size0, start1, size1, ...].
                var result = new double[sizes.Length * 2];
                var at = start;
                for (var i = 0; i < sizes.Length; i++)
                {
                    result[2 * i] = at;
                    result[2 * i + 1] = sizes[i];
                    at += sizes[i] + gapSize;
                }
                return result;
            }
        }

        var placed = new List<ResolvedSlot>();
        foreach (var slot in visible)
        {
            Rect frame;
            if (slot.Area is { } area && columns.Length > 0)
            {
                var c0 = Math.Clamp(area.Column - 1, 0, columns.Length / 2 - 1);
                var c1 = Math.Clamp(area.Column - 1 + area.ColumnSpan - 1, c0, columns.Length / 2 - 1);
                var r0 = Math.Clamp(area.Row - 1, 0, rows.Length / 2 - 1);
                var r1 = Math.Clamp(area.Row - 1 + area.RowSpan - 1, r0, rows.Length / 2 - 1);
                frame = new Rect(columns[2 * c0], rows[2 * r0], columns[2 * c1] + columns[2 * c1 + 1] - columns[2 * c0], rows[2 * r1] + rows[2 * r1 + 1] - rows[2 * r0]);
            }
            else if (slot.Frame is { } f)
            {
                frame = new Rect(Length(Expressions.Interpolate(f.X, scope), page, w), Length(Expressions.Interpolate(f.Y, scope), page, h),
                    Length(Expressions.Interpolate(f.Width, scope), page, w), Length(Expressions.Interpolate(f.Height, scope), page, h));
            }
            else
            {
                frame = box;
            }
            if (Expressions.Truthy(slot.Text("bleed") is { } b ? Expressions.Value(b, scope) : null) && page.Bleed > 0) frame = Bleed(frame, page);
            placed.Add(new ResolvedSlot(slot, frame));
        }
        return placed;
    }

    /// <summary>A frame that touches a page edge reaches into the bleed on that edge.</summary>
    private static Rect Bleed(Rect r, PageGeometry page)
    {
        const double near = 0.5;
        var (x0, y0, x1, y1) = (r.X, r.Y, r.X + r.Width, r.Y + r.Height);
        if (x0 <= near) x0 = -page.Bleed;
        if (y0 <= near) y0 = -page.Bleed;
        if (x1 >= page.Size.Width - near) x1 = page.Size.Width + page.Bleed;
        if (y1 >= page.Size.Height - near) y1 = page.Size.Height + page.Bleed;
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Sizes of tracks: lengths as given, <c>auto</c> by content, the rest shared by <c>fr</c>.</summary>
    private static double[] Tracks(IReadOnlyList<string> tracks, double available, double gap, PageGeometry page, double along, Func<int, double> auto)
    {
        var sizes = new double[tracks.Count];
        var fractions = new double[tracks.Count];
        var used = gap * Math.Max(0, tracks.Count - 1);
        for (var i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i].Trim();
            if (t.EndsWith("fr", StringComparison.Ordinal) && double.TryParse(t[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var fr))
            {
                fractions[i] = fr;
            }
            else if (t == "auto")
            {
                sizes[i] = auto(i + 1);
                if (sizes[i] <= 0) fractions[i] = 1;
            }
            else
            {
                sizes[i] = Length(t, page, along);
            }
            used += sizes[i];
        }
        var total = fractions.Sum();
        if (total > 0)
        {
            var share = Math.Max(0, available - used) / total;
            for (var i = 0; i < tracks.Count; i++) if (fractions[i] > 0) sizes[i] = fractions[i] * share;
        }
        return sizes;
    }

    /// <summary>The height of a row sized <c>auto</c>: the tallest text that sits in that row only, by its role's size and lines.</summary>
    private static double AutoHeight(IReadOnlyList<SlotTemplate> slots, int row, PageGeometry page, Theme? theme)
    {
        var height = 0.0;
        foreach (var slot in slots.Where(s => s.Area is { } a && a.Row == row && a.RowSpan == 1 && s.Element == "text"))
        {
            var role = TemplateYaml.Map(slot.Properties, "style") is { } style ? TemplateYaml.Text(style, "role") ?? "body" : "body";
            var sizePt = theme?.Type.GetValueOrDefault(role)?.SizePt ?? (role == "heading" ? 22 : 10.5);
            var lines = double.TryParse(slot.Text("lines"), NumberStyles.Float, CultureInfo.InvariantCulture, out var l) ? l : 1;
            height = Math.Max(height, Points(sizePt * 1.3 * lines, page.Unit));
        }
        return height;
    }

    /// <summary>A length in the production's unit: <c>12mm</c>, <c>10pt</c>, <c>40px</c>, <c>50%</c> of a dimension, or a bare number in the unit.</summary>
    /// <param name="text">The length.</param>
    /// <param name="page">The page.</param>
    /// <param name="along">The page dimension a percentage refers to.</param>
    public static double Length(string text, PageGeometry page, double along)
    {
        var t = text.Trim();
        double Parse(string number) => double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        if (t.EndsWith('%')) return Parse(t[..^1]) / 100 * along;
        if (t.EndsWith("mm", StringComparison.Ordinal)) return Millimetres(Parse(t[..^2]), page.Unit);
        if (t.EndsWith("pt", StringComparison.Ordinal)) return Points(Parse(t[..^2]), page.Unit);
        if (t.EndsWith("px", StringComparison.Ordinal)) return page.Unit == PageUnit.Pixels ? Parse(t[..^2]) : Parse(t[..^2]) / PixelsPerMm;
        return Parse(t);
    }

    /// <summary>Millimetres in a unit.</summary>
    public static double Millimetres(double mm, PageUnit unit) => unit == PageUnit.Pixels ? mm * PixelsPerMm : mm;

    /// <summary>Points in a unit.</summary>
    public static double Points(double pt, PageUnit unit) => Millimetres(pt / PointsPerMm, unit);
}
