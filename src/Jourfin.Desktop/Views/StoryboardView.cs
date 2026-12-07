using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Jourfin.Application.Story;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>
/// The Storyboard (JOURFIN_UX §4, T05): a column per chapter with its title, days and photos, suggested ones marked
/// until confirmed, the reasons on hover, and the day's other photos to add; "Not sorted yet" at the end. Photos move
/// by dragging or by keyboard (Alt and the arrows), chapters merge, split, move and are renamed from their menu.
/// </summary>
public static class StoryboardView
{
    private const double Thumb = 104;
    private const string Format = "jourfin/storyboard-photo";

    /// <summary>The toolbar's actions: rebuild with its options, a new chapter, and the first draft.</summary>
    public static Control Actions(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var rebuild = Ui.Button(s["RebuildSuggestions"], "refresh-cw");
        rebuild.Click += (_, _) => { m.RebuildSuggestions(); m.Refresh(); };
        var options = Ui.IconButton("sliders-horizontal", s["SuggestionOptions"]);
        options.Flyout = new Flyout { Content = OptionsPanel(m), Placement = PlacementMode.BottomEdgeAlignedRight };
        var chapter = Ui.Button(s["NewChapter"], "plus");
        chapter.Click += async (_, _) => await m.NewChapterAsync();
        var draft = Ui.Button(s["BuildDraft"], "book-open", "primary");
        draft.Click += async (_, _) => await m.BuildDraftAsync();
        ToolTip.SetTip(draft, s["BuildDraftHint"]);
        return Ui.H(8, rebuild, options, chapter, draft);
    }

    private static Control OptionsPanel(ShellModel m)
    {
        var s = m.Strings;
        var o = m.SuggestOptions;
        var per = new NumericUpDown { Value = o.PerChapter, Minimum = 1, Maximum = 12, Increment = 1, FormatString = "0", Width = 120 };
        AutomationProperties.SetName(per, s["PhotosPerChapter"]);
        per.ValueChanged += (_, _) => m.SuggestOptions = m.SuggestOptions with { PerChapter = (int)(per.Value ?? 5) };
        var variety = new ComboBox { ItemsSource = new[] { s["PreferVariety"], s["PreferChronology"] }, SelectedIndex = o.Variety ? 0 : 1, MinWidth = 180 };
        AutomationProperties.SetName(variety, s["SuggestionStyle"]);
        variety.SelectionChanged += (_, _) => m.SuggestOptions = m.SuggestOptions with { Variety = variety.SelectedIndex == 0 };
        var rated = new ToggleSwitch { IsChecked = o.PreferRated, OnContent = null, OffContent = null };
        AutomationProperties.SetName(rated, s["PreferRated"]);
        rated.IsCheckedChanged += (_, _) => m.SuggestOptions = m.SuggestOptions with { PreferRated = rated.IsChecked == true };
        return Ui.V(10,
            Ui.Field(s["PhotosPerChapter"], per),
            Ui.Field(s["SuggestionStyle"], variety),
            Ui.Columns("*,Auto", Ui.Text(s["PreferRated"]), rated),
            Ui.Text(s["RebuildKeeps"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 260; })).Margin(4);
    }

    /// <summary>Builds the page.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var columns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(20, 4, 20, 20) };
        var free = d.Storyboard.Chapters.All(c => c.Span.Value.Days.Count == 0);
        foreach (var chapter in d.Storyboard.Chapters) columns.Children.Add(Column(w, chapter));
        columns.Children.Add(Unsorted(w, ChapterPhotos.Unsorted(d)));
        var intro = Ui.Text(free ? s["StoryboardIntro"] : s["StoryboardIntroTrip"], "muted").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 900; }).Margin(20, 0, 20, 10);
        var keys = Ui.Text(s["StoryboardKeys"], "caption").Margin(20, 0, 20, 8);
        var scroll = new ScrollViewer
        {
            Content = columns,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var dock = new DockPanel();
        var top = Ui.V(0, intro, keys);
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(scroll);
        return dock;
    }

    private static Border Card(Control content, string name, bool selected)
    {
        var card = new Border
        {
            Child = content,
            Width = 2 * (Thumb + 12) + 8 + 30,
            Padding = new Thickness(14),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
        }.Res(Border.BackgroundProperty, "Bg.Raised").Res(Border.BorderBrushProperty, selected ? "Accent" : "Border");
        AutomationProperties.SetName(card, name);
        DragDrop.SetAllowDrop(card, true);
        return card;
    }

    private static Control Column(MainWindow w, Chapter chapter)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var lib = d.Library.ToDictionary(x => x.Id);
        var scored = m.Scored(chapter).ToDictionary(x => x.Item.Id);
        var suggested = !chapter.Media.IsOverridden && chapter.Media.Suggestion is not null;
        var days = chapter.Span.Value.Days;
        var when = days.Count == 0 ? s["NoDays"] : days.Count == 1 ? days[0].ToString("ddd d MMM", s.Culture) : days.Min().ToString("d MMM", s.Culture) + " – " + days.Max().ToString("d MMM", s.Culture);

        var title = Ui.Line(chapter.Title.Value, "title");
        var marks = Ui.Flow(6);
        if (!chapter.Title.IsOverridden && chapter.Title.Suggestion is not null) marks.Children.Add(Pill(s["SuggestedTitle"]));
        if (suggested) marks.Children.Add(Pill(s["SuggestedPhotos"]));
        var menu = Ui.IconButton("ellipsis", s.Format("ChapterActions", chapter.Title.Value), "small");
        menu.Flyout = ChapterMenu(w, chapter);
        var head = Ui.V(4,
            Ui.Columns("*,Auto", title, menu),
            Ui.Text(when + " · " + (chapter.Media.Value.Count == 1 ? s["OnePhoto"] : s.Format("PhotosCount", chapter.Media.Value.Count)), "caption"),
            marks.Children.Count == 0 ? null : marks);

        var photos = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        var media = chapter.Media.Value.Where(lib.ContainsKey).Select(id => lib[id]).ToList();
        for (var i = 0; i < media.Count; i++)
        {
            var item = media[i];
            var reasons = scored.TryGetValue(item.Id, out var x) ? m.Reasons(x.Reasons) : null;
            photos.Children.Add(Photo(w, item, chapter, i, suggested ? reasons : null));
        }
        if (media.Count == 0) photos.Children.Add(Ui.Text(s["ChapterEmpty"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 2 * Thumb; }));

        // The day's other photos: one click adds them.
        var more = chapter.Candidates.Where(lib.ContainsKey).Select(id => lib[id]).Take(8).ToList();
        Control? extra = null;
        if (more.Count > 0)
        {
            var strip = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
            foreach (var item in more)
            {
                var add = new Button { Padding = new Thickness(0), Content = Image(m, item, 48), Tag = item.Id.Value }.Classed("tile");
                var reason = scored.TryGetValue(item.Id, out var y) ? m.Reasons(y.Reasons) : "";
                var name = s.Format("AddToChapter", item.Name, chapter.Title.Value);
                AutomationProperties.SetName(add, name);
                ToolTip.SetTip(add, name + (reason.Length > 0 ? "\n" + reason : ""));
                add.Click += (_, _) =>
                {
                    m.Run(new SetChapterMedia(chapter.Id, [.. chapter.Media.Value, item.Id]));
                    m.Refresh();
                };
                strip.Children.Add(add);
            }
            extra = Ui.V(6, Ui.Text(s["MoreFromChapter"], "label"), strip);
        }

        var card = Card(Ui.V(12, head, photos, extra), chapter.Title.Value + ", " + when, m.Selection?.Id == chapter.Id.Value);
        Droppable(w, card, chapter.Id.Value);
        card.PointerPressed += (_, e) => { if (e.Source == card) m.Select(new Selection("chapter", chapter.Id.Value)); };
        return card;
    }

    private static Control Unsorted(MainWindow w, IReadOnlyList<MediaItem> items)
    {
        var m = w.Model;
        var s = m.Strings;
        var photos = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        foreach (var item in items.Take(60)) photos.Children.Add(Photo(w, item, null, -1, null));
        var more = items.Count > 60 ? Ui.Text(s.Format("AndMorePhotos", items.Count - 60), "caption") : null;
        var head = Ui.V(4, Ui.Line(s["NotSortedYet"], "title"), Ui.Text(items.Count == 1 ? s["OnePhoto"] : s.Format("PhotosCount", items.Count), "caption"));
        var card = Card(Ui.V(12, head, items.Count == 0 ? Ui.Text(s["NothingUnsorted"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 2 * Thumb; }) : photos, more), s["NotSortedYet"], false);
        card.Res(Border.BackgroundProperty, "Bg.Subtle");
        Droppable(w, card, null);
        return card;
    }

    private static Image Image(ShellModel m, MediaItem item, double size) =>
        new() { Source = m.Thumbnail(item), Stretch = Stretch.UniformToFill, Width = size, Height = size };

    private static Control Photo(MainWindow w, MediaItem item, Chapter? chapter, int index, string? reasons)
    {
        var m = w.Model;
        var s = m.Strings;
        var face = new Panel { Width = Thumb, Height = Thumb, Children = { new Border().Res(Border.BackgroundProperty, "Bg.Subtle"), Image(m, item, Thumb) } };
        if (reasons is not null)
        {
            face.Children.Add(new Border
            {
                Child = Ui.Icon("sparkles", 11, "Text.OnAccent"),
                Padding = new Thickness(4),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x0F, 0x2A, 0x3D)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(5),
            });
        }
        var focused = m.StoryPhoto is { } f && f.Media == item.Id.Value && f.Chapter == chapter?.Id.Value;
        var tile = new Button
        {
            Padding = new Thickness(0),
            Content = new Border { CornerRadius = new CornerRadius(7), ClipToBounds = true, Child = face, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent }.Also(b => { if (focused) b.Res(Border.BorderBrushProperty, "Accent"); }),
            Tag = item.Id.Value,
            Name = "story-" + item.Id.Value.ToString("N"),
        }.Classed("tile");
        var name = PhotosView.Describe(m, item) + (reasons is null ? "" : ". " + s["Suggested"] + ". " + reasons);
        AutomationProperties.SetName(tile, name);
        ToolTip.SetTip(tile, item.Caption ?? item.Name + (reasons is null ? "" : "\n" + reasons));
        tile.GotFocus += (_, _) => m.StoryPhoto = (item.Id.Value, chapter?.Id.Value);
        tile.Click += (_, _) =>
        {
            m.StoryPhoto = (item.Id.Value, chapter?.Id.Value);
            m.SelectMedia(item.Id.Value, false);
        };
        tile.KeyDown += (_, e) =>
        {
            if (m.Workspace is not { ReadOnly: false }) return;
            m.StoryPhoto = (item.Id.Value, chapter?.Id.Value);
            var done = (e.Key, e.KeyModifiers) switch
            {
                (Key.Left, KeyModifiers.Alt) => m.NudgePhoto(-1, 0),
                (Key.Right, KeyModifiers.Alt) => m.NudgePhoto(1, 0),
                (Key.Up, KeyModifiers.Alt) => m.NudgePhoto(0, -1),
                (Key.Down, KeyModifiers.Alt) => m.NudgePhoto(0, 1),
                (Key.Delete or Key.Back, KeyModifiers.None) when chapter is not null => m.MovePhoto(item.Id.Value, chapter.Id.Value, null),
                _ => (bool?)null,
            };
            if (done is null) return;
            e.Handled = true;
            m.Refresh();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "story-" + item.Id.Value.ToString("N"))?.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
        };
        if (chapter is not null && index > 0)
        {
            var split = new MenuItem { Header = s["SplitChapterHere"], Icon = Ui.Icon("scissors", 15) };
            split.Click += async (_, _) => await m.SplitChapterAsync(chapter.Id.Value, index);
            var remove = new MenuItem { Header = s["RemoveFromChapter"], Icon = Ui.Icon("x", 15) };
            remove.Click += (_, _) => { m.MovePhoto(item.Id.Value, chapter.Id.Value, null); m.Refresh(); };
            tile.ContextMenu = new ContextMenu { Items = { split, remove } };
        }
        // Dragging: the photo and the chapter it leaves, once the pointer has moved a little with the button down.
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
            data.Add(DataTransferItem.Create(DataFormat.CreateStringApplicationFormat(Format), $"{item.Id.Value}|{chapter?.Id.Value}"));
            await DragDrop.DoDragDropAsync(down, data, DragDropEffects.Move);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return tile;
    }

    private static void Droppable(MainWindow w, Border card, Guid? chapter)
    {
        var m = w.Model;
        card.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.TryGetValue(DataFormat.CreateStringApplicationFormat(Format)) is not null ? DragDropEffects.Move : DragDropEffects.None);
        card.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(DataFormat.CreateStringApplicationFormat(Format)) is not { } text) return;
            var parts = text.Split('|');
            var media = Guid.Parse(parts[0]);
            Guid? from = parts[1].Length == 0 ? null : Guid.Parse(parts[1]);
            // Dropped on a photo: before it; elsewhere: at the end.
            Guid? before = (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { Tag: Guid target } && target != media && chapter is not null ? target : null;
            m.MovePhoto(media, from, chapter, before);
            m.Refresh();
            e.Handled = true;
        });
    }

    private static MenuFlyout ChapterMenu(MainWindow w, Chapter chapter)
    {
        var m = w.Model;
        var s = m.Strings;
        var menu = new MenuFlyout();
        MenuItem Item(string key, string icon, Action act)
        {
            var item = new MenuItem { Header = s[key], Icon = Ui.Icon(icon, 15) };
            item.Click += (_, _) => { act(); m.Refresh(); };
            return item;
        }
        var chapters = m.Workspace!.Document.Storyboard.Chapters;
        var index = chapters.ToList().FindIndex(c => c.Id == chapter.Id);
        var rename = new MenuItem { Header = s["Rename"], Icon = Ui.Icon("pencil", 15) };
        rename.Click += async (_, _) => await m.RenameChapterAsync(chapter.Id.Value);
        menu.Items.Add(rename);
        if (!chapter.Title.IsOverridden || !chapter.Media.IsOverridden) menu.Items.Add(Item("ConfirmChapter", "check", () => m.Run(new ConfirmChapter(chapter.Id))));
        if (index > 0) menu.Items.Add(Item("MoveChapterEarlier", "chevron-left", () => m.MoveChapterBy(chapter.Id.Value, -1)));
        if (index + 1 < chapters.Count)
        {
            menu.Items.Add(Item("MoveChapterLater", "chevron-right", () => m.MoveChapterBy(chapter.Id.Value, 1)));
            menu.Items.Add(Item("MergeWithNext", "layers", () => m.MergeWithNext(chapter.Id.Value)));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("RemoveChapter", "trash-2", () => m.Run(new RemoveChapter(chapter.Id))));
        return menu;
    }

    private static Border Pill(string text) => Ui.Pill(text, "sparkles", "Accent.Soft", "Accent");
}
