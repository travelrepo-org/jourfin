using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Jourfin.UI;

/// <summary>
/// A track's profile (TRACKS.md §4): elevation or speed over distance or time, with pauses and photos marked and a
/// selected range shared with the map. The range moves with the keyboard: ←/→ move its end, Ctrl+←/→ its start,
/// Shift+←/→ the whole range, Home/End go to the ends; Escape clears it. Long tracks are thinned to the pixels they get.
/// </summary>
public sealed class ProfileView : Control
{
    /// <summary>The profile's values as (x, y) in the units of the axis, in order of x.</summary>
    public IReadOnlyList<(double X, double Y)> Samples { get; set => (field, x0, x1) = (value, value.Count > 0 ? value[0].X : 0, value.Count > 0 ? value[^1].X : 1); } = [];

    /// <summary>Pauses as ranges of x.</summary>
    public IReadOnlyList<(double From, double To)> Pauses { get; set; } = [];

    /// <summary>Photos as positions on x.</summary>
    public IReadOnlyList<double> Photos { get; set; } = [];

    /// <summary>Where the profile is cut into sections, as positions on x; nothing is drawn across them.</summary>
    public IReadOnlyList<double> Breaks { get; set; } = [];

    /// <summary>The selected range in x, or null.</summary>
    public (double From, double To)? Selection
    {
        get => selection;
        set
        {
            selection = value;
            InvalidateVisual();
        }
    }

    /// <summary>Raised when the person changes the selection, with the new one.</summary>
    public event EventHandler<(double From, double To)?>? SelectionChanged;

    /// <summary>Says a range in words for screen readers, such as "from 1.2 km to 3.8 km, 2.6 km, 41 minutes".</summary>
    public Func<(double From, double To), string>? Describe { get; set; }

    /// <summary>Formats a value of the y axis for its labels, such as "1,250 m".</summary>
    public Func<double, string> FormatY { get; set; } = v => v.ToString("0");

    /// <summary>Formats a value of the x axis for its labels, such as "2 km".</summary>
    public Func<double, string> FormatX { get; set; } = v => v.ToString("0");

    /// <summary>The colour of the line and area.</summary>
    public IBrush Line { get; set; } = Brushes.SteelBlue;

    /// <summary>The colour of the selection.</summary>
    public IBrush Highlight { get; set; } = Brushes.Orange;

    /// <summary>The colour of grid lines and labels.</summary>
    public IBrush Muted { get; set; } = Brushes.Gray;

    private (double From, double To)? selection;
    private double x0;
    private double x1 = 1;
    private double? dragFrom;
    private const double Left = 44;
    private const double Bottom = 18;

    static ProfileView()
    {
        FocusableProperty.OverrideDefaultValue<ProfileView>(true);
    }

    /// <summary>How far one arrow press moves: a hundredth of the profile.</summary>
    public double Step => Math.Max((x1 - x0) / 100, 1e-9);

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ProfilePeer(this);

    private void Change((double From, double To)? value)
    {
        selection = value is { } v ? (Math.Clamp(Math.Min(v.From, v.To), x0, x1), Math.Clamp(Math.Max(v.From, v.To), x0, x1)) : null;
        InvalidateVisual();
        if (selection is { } s && Describe is { } describe) AutomationProperties.SetHelpText(this, describe(s));
        SelectionChanged?.Invoke(this, selection);
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = Step * (e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 10 : 1);
        var current = selection ?? (x0, x0);
        switch (e.Key)
        {
            case Key.Left or Key.Right:
                var d = e.Key == Key.Left ? -step : step;
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Change((current.From + d, current.To + d));
                else if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) Change((current.From + d, Math.Max(current.To, current.From + d)));
                else Change((current.From, Math.Max(current.From, current.To + d)));
                e.Handled = true;
                break;
            case Key.Home:
                Change((x0, current.To));
                e.Handled = true;
                break;
            case Key.End:
                Change((current.From, x1));
                e.Handled = true;
                break;
            case Key.Escape when selection is not null:
                Change(null);
                e.Handled = true;
                break;
        }
        base.OnKeyDown(e);
    }

    private double ToX(double px) => x0 + (px - Left) / Math.Max(1, Bounds.Width - Left - 8) * (x1 - x0);

    private double ToPx(double x) => Left + (x - x0) / Math.Max(1e-9, x1 - x0) * Math.Max(1, Bounds.Width - Left - 8);

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        dragFrom = ToX(e.GetPosition(this).X);
        Change((dragFrom.Value, dragFrom.Value));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (dragFrom is not { } from) return;
        var x = ToX(e.GetPosition(this).X);
        // While dragging only the picture changes; the owner hears the end of the drag.
        selection = (Math.Clamp(Math.Min(from, x), x0, x1), Math.Clamp(Math.Max(from, x), x0, x1));
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (dragFrom is null) return;
        dragFrom = null;
        e.Pointer.Capture(null);
        Change(selection is { } s && s.To - s.From > Step / 4 ? s : null);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (Samples.Count < 2 || w < Left + 20 || h < Bottom + 20) return;
        var top = 6.0;
        var plotH = h - Bottom - top;
        var ys = Samples.Select(s => s.Y).Where(double.IsFinite).ToList();
        if (ys.Count == 0) return;
        var (y0, y1) = (ys.Min(), ys.Max());
        if (y1 - y0 < 1) (y0, y1) = (y0 - 1, y1 + 1);
        var pad = (y1 - y0) * 0.08;
        (y0, y1) = (y0 - pad, y1 + pad);
        double Py(double y) => top + (1 - (y - y0) / (y1 - y0)) * plotH;

        var muted = new Pen(Muted, 0.6);
        var typeface = new Typeface(FontFamily.Default);
        foreach (var f in new[] { 0.0, 0.5, 1.0 })
        {
            var y = y0 + pad + (y1 - y0 - 2 * pad) * f;
            context.DrawLine(muted, new Point(Left, Py(y)), new Point(w - 8, Py(y)));
            var text = new FormattedText(FormatY(y), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, Muted);
            context.DrawText(text, new Point(Left - text.Width - 6, Py(y) - text.Height / 2));
        }
        foreach (var f in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
        {
            var x = x0 + (x1 - x0) * f;
            var text = new FormattedText(FormatX(x), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, Muted);
            context.DrawText(text, new Point(Math.Clamp(ToPx(x) - text.Width / 2, Left - 4, w - text.Width - 2), h - Bottom + 3));
        }

        foreach (var (from, to) in Pauses)
        {
            context.FillRectangle(new SolidColorBrush(Colors.Gray, 0.18), new Rect(new Point(ToPx(from), top), new Point(Math.Max(ToPx(from) + 2, ToPx(to)), top + plotH)));
        }

        // Thinned to two values per pixel column: the lowest and highest, so peaks stay visible on long tracks.
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            var breaks = new Queue<double>(Breaks.Order());
            var started = false;
            var column = -1;
            double lo = 0, hi = 0, colX = 0;
            void Flush()
            {
                if (column < 0) return;
                var p1 = new Point(colX, Py(lo));
                var p2 = new Point(colX, Py(hi));
                if (!started)
                {
                    g.BeginFigure(p1, false);
                    started = true;
                }
                else g.LineTo(p1);
                if (hi != lo) g.LineTo(p2);
            }
            foreach (var (x, y) in Samples)
            {
                if (!double.IsFinite(y)) continue;
                if (breaks.Count > 0 && x >= breaks.Peek())
                {
                    breaks.Dequeue();
                    Flush();
                    column = -1;
                    if (started) g.EndFigure(false);
                    started = false;
                }
                var c = (int)ToPx(x);
                if (c != column)
                {
                    Flush();
                    column = c;
                    colX = c;
                    lo = hi = y;
                }
                else
                {
                    lo = Math.Min(lo, y);
                    hi = Math.Max(hi, y);
                }
            }
            Flush();
            if (started) g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(Line, 1.6), geometry);

        foreach (var x in Photos)
        {
            context.DrawEllipse(Highlight, null, new Point(ToPx(x), top + plotH - 3), 2.5, 2.5);
        }

        if (selection is { } s)
        {
            var a = ToPx(s.From);
            var b = Math.Max(a + 1, ToPx(s.To));
            context.FillRectangle(new SolidColorBrush(Highlight is ISolidColorBrush hb ? hb.Color : Colors.Orange, 0.16), new Rect(new Point(a, top), new Point(b, top + plotH)));
            var edge = new Pen(Highlight, 1.5);
            context.DrawLine(edge, new Point(a, top), new Point(a, top + plotH));
            context.DrawLine(edge, new Point(b, top), new Point(b, top + plotH));
        }
        if (IsFocused) context.DrawRectangle(null, new Pen(Highlight, 1, new DashStyle([2, 2], 0)), new Rect(0.5, 0.5, w - 1, h - 1));
    }

    /// <summary>Tells screen readers what the profile is and which range is selected.</summary>
    private sealed class ProfilePeer(ProfileView owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string? GetHelpTextCore() =>
            owner.Selection is { } s && owner.Describe is { } describe ? describe(s) : base.GetHelpTextCore();
    }
}
