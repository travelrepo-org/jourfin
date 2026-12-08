using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jourfin.Core.Model;
using Jourfin.Rendering.Pages;
using Jourfin.UI;
using SkiaSharp;
using Jourfin.Core;
using Page = Jourfin.Core.Model.Page;
using Rect = Jourfin.Core.Rect;

namespace Jourfin.Desktop;

/// <summary>
/// The Pages editor (T06, JOURFIN_UX §4): the open page drawn by the scene renderer at its aspect, with a ruler, the
/// safe area, element frames that can be selected, moved and resized with the mouse or the keyboard, crop mode,
/// inline text editing, and the filmstrip of pages to open, add, duplicate, move and remove.
/// </summary>
public static class PageEditorView
{
    private const double FitWidth = 760;
    private static readonly ConditionalWeakTable<Page, Dictionary<int, Bitmap>> Renders = [];

    /// <summary>The toolbar's actions: zoom, the template gallery, "Reset to template", add page.</summary>
    public static Control Actions(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var zoomOut = Ui.IconButton("chevron-down", s["ZoomOut"]);
        zoomOut.Click += (_, _) => { m.EditorZoom = Math.Max(0.5, (m.EditorZoom == 0 ? 1 : m.EditorZoom) / 1.25); m.Refresh(); };
        var fit = Ui.Button(m.EditorZoom == 0 ? s["ZoomFit"] : $"{m.EditorZoom * 100:0} %", null, "ghost", "compact");
        ToolTip.SetTip(fit, s["ZoomFit"]);
        AutomationProperties.SetName(fit, s["ZoomFit"]);
        fit.Click += (_, _) => { m.EditorZoom = 0; m.Refresh(); };
        var zoomIn = Ui.IconButton("chevron-up", s["ZoomIn"]);
        zoomIn.Click += (_, _) => { m.EditorZoom = Math.Min(4, (m.EditorZoom == 0 ? 1 : m.EditorZoom) * 1.25); m.Refresh(); };
        var layout = Ui.IconButton("layout-grid", s["ChangeLayout"]);
        ToolTip.SetTip(layout, s["ChangeLayout"]);
        layout.Flyout = Gallery(w, add: false);
        layout.IsEnabled = m.OpenPage is not null;
        var reset = Ui.IconButton("rotate-ccw", s["ResetToTemplate"]);
        reset.IsEnabled = m.OpenPage is { Template: not null, Edited: true };
        reset.Click += (_, _) => m.ApplyTemplate(m.OpenPage!.Template!, reset: true);
        var add = Ui.IconButton("plus", s["AddPageFromTemplate"], "primary");
        ToolTip.SetTip(add, s["AddPageFromTemplate"]);
        add.Flyout = Gallery(w, add: true);
        ToolTip.SetTip(reset, s["ResetToTemplate"]);
        return Ui.H(6, Ui.H(0, zoomOut, fit, zoomIn), layout, reset, add);
    }

    /// <summary>The template gallery: the page templates that fit the production, for "Change layout" or "Add page".</summary>
    private static Flyout Gallery(MainWindow w, bool add)
    {
        var m = w.Model;
        var s = m.Strings;
        var list = Ui.V(4);
        foreach (var template in m.PageTemplates())
        {
            var name = template.Name(s.Language);
            var b = new Button
            {
                Content = Ui.Columns("Auto,*", Ui.Icon(template.Id.Contains("cover", StringComparison.Ordinal) ? "book-open" : template.Id.Contains("map", StringComparison.Ordinal) || template.Id.Contains("summary", StringComparison.Ordinal) ? "map" : template.Id.Contains("text", StringComparison.Ordinal) ? "type" : "images", 16, "Accent"),
                    Ui.V(1, Ui.Line(name), Ui.Text(template.Id, "caption")).Margin(10, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            }.Classed("row").Named(name);
            if (!add && m.OpenPage?.Template == template.Id) b.Classes.Add("selected");
            b.Click += (_, _) =>
            {
                if (add) m.AddPage(template.Id);
                else m.ApplyTemplate(template.Id);
            };
            list.Children.Add(b);
        }
        return new Flyout { Content = new ScrollViewer { Content = list, MaxHeight = 420, Width = 300 }, Placement = PlacementMode.BottomEdgeAlignedRight };
    }

    /// <summary>Builds the editor for the open production.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var production = m.OpenProduction!;
        var page = m.OpenPage;
        var strip = Filmstrip(w, production);
        DockPanel.SetDock(strip, Dock.Bottom);
        var dock = new DockPanel();
        dock.Children.Add(strip);
        if (page is null)
        {
            dock.Children.Add(Ui.EmptyState("file", production.Title, s["NoPagesYet"], Ui.Button(s["BuildDraft"], "book-open", "primary").Also(b => b.Click += async (_, _) => await m.BuildDraftAsync())));
            return dock;
        }
        dock.Children.Add(Canvas(w, production, page));
        return dock;
    }

    /// <summary>The pixels per unit of the canvas at the current zoom.</summary>
    public static double Scale(ShellModel m, Production production) => FitWidth * (m.EditorZoom == 0 ? 1 : m.EditorZoom) / production.PageSize.Width;

    private static Bitmap? Render(ShellModel m, Page page, int width)
    {
        var cache = Renders.GetOrCreateValue(page);
        if (cache.TryGetValue(width, out var known)) return known;
        if (m.EditorContext() is not { } context) return null;
        var (bitmap, _) = PageRenderer.Render(context, page, width);
        using (bitmap)
        {
            var result = new WriteableBitmap(new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Premul);
            using (var locked = result.Lock())
            {
                var bytes = bitmap.Bytes;
                for (var y = 0; y < bitmap.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(bytes, y * bitmap.RowBytes, locked.Address + y * locked.RowBytes, bitmap.Width * 4);
                }
            }
            if (cache.Count > 3) cache.Clear();
            cache[width] = result;
            return result;
        }
    }

    private static Control Canvas(MainWindow w, Production production, Page page)
    {
        var m = w.Model;
        var s = m.Strings;
        var scale = Scale(m, production);
        var (width, height) = (production.PageSize.Width * scale, production.PageSize.Height * scale);
        var image = new Image { Source = Render(m, page, (int)Math.Round(width)), Width = width, Height = height };
        AutomationProperties.SetName(image, s.Format("PageOf", production.Pages.ToList().FindIndex(p => p.Id == page.Id) + 1, production.Pages.Count));
        var overlay = new Canvas { Width = width, Height = height, Background = Brushes.Transparent };
        overlay.PointerPressed += (_, e) => { if (e.Source == overlay) m.SelectElement(null); };

        // The safe area as a dashed line, never the only sign of anything.
        var safe = SafeMargin(m, production);
        if (safe > 0)
        {
            var r = new Rectangle { Width = width - 2 * safe * scale, Height = height - 2 * safe * scale, StrokeDashArray = [4, 4], StrokeThickness = 1, IsHitTestVisible = false };
            r.Res(Shape.StrokeProperty, "Line.Strong");
            Avalonia.Controls.Canvas.SetLeft(r, safe * scale);
            Avalonia.Controls.Canvas.SetTop(r, safe * scale);
            overlay.Children.Add(r);
        }
        foreach (var element in page.Elements) overlay.Children.Add(Frame(w, production, element, scale));

        var paper = new Border { Child = new Panel { Children = { image, overlay } }, BoxShadow = BoxShadows.Parse("0 1 4 0 #26000000"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var ruler = Ruler(production, scale, width);
        var stack = Ui.V(4, ruler.Also(r => r.HorizontalAlignment = HorizontalAlignment.Center), paper).Margin(24, 12, 24, 24);
        var hint = Ui.Text(m.CropMode ? s["CropModeHint"] : s["EditorKeys"], "caption").Margin(24, 8, 24, 0);
        var scroll = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var dock = new DockPanel();
        DockPanel.SetDock(hint, Dock.Top);
        dock.Children.Add(hint);
        dock.Children.Add(scroll);
        if (m.SelectedElements.Count > 0 && m.SelectedElements[0] is var first) Dispatcher.UIThread.Post(() => Focus(w, first), DispatcherPriority.Loaded);
        return dock;
    }

    private static double SafeMargin(ShellModel m, Production production) =>
        production.Preset is { } id && m.Templates.For(m.Workspace!.Document.Templates).Preset(id) is { } preset
            ? Jourfin.Templates.LayoutResolver.Millimetres(preset.SafeMarginMm, production.Unit) : 0;

    /// <summary>Ticks every 10 units, labelled every 50.</summary>
    private static Control Ruler(Production production, double scale, double width)
    {
        var c = new Canvas { Width = width, Height = 16, IsHitTestVisible = false };
        var step = production.Unit == PageUnit.Millimetres ? 10 : 100;
        for (var v = 0; v <= production.PageSize.Width; v += step)
        {
            var x = v * scale;
            var big = v % (step * 5) == 0;
            var tick = new Line { StartPoint = new Point(x, big ? 4 : 10), EndPoint = new Point(x, 16), StrokeThickness = 1 };
            tick.Res(Shape.StrokeProperty, "Text.Subtle");
            c.Children.Add(tick);
            if (big && v > 0)
            {
                var label = Ui.Text(v.ToString(System.Globalization.CultureInfo.InvariantCulture), "caption");
                label.FontSize = 9;
                Avalonia.Controls.Canvas.SetLeft(label, x + 2);
                Avalonia.Controls.Canvas.SetTop(label, -2);
                c.Children.Add(label);
            }
        }
        return c;
    }

    /// <summary>Focuses an element's frame after the editor was rebuilt.</summary>
    public static void Focus(MainWindow w, Guid element) =>
        w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "el-" + element.ToString("N"))?.Focus();

    private static Control Frame(MainWindow w, Production production, Element element, double scale)
    {
        var m = w.Model;
        var s = m.Strings;
        var selected = m.SelectedElements.Contains(element.Id.Value);
        var box = new Border { BorderThickness = new Thickness(selected ? 2 : 1), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent };
        if (selected) box.Res(Border.BorderBrushProperty, "Accent");
        var frame = new Button
        {
            Name = "el-" + element.Id.Value.ToString("N"),
            Width = Math.Max(6, element.Frame.Width * scale),
            Height = Math.Max(6, element.Frame.Height * scale),
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = box,
            Tag = element.Id.Value,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        }.Classed("frame");
        AutomationProperties.SetName(frame, m.Describe(element) + (selected ? ", " + s["Selected"] : ""));
        Avalonia.Controls.Canvas.SetLeft(frame, element.Frame.X * scale);
        Avalonia.Controls.Canvas.SetTop(frame, element.Frame.Y * scale);
        frame.PointerEntered += (_, _) => { if (!selected) box.Res(Border.BorderBrushProperty, "Line.Strong"); };
        frame.PointerExited += (_, _) => { if (!selected) box.BorderBrush = Brushes.Transparent; };
        frame.GotFocus += (_, _) =>
        {
            if (m.SelectedElements.Count == 1 && m.SelectedElements[0] == element.Id.Value) return;
            if (m.SelectedElements.Contains(element.Id.Value)) return;
            Dispatcher.UIThread.Post(() => m.SelectElement(element.Id.Value));
        };
        frame.AddHandler(InputElement.KeyDownEvent, (_, e) => Keys(w, element, e), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        frame.DoubleTapped += (_, _) =>
        {
            if (element is TextElement t) EditText(w, frame, t, scale);
            else if (element is MediaElement) { m.SelectElement(element.Id.Value); m.CropMode = true; m.Refresh(); }
        };

        // Dragging moves, the handle at the bottom right resizes; both snap to the page, the safe area and the other elements.
        Point? from = null;
        Rect origin = element.Frame;
        var resizing = false;
        frame.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(frame).Properties.IsLeftButtonPressed) return;
            if (!selected) m.SelectElement(element.Id.Value, e.KeyModifiers.HasFlag(Shortcuts.Command));
            from = e.GetPosition(frame.Parent as Visual);
            origin = element.Frame;
            var at = e.GetPosition(frame);
            resizing = at.X > frame.Width - 12 && at.Y > frame.Height - 12;
            e.Pointer.Capture(frame);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        frame.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (from is not { } start) return;
            var now = e.GetPosition(frame.Parent as Visual);
            var (dx, dy) = ((now.X - start.X) / scale, (now.Y - start.Y) / scale);
            if (resizing)
            {
                frame.Width = Math.Max(6, (origin.Width + dx) * scale);
                frame.Height = Math.Max(6, (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? (origin.Width + dx) * origin.Height / origin.Width : origin.Height + dy) * scale);
            }
            else
            {
                var (x, y) = Snap(m, production, element, origin.X + dx, origin.Y + dy);
                Avalonia.Controls.Canvas.SetLeft(frame, x * scale);
                Avalonia.Controls.Canvas.SetTop(frame, y * scale);
            }
        });
        frame.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (from is null) return;
            from = null;
            e.Pointer.Capture(null);
            var x = Avalonia.Controls.Canvas.GetLeft(frame) / scale;
            var y = Avalonia.Controls.Canvas.GetTop(frame) / scale;
            if (resizing) m.SetFrame(origin with { Width = Math.Round(frame.Width / scale, 2), Height = Math.Round(frame.Height / scale, 2) });
            else if (Math.Abs(x - origin.X) > 0.05 || Math.Abs(y - origin.Y) > 0.05) m.MoveSelection(Math.Round(x - origin.X, 2), Math.Round(y - origin.Y, 2));
        });
        if (!selected) return frame;

        // Handles at the corners of the selected element; the one at the bottom right drags to resize.
        var handles = new Grid { IsHitTestVisible = false };
        foreach (var (h, v) in new[] { (HorizontalAlignment.Left, VerticalAlignment.Top), (HorizontalAlignment.Right, VerticalAlignment.Top), (HorizontalAlignment.Left, VerticalAlignment.Bottom), (HorizontalAlignment.Right, VerticalAlignment.Bottom) })
        {
            handles.Children.Add(new Border { Width = 8, Height = 8, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(1), HorizontalAlignment = h, VerticalAlignment = v, Margin = new Thickness(-5) }
                .Res(Border.BorderBrushProperty, "Accent").Res(Border.BackgroundProperty, "Bg.Raised"));
        }
        if (!(m.CropMode && element is MediaElement)) box.Child = handles;
        else box.Child = new Panel { Children = { handles, Ui.Pill(s["CropMode"], "crop", "Accent", "Text.OnAccent").Also(p => { p.HorizontalAlignment = HorizontalAlignment.Left; p.VerticalAlignment = VerticalAlignment.Top; p.Margin = new Thickness(6); }) } };
        return frame;
    }

    /// <summary>Snaps a moved frame's edges to the page edges, the safe area and other elements within 2 units, else to whole units.</summary>
    private static (double X, double Y) Snap(ShellModel m, Production production, Element element, double x, double y)
    {
        var page = m.OpenPage!;
        var safe = SafeMargin(m, production);
        var xs = new List<double> { 0, production.PageSize.Width, safe, production.PageSize.Width - safe };
        var ys = new List<double> { 0, production.PageSize.Height, safe, production.PageSize.Height - safe };
        foreach (var other in page.Elements.Where(e => e.Id != element.Id))
        {
            xs.AddRange([other.Frame.X, other.Frame.X + other.Frame.Width]);
            ys.AddRange([other.Frame.Y, other.Frame.Y + other.Frame.Height]);
        }
        double One(double value, double size, List<double> lines)
        {
            foreach (var line in lines)
            {
                if (Math.Abs(value - line) < 2) return line;
                if (Math.Abs(value + size - line) < 2) return line - size;
            }
            return Math.Round(value);
        }
        return (One(x, element.Frame.Width, xs), One(y, element.Frame.Height, ys));
    }

    private static void Keys(MainWindow w, Element element, KeyEventArgs e)
    {
        var m = w.Model;
        if (m.Workspace is not { ReadOnly: false }) return;
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var fine = e.KeyModifiers.HasFlag(Shortcuts.Command);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var step = shift ? 10 : fine ? 0.1 : 1;
        var (dx, dy) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        bool? done = null;
        if (m.CropMode && element is MediaElement)
        {
            var pan = shift ? 0.1 : 0.01;
            done = e.Key switch
            {
                Key.Left or Key.Right or Key.Up or Key.Down => m.Crop(dx * pan, dy * pan),
                Key.OemPlus or Key.Add => m.Crop(0, 0, 1.1),
                Key.OemMinus or Key.Subtract => m.Crop(0, 0, 1 / 1.1),
                Key.D0 or Key.NumPad0 => m.ResetCrop(),
                Key.Enter or Key.Escape => Leave(m),
                _ => null,
            };
        }
        else if (dx != 0 || dy != 0)
        {
            done = alt ? m.ResizeSelection(dx * step, dy * step) : m.MoveSelection(dx * step, dy * step);
        }
        else
        {
            done = e.Key switch
            {
                Key.OemOpenBrackets => m.RotateSelection(shift ? -15 : -1),
                Key.OemCloseBrackets => m.RotateSelection(shift ? 15 : 1),
                Key.M when e.KeyModifiers == KeyModifiers.None => m.MirrorSelection(),
                Key.Delete or Key.Back => m.RemoveSelection(),
                Key.Enter when element is MediaElement => Enter(m),
                Key.Enter when element is TextElement t => EditText(w, (Button)e.Source!, t, Scale(m, m.OpenProduction!)),
                Key.Escape => Clear(m),
                _ => null,
            };
        }
        if (done is null) return;
        e.Handled = true;
        if (m.SelectedElements.FirstOrDefault() is var id && id != Guid.Empty) Dispatcher.UIThread.Post(() => Focus(w, id), DispatcherPriority.Loaded);
    }

    private static bool Leave(ShellModel m)
    {
        m.CropMode = false;
        m.Refresh();
        return true;
    }

    private static bool Enter(ShellModel m)
    {
        m.CropMode = true;
        m.Refresh();
        return true;
    }

    private static bool Clear(ShellModel m)
    {
        m.SelectElement(null);
        return true;
    }

    /// <summary>Edits a text in place: Ctrl+Enter or leaving the box keeps it, Escape does not.</summary>
    private static bool EditText(MainWindow w, Button frame, TextElement text, double scale)
    {
        var m = w.Model;
        if (frame.Parent is not Canvas canvas) return false;
        var box = new TextBox
        {
            Text = text.Text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Width = Math.Max(160, text.Frame.Width * scale),
            MinHeight = Math.Max(32, text.Frame.Height * scale),
        };
        AutomationProperties.SetName(box, m.Strings["EditText"]);
        Avalonia.Controls.Canvas.SetLeft(box, text.Frame.X * scale);
        Avalonia.Controls.Canvas.SetTop(box, text.Frame.Y * scale);
        canvas.Children.Add(box);
        var done = false;
        void Commit(bool keep)
        {
            if (done) return;
            done = true;
            canvas.Children.Remove(box);
            if (keep && box.Text != text.Text) m.SetText(box.Text ?? "");
            Dispatcher.UIThread.Post(() => Focus(w, text.Id.Value), DispatcherPriority.Loaded);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Commit(false); e.Handled = true; }
            else if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(Shortcuts.Command)) { Commit(true); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Commit(true);
        Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Loaded);
        return true;
    }

    private static Control Filmstrip(MainWindow w, Production production)
    {
        var m = w.Model;
        var s = m.Strings;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var open = m.OpenPage;
        var thumbWidth = 120;
        for (var i = 0; i < production.Pages.Count; i++)
        {
            var page = production.Pages[i];
            var height = thumbWidth * production.PageSize.Height / production.PageSize.Width;
            var picture = new Image { Source = Render(m, page, thumbWidth), Width = thumbWidth, Height = height };
            var number = Ui.Text((i + 1).ToString(s.Culture) + (page.Edited ? " · " + s["EditedPage"] : ""), "caption");
            var b = new Button { Padding = new Thickness(4), Content = Ui.V(4, new Border { Child = picture, BorderThickness = new Thickness(1) }.Res(Border.BorderBrushProperty, "Line"), number), Tag = page.Id.Value }.Classed("tile");
            if (open?.Id == page.Id) b.Classes.Add("selected");
            var name = s.Format("PageOf", i + 1, production.Pages.Count) + (page.Template is { } t && m.Templates.Page(t) is { } tpl ? ", " + tpl.Name(s.Language) : "") + (page.Edited ? ", " + s["EditedPage"] : "");
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => m.OpenPageInEditor(page.Id.Value);
            row.Children.Add(b);
        }
        var tools = Ui.V(6,
            Ui.IconButton("chevron-left", s["MovePageEarlier"]).Also(b => b.Click += (_, _) => m.MovePageBy(-1)),
            Ui.IconButton("chevron-right", s["MovePageLater"]).Also(b => b.Click += (_, _) => m.MovePageBy(1)),
            Ui.IconButton("copy", s["DuplicatePage"]).Also(b => b.Click += (_, _) => m.DuplicatePage()),
            Ui.IconButton("trash-2", s["RemovePage"]).Also(b => b.Click += (_, _) => m.RemovePage()));
        tools.IsVisible = open is not null;
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(scroll, s["Filmstrip"]);
        var grid = Ui.Columns("*,Auto", scroll, new WrapPanel { Orientation = Orientation.Vertical, MaxHeight = 120, Children = { tools } }.Margin(10, 0, 0, 0));
        return new Border { Child = grid, Padding = new Thickness(20, 10), BorderThickness = new Thickness(0, 1, 0, 0) }.Res(Border.BorderBrushProperty, "Line").Res(Border.BackgroundProperty, "Bg.Subtle");
    }
}
