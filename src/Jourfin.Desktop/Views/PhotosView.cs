using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Core.Model;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>
/// The Photos page (JOURFIN_UX.md, mockup Main): the library as a grid of thumbnails or a list, sorted by time or
/// name, with "Not used yet"; arrow keys move, Space selects, Enter opens the details. Rows are virtualised, so
/// thousands of photos scroll smoothly.
/// </summary>
public static class PhotosView
{
    private const double Tile = 162;
    private const double Gap = 8;

    /// <summary>Grid, List or Map, chosen in the page's toolbar.</summary>
    public static string Mode { get; set; } = "Grid";

    /// <summary>The toolbar's actions: sorting and "Not used yet".</summary>
    public static Control Actions(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var unused = new Avalonia.Controls.Primitives.ToggleButton { Content = s["NotUsedYet"], IsChecked = m.OnlyUnused }.Classed("ghost");
        unused.IsCheckedChanged += (_, _) => { m.OnlyUnused = unused.IsChecked == true; m.Refresh(); };
        // Adding photos and folders is in the header's "Add" menu and on the empty page.
        var browse = Ui.IconButton("search", s["BrowseSources"]);
        ToolTip.SetTip(browse, s["BrowseSources"]);
        browse.Click += async (_, _) => await m.BrowseSourcesAsync();
        browse.IsEnabled = m.Workspace is { ReadOnly: false };
        return Ui.H(8,
            browse,
            ShellViews.Segmented([("time", s["SortByTime"], "clock"), ("name", s["SortByName"], "type")], m.PhotoSort, v => { m.PhotoSort = v; m.Refresh(); }),
            unused);
    }

    /// <summary>Builds the page; the caller only calls it when the library has items.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var items = m.VisibleMedia();
        return Mode switch
        {
            "List" => List(w, items),
            "Map" => Ui.EmptyState("map", s["PhotosMapLater"], s["PhotosMapLaterBody"]),
            _ => Grid(w, items),
        };
    }

    private static Control Grid(MainWindow w, IReadOnlyList<MediaItem> items)
    {
        var m = w.Model;
        var host = new ListBox { Classes = { "plain" }, Background = Brushes.Transparent, Padding = new Thickness(20, 0, 20, 20) };
        ScrollViewer.SetHorizontalScrollBarVisibility(host, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(host, m.Strings["Photos"]);
        var columns = 1;
        void Fill(double width)
        {
            var c = Math.Max(1, (int)((width - 40 + Gap) / (Tile + Gap)));
            if (c == columns && host.ItemsSource is not null) return;
            columns = c;
            host.ItemsSource = items.Chunk(columns).ToList();
        }
        host.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<MediaItem[]>((row, _) =>
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = Gap, Margin = new Thickness(0, 0, 0, Gap), Children = { } }.Also(p =>
            {
                if (row is null) return;
                foreach (var item in row) p.Children.Add(TileFor(w, item));
            }), supportsRecycling: false);
        host.SizeChanged += (_, e) => Fill(e.NewSize.Width);
        Fill(1000);
        host.AddHandler(InputElement.KeyDownEvent, (_, e) => Navigate(w, items, columns, e), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return host;
    }

    private static Control TileFor(MainWindow w, MediaItem item)
    {
        var m = w.Model;
        var s = m.Strings;
        var selected = m.SelectedMedia.Contains(item.Id.Value);
        var image = new Image { Source = m.Thumbnail(item), Stretch = Stretch.UniformToFill, Width = Tile, Height = Tile };
        var face = new Panel { Width = Tile, Height = Tile, Children = { new Border().Res(Border.BackgroundProperty, "Bg.Subtle"), image } };
        if (item.Kind == MediaKind.Video) face.Children.Add(Badge(item.Duration is { } d ? d.ToString(d.TotalHours >= 1 ? "h:mm:ss" : "m:ss", null) : s["Video"], "video"));
        if (item.Projection.Value == Projection.Equirectangular) face.Children.Add(Badge("360°", "globe", left: true));
        if (item.Motion is not null) face.Children.Add(Badge(s["MotionBadge"], "circle-dot"));
        var tile = new Button
        {
            Padding = new Thickness(0),
            Content = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = face, BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent }.Also(b => { if (selected) b.Res(Border.BorderBrushProperty, "Accent"); }),
            Tag = item.Id.Value,
        }.Classed("tile").Named(Describe(m, item));
        if (selected) tile.Classes.Add("selected");
        tile.Click += (_, e) => m.SelectMedia(item.Id.Value, false);
        tile.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(Shortcuts.Command)) { m.SelectMedia(item.Id.Value, true); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        ToolTip.SetTip(tile, Describe(m, item));
        return tile;
    }

    private static Control Badge(string text, string icon, bool left = false) =>
        new Border
        {
            Child = Ui.H(4, Ui.Icon(icon, 12, "Text.OnAccent"), Ui.Text(text, "caption").Res(TextBlock.ForegroundProperty, "Text.OnAccent")),
            Padding = new Thickness(6, 2),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x0F, 0x2A, 0x3D)),
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(6),
        };

    /// <summary>What a screen reader says for an item: name, time and place state.</summary>
    public static string Describe(ShellModel m, MediaItem item)
    {
        var s = m.Strings;
        var when = item.Taken?.Wall is { } wall ? wall.ToString("d MMM yyyy, HH:mm", s.Culture) : s["NoTime"];
        return string.Join(", ", item.Name, when, item.Position is null ? s["NoPlace"] : s["HasPlace"]);
    }

    private static void Navigate(MainWindow w, IReadOnlyList<MediaItem> items, int columns, KeyEventArgs e)
    {
        var m = w.Model;
        if (items.Count == 0) return;
        var current = w.FocusManager?.GetFocusedElement() is Button { Tag: Guid id } ? items.ToList().FindIndex(i => i.Id.Value == id) : -1;
        var next = e.Key switch
        {
            Key.Right => current + 1,
            Key.Left => current - 1,
            Key.Down => current + columns,
            Key.Up => current - columns,
            Key.Home => 0,
            Key.End => items.Count - 1,
            _ => int.MinValue,
        };
        if (e.Key == Key.Space && current >= 0)
        {
            m.SelectMedia(items[current].Id.Value, true);
            e.Handled = true;
            return;
        }
        if (next == int.MinValue) return;
        next = Math.Clamp(next < 0 && current < 0 ? 0 : next, 0, items.Count - 1);
        e.Handled = true;
        var target = items[next].Id.Value;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var button = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Button>().FirstOrDefault(b => b.Tag is Guid g && g == target);
            button?.BringIntoView();
            button?.Focus(NavigationMethod.Directional);
        });
    }

    private static Control List(MainWindow w, IReadOnlyList<MediaItem> items)
    {
        var m = w.Model;
        var s = m.Strings;
        var list = new ListBox
        {
            ItemsSource = items,
            Margin = new Thickness(20, 0, 20, 20),
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<MediaItem>((item, _) => item is null ? new Panel() : Ui.Columns("Auto,*,Auto,Auto",
                new Image { Source = m.Thumbnail(item), Width = 40, Height = 40, Stretch = Stretch.UniformToFill },
                Ui.V(0, Ui.Line(item.Name, "strong"), Ui.Text(item.Camera ?? s["UnknownCamera"], "caption")).Margin(12, 0),
                Ui.Text(item.Taken?.Wall is { } wall ? wall.ToString("d MMM yyyy, HH:mm", s.Culture) : s["NoTime"], "muted").Margin(12, 0),
                Ui.Text(item.Position is null ? s["NoPlace"] : s["HasPlace"], "caption")).Also(c => AutomationProperties.SetName(c, Describe(m, item))), supportsRecycling: true),
        };
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is MediaItem item) m.SelectMedia(item.Id.Value, false); };
        AutomationProperties.SetName(list, s["Photos"]);
        return list;
    }
}
