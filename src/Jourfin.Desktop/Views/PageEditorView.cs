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
    private const string TrayFormat = "jourfin-tray-photo";
    private const string PageFormat = "jourfin-page";
    private static readonly DataFormat<string> Tray = DataFormat.CreateStringApplicationFormat(TrayFormat);
    private static readonly DataFormat<string> PageDrag = DataFormat.CreateStringApplicationFormat(PageFormat);
    private static ConditionalWeakTable<Page, Dictionary<int, Bitmap>> Renders = [];

    /// <summary>Forgets every page picture, as when street tiles arrived.</summary>
    public static void Forget() => Renders = [];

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
        var tray = PhotoTray(w);
        DockPanel.SetDock(tray, Dock.Bottom);
        dock.Children.Add(tray);
        if (m.OpenCalendar is { } calendar)
        {
            var months = MonthStrip(w, calendar);
            DockPanel.SetDock(months, Dock.Bottom);
            dock.Children.Add(months);
        }
        dock.Children.Add(Canvas(w, production, page));
        return dock;
    }

    /// <summary>
    /// A calendar's months (T11): each a drop target for photos from the tray, with its photos and how many; a click
    /// opens the month's page. Above them the library filter by trip and "spread these photos over the months".
    /// </summary>
    private static Control MonthStrip(MainWindow w, Production calendar)
    {
        var m = w.Model;
        var s = m.Strings;
        var settings = calendar.Calendar!;
        var culture = System.Globalization.CultureInfo.GetCultureInfo(settings.Locale is { Length: > 0 } l ? l : "en");
        var photos = m.CalendarPhotos();
        var library = m.Workspace!.Document.Library.ToDictionary(x => x.Id);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var month in settings.AllMonths)
        {
            var mine = photos.TryGetValue(month, out var list) ? list : [];
            var thumbs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 30 };
            foreach (var id in mine.Take(3))
            {
                if (library.GetValueOrDefault(id) is { } item) thumbs.Children.Add(new Image { Source = m.Thumbnail(item), Width = 30, Height = 30, Stretch = Stretch.UniformToFill });
            }
            var name = month.OnDayOfMonth(1).ToString("MMMM", culture);
            var b = new Button { Padding = new Thickness(6, 4), MinWidth = 104, Content = Ui.V(3, Ui.Text(name, "strong"), thumbs), Tag = month }.Classed("tile");
            AutomationProperties.SetName(b, s.Format("MonthPhotos", month.OnDayOfMonth(1).ToString("MMMM yyyy", culture), mine.Count));
            if (m.OpenPage is { } open && (open.Month ?? open.Week?.ToYearMonth()) == month && open.Template != "jourfin.pages.calendar-cover") b.Classes.Add("selected");
            b.Click += (_, _) =>
            {
                if (calendar.Pages.FirstOrDefault(p => p.Month == month && p.Template != "jourfin.pages.calendar-cover") is { } page) m.OpenPageInEditor(page.Id.Value);
            };
            if (mine.Count > 0)
            {
                var menu = new ContextMenu();
                foreach (var id in mine)
                {
                    var item = new MenuItem { Header = s["RemoveFromMonth"] + ": " + (library.GetValueOrDefault(id)?.Name ?? "") };
                    item.Click += (_, _) => m.RemoveFromMonth(id.Value, month);
                    menu.Items.Add(item);
                }
                b.ContextMenu = menu;
            }
            DragDrop.SetAllowDrop(b, true);
            b.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.TryGetValue(Tray) is not null ? DragDropEffects.Copy : DragDropEffects.None);
            b.AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                if (e.DataTransfer.TryGetValue(Tray) is { } text && Guid.TryParse(text, out var media)) m.AssignToMonth(media, month);
                e.Handled = true;
            });
            row.Children.Add(b);
        }
        var trips = new List<(Guid? Id, string Name)> { (null, s["AllPhotos"]) };
        trips.AddRange(m.Workspace.Document.TripSnapshots.Select(t => ((Guid?)t.Id.Value, t.Title)));
        var filter = new ComboBox { ItemsSource = trips.Select(t => t.Name).ToList(), SelectedIndex = Math.Max(0, trips.FindIndex(t => t.Id == m.CalendarTrip)), MinWidth = 160, IsVisible = trips.Count > 1 };
        AutomationProperties.SetName(filter, s["Field.Trip"]);
        filter.SelectionChanged += (_, _) => { if (filter.SelectedIndex >= 0) { m.CalendarTrip = trips[filter.SelectedIndex].Id; m.Refresh(); } };
        var spread = Ui.Button(s["SpreadOverMonths"], "calendar", "compact");
        spread.IsEnabled = m.Workspace is { ReadOnly: false };
        spread.Click += (_, _) => m.SpreadOverMonths();
        var hint = Ui.Text(s["MonthStripHint"], "caption").Also(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; });
        ToolTip.SetTip(hint, s["MonthStripHint"]);
        var head = Ui.Columns("Auto,*,Auto", Ui.Text(s["MonthStrip"], "strong").Also(t => t.VerticalAlignment = VerticalAlignment.Center), hint.Margin(8, 0), Ui.H(8, filter, spread)).Margin(0, 0, 0, 6);
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(scroll, s["MonthStrip"]);
        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        body.Children.Add(scroll);
        return new Border { Child = body, Padding = new Thickness(20, 8), BorderThickness = new Thickness(0, 1, 0, 0) }.Res(Border.BorderBrushProperty, "Line").Res(Border.BackgroundProperty, "Bg.Subtle");
    }

    /// <summary>
    /// The tray: photos of the page's chapter not on a page yet, then the rest of the library; dragged onto a frame
    /// they replace its photo, onto the page they become a new one. Enter places the focused one on the page.
    /// </summary>
    private static Control PhotoTray(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var list = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var calendar = m.OpenCalendar;
        foreach (var item in (calendar is null ? m.TrayPhotos() : m.CalendarCandidates()).Take(120))
        {
            var side = calendar is null ? 72 : 52;
            var tile = new Button { Padding = new Thickness(2), Width = side, Height = side, Content = new Image { Source = m.Thumbnail(item), Stretch = Stretch.UniformToFill }, Tag = item.Id.Value }.Classed("tile");
            AutomationProperties.SetName(tile, s.Format("TrayPhoto", item.Name));
            ToolTip.SetTip(tile, item.Name);
            var production = m.OpenProduction!;
            // In a calendar a photo goes to the open page's month; in a book onto the page.
            tile.Click += (_, _) =>
            {
                if (calendar is not null && m.OpenPage is { } open && (open.Month ?? open.Week?.ToYearMonth()) is { } month) m.AssignToMonth(item.Id.Value, month);
                else m.PlacePhoto(item.Id.Value, m.Selected.FirstOrDefault() is PhotoElement p ? p.Id.Value : null, production.PageSize.Width / 2, production.PageSize.Height / 2);
            };
            PointerPressedEventArgs? pressed = null;
            Point start = default;
            tile.AddHandler(InputElement.PointerPressedEvent, (_, e) => { pressed = e; start = e.GetPosition(tile); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            tile.AddHandler(InputElement.PointerReleasedEvent, (_, _) => pressed = null, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            tile.AddHandler(InputElement.PointerMovedEvent, async (_, e) =>
            {
                if (pressed is not { } down || !e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed || m.Workspace is not { ReadOnly: false }) return;
                var at = e.GetPosition(tile);
                if (Math.Abs(at.X - start.X) + Math.Abs(at.Y - start.Y) < 6) return;
                pressed = null;
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(Tray, item.Id.Value.ToString()));
                await DragDrop.DoDragDropAsync(down, data, DragDropEffects.Copy);
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            list.Children.Add(tile);
        }
        var head = Ui.H(8, Ui.Text(s["Tray"], "strong"), Ui.Text(list.Children.Count == 0 ? s["TrayEmpty"] : s["TrayHint"], "caption")).Margin(0, 0, 0, 6);
        var scroll = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(scroll, s["Tray"]);
        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        if (list.Children.Count > 0) body.Children.Add(scroll);
        return new Border { Child = body, Padding = new Thickness(20, 8), BorderThickness = new Thickness(0, 1, 0, 0) }.Res(Border.BorderBrushProperty, "Line").Res(Border.BackgroundProperty, "Bg.Subtle");
    }

    /// <summary>The pixels per unit of the canvas at the current zoom.</summary>
    public static double Scale(ShellModel m, Production production) => FitWidth * (m.EditorZoom == 0 ? Fit(production) : m.EditorZoom) / production.PageSize.Width;

    /// <summary>
    /// "Fit" for a calendar: its month strip and tray leave less height, so a sheet is fitted to about 270 pixels high
    /// as well as to the width; books keep fitting the width.
    /// </summary>
    private static double Fit(Production production) =>
        production.Kind != ProductionKind.Calendar ? 1 : Math.Min(1, 270 / (FitWidth * production.PageSize.Height / production.PageSize.Width));

    private static Bitmap? Render(ShellModel m, Page page, int width)
    {
        var cache = Renders.GetOrCreateValue(page);
        if (cache.TryGetValue(width, out var known)) return known;
        if (m.EditorContext() is not { } context) return null;
        if (page.Elements.OfType<MapElement>().Any()) _ = m.FetchStreetTilesAsync();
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
        // A group's box, dashed, around the selected elements when there are several.
        if (m.Selected.Count > 1)
        {
            var sel = m.Selected;
            var (gx, gy) = (sel.Min(e => e.Frame.X), sel.Min(e => e.Frame.Y));
            var box = new Rectangle { Width = (sel.Max(e => e.Frame.X + e.Frame.Width) - gx) * scale + 8, Height = (sel.Max(e => e.Frame.Y + e.Frame.Height) - gy) * scale + 8, StrokeDashArray = [3, 3], StrokeThickness = 1.5, IsHitTestVisible = false };
            box.Res(Shape.StrokeProperty, "Accent");
            Avalonia.Controls.Canvas.SetLeft(box, gx * scale - 4);
            Avalonia.Controls.Canvas.SetTop(box, gy * scale - 4);
            overlay.Children.Add(box);
        }
        var guides = new Canvas { Name = "guides", IsHitTestVisible = false, Width = width, Height = height };
        overlay.Children.Add(guides);

        // Photos dropped from the tray: into the frame under the pointer, else as a new photo there.
        DragDrop.SetAllowDrop(overlay, true);
        overlay.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.TryGetValue(Tray) is not null ? DragDropEffects.Copy : DragDropEffects.None);
        overlay.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(Tray) is not { } text || !Guid.TryParse(text, out var media)) return;
            var at = e.GetPosition(overlay);
            Guid? target = (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { Tag: Guid id } ? id : null;
            m.PlacePhoto(media, target, at.X / scale, at.Y / scale);
            e.Handled = true;
        });

        var paper = new Border { Child = new Panel { Children = { image, overlay } }, BoxShadow = BoxShadows.Parse("0 1 4 0 #26000000"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var ruler = Ruler(production, scale, width);
        var stack = Ui.V(4, ruler.Also(r => r.HorizontalAlignment = HorizontalAlignment.Center), paper).Margin(24, 12, 24, 24);
        var adjusting = m.CropMode ? m.Selected.FirstOrDefault() : null;
        var hintKey = adjusting switch
        {
            MapElement => "MapAdjustHint",
            MediaElement me when me.Media is { } mid && m.Workspace!.Document.Library.FirstOrDefault(x => x.Id == mid)?.Projection.Value == Projection.Equirectangular => "ViewAdjustHint",
            MediaElement => "CropModeHint",
            _ => "EditorKeys",
        };
        var hint = Ui.Text(s[hintKey], "caption").Margin(24, 8, 24, 0);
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
            else if (element is MediaElement or MapElement) { m.SelectElement(element.Id.Value); m.CropMode = true; m.Refresh(); }
        };
        // In adjust mode the wheel zooms the picture, the map or the 360° view.
        frame.PointerWheelChanged += (_, e) =>
        {
            if (!m.CropMode || !selected) return;
            var up = e.Delta.Y > 0;
            _ = element switch
            {
                MapElement => m.AdjustMap(0, 0, up ? 1.25 : 0.8),
                MediaElement when Is360(m, element) => m.TurnView(0, 0, up ? -5 : 5),
                MediaElement => m.Crop(0, 0, up ? 1.1 : 1 / 1.1),
                _ => false,
            };
            e.Handled = true;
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
            if (m.CropMode && selected) return;
            if (resizing)
            {
                frame.Width = Math.Max(6, (origin.Width + dx) * scale);
                frame.Height = Math.Max(6, (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? (origin.Width + dx) * origin.Height / origin.Width : origin.Height + dy) * scale);
            }
            else
            {
                var (x, y, lines) = Snap(m, production, element, origin.X + dx, origin.Y + dy);
                Avalonia.Controls.Canvas.SetLeft(frame, x * scale);
                Avalonia.Controls.Canvas.SetTop(frame, y * scale);
                DrawGuides(frame.Parent as Canvas, lines, production, scale);
            }
        });
        frame.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (from is not { } start) return;
            from = null;
            e.Pointer.Capture(null);
            DrawGuides(frame.Parent as Canvas, null, production, scale);
            if (m.CropMode && selected)
            {
                // Dragging in adjust mode moves what is shown inside the frame, not the frame.
                var end = e.GetPosition(frame.Parent as Visual);
                var (fx, fy) = ((end.X - start.X) / frame.Width, (end.Y - start.Y) / frame.Height);
                if (Math.Abs(fx) + Math.Abs(fy) < 0.002) return;
                _ = element switch
                {
                    MapElement => m.AdjustMap(-fx, -fy),
                    MediaElement when Is360(m, element) => m.TurnView(-fx * 75, fy * 50),
                    MediaElement me => m.Crop(-fx * me.Crop.Width, -fy * me.Crop.Height),
                    _ => false,
                };
                return;
            }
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
        if (!(m.CropMode && element is MediaElement or MapElement)) box.Child = handles;
        else box.Child = new Panel { Children = { handles, Ui.Pill(s["CropMode"], "crop", "Accent", "Text.OnAccent").Also(p => { p.HorizontalAlignment = HorizontalAlignment.Left; p.VerticalAlignment = VerticalAlignment.Top; p.Margin = new Thickness(6); }) } };
        return frame;
    }

    /// <summary>Guides shown while dragging: lines where an edge or centre lines up, and equal gaps.</summary>
    private sealed record Guides(List<double> Xs, List<double> Ys, List<(double X1, double Y1, double X2, double Y2)> Gaps);

    /// <summary>
    /// Snaps a moved frame (within 2 units) to the page's edges, centre and safe area and to other elements' edges and
    /// centres, and to the same gap as between its neighbours; else to whole units. Returns what lined up.
    /// </summary>
    private static (double X, double Y, Guides Lines) Snap(ShellModel m, Production production, Element element, double x, double y)
    {
        var page = m.OpenPage!;
        var safe = SafeMargin(m, production);
        var (pw, ph) = (production.PageSize.Width, production.PageSize.Height);
        var (w, h) = (element.Frame.Width, element.Frame.Height);
        var moving = m.SelectedElements.ToHashSet();
        var others = page.Elements.Where(e => !moving.Contains(e.Id.Value) && e.Id != element.Id).ToList();
        var xs = new List<double> { 0, pw, pw / 2, safe, pw - safe };
        var ys = new List<double> { 0, ph, ph / 2, safe, ph - safe };
        foreach (var o in others)
        {
            xs.AddRange([o.Frame.X, o.Frame.X + o.Frame.Width, o.Frame.X + o.Frame.Width / 2]);
            ys.AddRange([o.Frame.Y, o.Frame.Y + o.Frame.Height, o.Frame.Y + o.Frame.Height / 2]);
        }
        var guides = new Guides([], [], []);
        (double Value, double? Line) One(double value, double size, List<double> lines)
        {
            foreach (var line in lines.OrderBy(l => Math.Min(Math.Min(Math.Abs(value - l), Math.Abs(value + size - l)), Math.Abs(value + size / 2 - l))))
            {
                if (Math.Abs(value - line) < 2) return (line, line);
                if (Math.Abs(value + size - line) < 2) return (line - size, line);
                if (Math.Abs(value + size / 2 - line) < 2) return (line - size / 2, line);
                break;
            }
            return (Math.Round(value), null);
        }
        var (sx, gx) = One(x, w, xs);
        var (sy, gy) = One(y, h, ys);
        if (gx is { } lx) guides.Xs.Add(lx);
        if (gy is { } ly) guides.Ys.Add(ly);

        // The same gap as between the two neighbours before it, in its row or column.
        var row = others.Where(o => o.Frame.Y < sy + h && o.Frame.Y + o.Frame.Height > sy).OrderBy(o => o.Frame.X).ToList();
        var left = row.Where(o => o.Frame.X + o.Frame.Width <= sx + 2).ToList();
        if (gx is null && left.Count >= 2)
        {
            var (a, b) = (left[^2], left[^1]);
            var gap = b.Frame.X - (a.Frame.X + a.Frame.Width);
            var want = b.Frame.X + b.Frame.Width + gap;
            if (gap > 0 && Math.Abs(sx - want) < 2)
            {
                sx = want;
                var mid = sy + h / 2;
                guides.Gaps.Add((a.Frame.X + a.Frame.Width, mid, b.Frame.X, mid));
                guides.Gaps.Add((b.Frame.X + b.Frame.Width, mid, sx, mid));
            }
        }
        var column = others.Where(o => o.Frame.X < sx + w && o.Frame.X + o.Frame.Width > sx).OrderBy(o => o.Frame.Y).ToList();
        var above = column.Where(o => o.Frame.Y + o.Frame.Height <= sy + 2).ToList();
        if (gy is null && above.Count >= 2)
        {
            var (a, b) = (above[^2], above[^1]);
            var gap = b.Frame.Y - (a.Frame.Y + a.Frame.Height);
            var want = b.Frame.Y + b.Frame.Height + gap;
            if (gap > 0 && Math.Abs(sy - want) < 2)
            {
                sy = want;
                var mid = sx + w / 2;
                guides.Gaps.Add((mid, a.Frame.Y + a.Frame.Height, mid, b.Frame.Y));
                guides.Gaps.Add((mid, b.Frame.Y + b.Frame.Height, mid, sy));
            }
        }
        return (sx, sy, guides);
    }

    /// <summary>Shows the guides of the current drag on the overlay, or clears them with null.</summary>
    private static void DrawGuides(Canvas? overlay, Guides? lines, Production production, double scale)
    {
        if (overlay?.Children.OfType<Canvas>().FirstOrDefault(c => c.Name == "guides") is not { } layer) return;
        layer.Children.Clear();
        if (lines is null) return;
        Line Make(double x1, double y1, double x2, double y2, bool gap)
        {
            var l = new Line { StartPoint = new Point(x1 * scale, y1 * scale), EndPoint = new Point(x2 * scale, y2 * scale), StrokeThickness = gap ? 2 : 1, StrokeDashArray = gap ? null : [4, 3] };
            l.Res(Shape.StrokeProperty, "Guide");
            return l;
        }
        foreach (var x in lines.Xs) layer.Children.Add(Make(x, 0, x, production.PageSize.Height, false));
        foreach (var y in lines.Ys) layer.Children.Add(Make(0, y, production.PageSize.Width, y, false));
        foreach (var (x1, y1, x2, y2) in lines.Gaps) layer.Children.Add(Make(x1, y1, x2, y2, true));
    }

    private static bool Is360(ShellModel m, Element element) =>
        element is MediaElement { Media: { } id } && m.Workspace?.Document.Library.FirstOrDefault(x => x.Id == id)?.Projection.Value == Projection.Equirectangular;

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
        if (e.Key == Key.G && fine)
        {
            done = shift ? m.UngroupSelection() : m.GroupSelection();
        }
        else if (m.CropMode && element is MapElement)
        {
            var pan = shift ? 0.2 : 0.05;
            done = e.Key switch
            {
                Key.Left or Key.Right or Key.Up or Key.Down => m.AdjustMap(dx * pan, dy * pan),
                Key.OemPlus or Key.Add => m.AdjustMap(0, 0, 1.25),
                Key.OemMinus or Key.Subtract => m.AdjustMap(0, 0, 0.8),
                Key.D0 or Key.NumPad0 => m.FitMap(),
                Key.Enter or Key.Escape => Leave(m),
                _ => null,
            };
        }
        else if (m.CropMode && Is360(m, element))
        {
            var turn = shift ? 10 : 1;
            done = e.Key switch
            {
                Key.Left or Key.Right or Key.Up or Key.Down => m.TurnView(dx * turn, -dy * turn),
                Key.OemPlus or Key.Add => m.TurnView(0, 0, -5),
                Key.OemMinus or Key.Subtract => m.TurnView(0, 0, 5),
                Key.Enter or Key.Escape => Leave(m),
                _ => null,
            };
        }
        else if (m.CropMode && element is MediaElement)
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
                Key.Enter when element is MediaElement or MapElement => Enter(m),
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
            // Dragging a page in the filmstrip puts it before the page it is dropped on, or last.
            PointerPressedEventArgs? pressed = null;
            Point start = default;
            b.AddHandler(InputElement.PointerPressedEvent, (_, e) => { pressed = e; start = e.GetPosition(b); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            b.AddHandler(InputElement.PointerReleasedEvent, (_, _) => pressed = null, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            b.AddHandler(InputElement.PointerMovedEvent, async (_, e) =>
            {
                if (pressed is not { } down || !e.GetCurrentPoint(b).Properties.IsLeftButtonPressed || m.Workspace is not { ReadOnly: false }) return;
                var at = e.GetPosition(b);
                if (Math.Abs(at.X - start.X) + Math.Abs(at.Y - start.Y) < 6) return;
                pressed = null;
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(PageDrag, page.Id.Value.ToString()));
                await DragDrop.DoDragDropAsync(down, data, DragDropEffects.Move);
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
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
        DragDrop.SetAllowDrop(row, true);
        row.Background = Brushes.Transparent;
        row.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.TryGetValue(PageDrag) is not null ? DragDropEffects.Move : DragDropEffects.None);
        row.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(PageDrag) is not { } text || !Guid.TryParse(text, out var moved)) return;
            Guid? target = (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { Tag: Guid id } ? id : null;
            if (target is { } t)
            {
                // Dropped on the right half of a page: after it.
                var button = row.Children.OfType<Button>().First(x => x.Tag is Guid g && g == t);
                if (e.GetPosition(button).X > button.Bounds.Width / 2)
                {
                    var index = production.Pages.ToList().FindIndex(x => x.Id.Value == t);
                    target = index + 1 < production.Pages.Count ? production.Pages[index + 1].Id.Value : null;
                }
            }
            m.MovePageBefore(moved, target);
            e.Handled = true;
        });
        var grid = Ui.Columns("*,Auto", scroll, new WrapPanel { Orientation = Orientation.Vertical, MaxHeight = 120, Children = { tools } }.Margin(10, 0, 0, 0));
        return new Border { Child = grid, Padding = new Thickness(20, 10), BorderThickness = new Thickness(0, 1, 0, 0) }.Res(Border.BorderBrushProperty, "Line").Res(Border.BackgroundProperty, "Bg.Subtle");
    }
}
