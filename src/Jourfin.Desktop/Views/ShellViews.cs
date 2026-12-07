using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Jourfin.Application;
using Jourfin.Core.Model;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>The shell around an open project: sidebar, header and toolbar, as Jourfold's (JOURFIN_UX.md §2).</summary>
public static class ShellViews
{
    /// <summary>The lockup for the current theme.</summary>
    public static IImage? Lockup(Control c) =>
        c.FindResource(c.ActualThemeVariant == ThemeVariant.Dark ? "Brand.Lockup.Dark" : "Brand.Lockup.Light") as IImage;

    /// <summary>A sidebar entry with an icon, a label and an optional count or word.</summary>
    public static Button NavButton(string label, string icon, bool selected, string? count = null, Control? lead = null)
    {
        var badge = count is null ? null : new Border { Child = Ui.Text(count), Classes = { "badge" } };
        if (badge is not null)
        {
            badge.Res(Border.BackgroundProperty, selected ? "Accent" : "Bg.Muted");
            ((TextBlock)badge.Child!).Res(TextBlock.ForegroundProperty, selected ? "Text.OnAccent" : "Text.Muted");
        }
        var content = Ui.Columns("Auto,*,Auto", lead ?? Ui.Icon(icon, 17), Ui.Line(label).Margin(10, 0, 6, 0), badge);
        var button = new ChoiceButton { Content = content, IsSelected = selected }.Classed("nav");
        AutomationProperties.SetName(button, count is null ? label : label + ", " + count);
        return button;
    }

    /// <summary>
    /// How the linked trips stand, in the header's second line (jourfold-integration.md §4a): up to date, changed with
    /// an Update when following is off, changes not in a version yet with Use them now, or the folder missing.
    /// </summary>
    private static Control TripState(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        if (d.Trips.Count == 0) return Ui.H(5, Ui.Icon("map-pin", 13, "Text.Subtle"), Ui.Text(s["NoTrip"], "caption"));
        var states = d.Trips.Select(t => (t.Id, State: m.TripState(t.Id))).ToList();
        var worst = states.OrderByDescending(x => x.State.Status switch
        {
            Jourfin.Application.Trips.TripStatus.Missing => 3,
            Jourfin.Application.Trips.TripStatus.Changed => 2,
            Jourfin.Application.Trips.TripStatus.Unsaved => 1,
            _ => 0,
        }).First();
        var (icon, text, action) = worst.State.Status switch
        {
            Jourfin.Application.Trips.TripStatus.Missing => ("triangle-alert", s["TripFolderMissingShort"], (string?)null),
            Jourfin.Application.Trips.TripStatus.Changed => ("refresh-cw", s["TripChanged"], s["Update"]),
            Jourfin.Application.Trips.TripStatus.Unsaved => ("pencil", s["TripUnsavedShort"], s["UseThemNow"]),
            _ => ("circle-check", s["TripUpToDate"], null),
        };
        var row = Ui.H(5, Ui.Icon(icon, 13, worst.State.Status == Jourfin.Application.Trips.TripStatus.Missing ? "Warning" : "Text.Subtle"), Ui.Text(text, "caption"));
        if (action is not null && !m.Workspace.ReadOnly)
        {
            var link = new Button { Content = Ui.Text(action, "caption", "link"), Padding = new Thickness(2, 0), MinHeight = 0 }.Classed("ghost").Named(action);
            var unsaved = worst.State.Status == Jourfin.Application.Trips.TripStatus.Unsaved;
            link.Click += async (_, _) => await m.UpdateTripAsync(worst.Id, unsaved);
            row.Children.Add(Ui.Text("·", "caption"));
            row.Children.Add(link);
        }
        return row;
    }

    /// <summary>A segmented control: one option selected, as Jourfold's view switches.</summary>
    public static Control Segmented(IEnumerable<(string Key, string Label, string? Icon)> options, string selected, Action<string> choose)
    {
        var row = Ui.H(2);
        foreach (var (key, label, icon) in options)
        {
            var b = Ui.Choice(label, icon, key == selected, "segment");
            b.Click += (_, _) => choose(key);
            row.Children.Add(b);
        }
        return new Border { Child = row, HorizontalAlignment = HorizontalAlignment.Left }.Classed("segments");
    }

    /// <summary>The navigation sidebar.</summary>
    public static Control Sidebar(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var root = new DockPanel { LastChildFill = true };
        if (w.CompactSidebar) return CompactSidebar(w);

        var logo = new Image { Source = Lockup(w), Height = 30, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(logo, "Jourfin");
        var version = Ui.Button("v" + AppInfo.Version, null, "link");
        version.FontSize = 11;
        version.Padding = new Thickness(4, 0);
        version.MinHeight = 0;
        version.VerticalAlignment = VerticalAlignment.Bottom;
        version.Margin = new Thickness(6, 0, 0, 3);
        version.Res(Button.ForegroundProperty, "Text.Subtle");
        version.Click += async (_, _) => await m.Interaction.AboutAsync(m);
        AutomationProperties.SetName(version, s.Format("AboutVersionShort", AppInfo.Version));
        ToolTip.SetTip(version, s["AboutJourfin"]);
        var brand = Ui.H(0, logo, version);
        brand.Margin = new Thickness(20, 20, 20, 14);
        DockPanel.SetDock(brand, Dock.Top);
        root.Children.Add(brand);

        var outputs = d.Productions.Count;
        var subline = s.Format("ProjectSubline", outputs, d.Library.Count);
        var switcher = new Button
        {
            Content = Ui.Columns("Auto,*,Auto", Ui.ProjectAvatar(d.Title, d.Id.Value, 36), Ui.V(1, Ui.Line(d.Title, "title"), Ui.Line(subline, "caption")).Margin(10, 0, 4, 0), Ui.Icon("chevron-down", 14, "Text.Subtle")),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(10, 0, 10, 10),
        }.Classed("row").Named(s["ProjectMenu"]);
        switcher.Flyout = ProjectMenu(w);
        DockPanel.SetDock(switcher, Dock.Top);
        root.Children.Add(switcher);

        var search = new Button
        {
            Margin = new Thickness(10, 0, 10, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            FontWeight = FontWeight.Normal,
            Content = Ui.Columns("Auto,*,Auto", Ui.Icon("search", 15, "Text.Subtle"), Ui.Line(s["SearchPlaceholder"], "subtle").Margin(8, 0),
                new Border { Child = Ui.Text(Shortcuts.Label("Ctrl+K").Replace("+", " ", StringComparison.Ordinal), "caption").Also(t => t.FontSize = 11), Padding = new Thickness(6, 1), CornerRadius = new CornerRadius(4) }.Res(Border.BackgroundProperty, "Bg.Subtle")),
        }.Named(s["Palette"]);
        search.Res(Button.BackgroundProperty, "Bg.Surface");
        search.Click += async (_, _) => await m.PaletteAsync();
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);

        var footer = Ui.V(2);
        footer.Margin = new Thickness(10, 6, 10, 12);
        DockPanel.SetDock(footer, Dock.Bottom);
        var checks = m.Checks().Count;
        var problems = NavButton(checks == 0 ? s["NothingToCheck"] : s.Format("ThingsToCheckCount", checks), checks == 0 ? "circle-check" : "triangle-alert", m.BellOpen && checks > 0);
        if (checks > 0) problems.Classes.Add("selected");
        problems.Click += (_, _) => { m.BellOpen = !m.BellOpen; m.Refresh(); };
        footer.Children.Add(problems);
        footer.Children.Add(SaveState(w, sidebar: true));
        var settings = NavButton(s["Settings"], "settings", false);
        settings.Click += async (_, _) => await m.Interaction.SettingsAsync(m);
        footer.Children.Add(settings);
        root.Children.Add(footer);

        var nav = Ui.V(2);
        nav.Margin = new Thickness(10, 4);
        foreach (var stage in Pages.Stages)
        {
            nav.Children.Add(Ui.Text(s[stage].ToUpper(s.Culture), "overline").Margin(10, nav.Children.Count == 0 ? 6 : 14, 0, 6));
            foreach (var page in Pages.All.Where(p => p.Stage == stage))
            {
                var count = page.Key switch
                {
                    "Trips" => d.Trips.Count,
                    "Photos" => d.Library.Count,
                    "Tracks" => d.Tracks.Count,
                    "Outputs" => d.Productions.Count,
                    _ => 0,
                };
                var label = page.Key == "Timeline" && d.Library.All(x => x.Taken?.Instant is null) && d.Tracks.Count == 0 && d.Trips.Count == 0 ? s["Empty"] : count > 0 ? count.ToString(s.Culture) : null;
                var button = NavButton(s[page.Key], page.Icon, (m.Page == page.Key || m.Page == "TrackEditor" && page.Key == "Tracks") && m.CurrentOutput is null, label);
                button.Click += (_, _) => m.Navigate(page.Key);
                nav.Children.Add(button);
            }
            if (stage == "Produce")
            {
                foreach (var output in d.Productions)
                {
                    var row = NavButton(output.Title, "", m.CurrentOutput == output.Id.Value, null, Ui.KindMark(w, output.Kind.Value, 20));
                    row.Margin = new Thickness(14, 0, 0, 0);
                    ((Grid)row.Content!).Children.OfType<TextBlock>().First().Text = output.Title;
                    AutomationProperties.SetName(row, output.Title + ", " + s["Kind." + output.Kind.Value]);
                    ToolTip.SetTip(row, s["Kind." + output.Kind.Value]);
                    row.Click += (_, _) => m.OpenOutput(output.Id.Value);
                    nav.Children.Add(row);
                }
            }
        }
        root.Children.Add(new ScrollViewer { Content = nav });
        return root;
    }

    /// <summary>
    /// The sidebar as icons only, for the track editor in a narrow window (T08): every page with its name for screen
    /// readers and as a tooltip, search and settings.
    /// </summary>
    private static Control CompactSidebar(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var nav = Ui.V(4);
        nav.Margin = new Thickness(8, 16, 8, 8);
        Button Icon(string label, string icon, bool selected, Action click)
        {
            var b = new ChoiceButton { Content = Ui.Icon(icon, 18), IsSelected = selected, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(10) }.Classed("nav");
            AutomationProperties.SetName(b, label);
            ToolTip.SetTip(b, label);
            b.Click += (_, _) => click();
            return b;
        }
        nav.Children.Add(Icon(s["Palette"], "search", false, () => _ = m.PaletteAsync()));
        foreach (var page in Pages.All)
        {
            nav.Children.Add(Icon(s[page.Key], page.Icon, m.Page == page.Key || m.Page == "TrackEditor" && page.Key == "Tracks", () => m.Navigate(page.Key)));
        }
        nav.Children.Add(Icon(s["Settings"], "settings", false, () => _ = m.Interaction.SettingsAsync(m)));
        return new ScrollViewer { Content = nav };
    }

    private static MenuFlyout ProjectMenu(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        MenuItem Item(string text, string icon, Func<Task> action)
        {
            var item = new MenuItem { Header = text, Icon = Ui.Icon(icon, 16) };
            item.Click += async (_, _) => await action();
            return item;
        }
        foreach (var recent in m.Store.Recent().Where(r => r.Path != m.Workspace?.Path).Take(5)) menu.Items.Add(Item(recent.Title, "file", () => m.OpenAsync(recent.Path)));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item(s["OpenProject"] + "…", "folder-open", m.OpenAsync));
        menu.Items.Add(Item(s["NewProject"] + "…", "file-plus", () => m.NewProjectAsync()));
        menu.Items.Add(Item(s["RenameProject"] + "…", "pencil", m.RenameProjectAsync));
        menu.Items.Add(Item(s["ShowInFolder"], "external-link", () => { m.Interaction.Open(Path.GetDirectoryName(m.Workspace!.Path)!); return Task.CompletedTask; }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(s["CloseProject"], "x", m.CloseAsync));
        return menu;
    }

    /// <summary>"Saved · portable file" with a second line, or the read-only or saving state.</summary>
    public static Control SaveState(MainWindow w, bool sidebar)
    {
        var m = w.Model;
        var s = m.Strings;
        var ws = m.Workspace!;
        var portable = ws.Document.Mode == StorageMode.Portable;
        var (icon, brush, line1) = ws.ReadOnly ? ("lock", "Warning", s["ReadOnly"])
            : ws.Saving || ws.Dirty ? ("refresh-cw", "Accent", s["Saving"])
            : ("circle-check", "Success", s[portable ? "SavedPortable" : "SavedLinked"]);
        if (!sidebar)
        {
            var state = Ui.H(5, Ui.Icon(icon, 13, brush), Ui.Text(line1, "caption"));
            AutomationProperties.SetName(state, line1);
            return state;
        }
        var line2 = ws.ReadOnly ? ws.HeldBy is { } owner ? s.Format("ReadOnlyLockedShort", owner.Host) : s["ReadOnlyNewerShort"]
            : portable ? s.Format("PortableSize", m.Size(ws.FileSize)) : s["LinkedHint"];
        var content = Ui.Columns("Auto,*", Ui.Icon(icon, 17, brush), Ui.V(0, Ui.Line(line1, "strong"), Ui.Line(line2, "caption")).Margin(10, 0, 0, 0));
        var row = new Border { Child = content, Padding = new Thickness(10, 7) };
        AutomationProperties.SetName(row, line1 + ". " + line2);
        return row;
    }

    /// <summary>The two-line header: title, trip chip and actions; then the metadata.</summary>
    public static Control Header(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var ws = m.Workspace!;
        var d = ws.Document;
        var title = new TextBlock { Text = d.Title, Classes = { "h2" }, FontSize = 20, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 };
        var titleButton = new Button { Content = title, Padding = new Thickness(4, 0), MinHeight = 0 }.Classed("ghost").Named(s["RenameProject"]);
        titleButton.Click += (_, _) => m.Select(new Selection("project", d.Id.Value));
        titleButton.DoubleTapped += async (_, _) => await m.RenameProjectAsync();

        Button trip;
        if (d.Trips.Count == 0)
        {
            trip = new Button { Content = Ui.H(6, Ui.Icon("map-pin", 14), Ui.Text(s["NoTripLinkOne"])) }.Classed("chip").Named(s["NoTripLinkOne"]);
            trip.BorderThickness = new Thickness(1);
            trip.Res(Button.BorderBrushProperty, "Line.Strong");
            trip.Click += (_, _) => m.Navigate("Trips");
        }
        else
        {
            var label = d.Trips.Count == 1 ? ShellModel.TripTitle(d, d.Trips[0].Id) : s.Format("TripsCount", d.Trips.Count);
            trip = new Button { Content = Ui.H(6, Ui.Icon("map-pin", 14), Ui.Text(label).Also(t => t.FontWeight = FontWeight.SemiBold)) }.Classed("chip", "soft").Named(label);
            trip.Click += (_, _) => m.Navigate("Trips");
        }

        var bell = BellButton(w);
        var openJourfold = Ui.Button(s["OpenInJourfold"], "external-link");
        openJourfold.IsVisible = m.Jourfold.Executable is not null && d.Trips.Count > 0;
        openJourfold.Click += (_, _) =>
        {
            if (m.Jourfold.Executable is { } exe) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { ArgumentList = { d.Trips[0].Path }, UseShellExecute = false });
        };
        var exportable = m.ExportableOutput;
        var export = Ui.IconButton("download", exportable is null ? s["ExportNothing"] : s.Format("ExportOutput", exportable.Title) + " (" + Shortcuts.Label("Ctrl+E") + ")");
        export.IsEnabled = exportable is not null;
        export.Click += async (_, _) => await m.ExportAsync();
        var add = Ui.Button(s["Add"], "plus", "primary");
        add.Flyout = AddMenu(w);
        ToolTip.SetTip(add, s["QuickAdd"] + " (" + Shortcuts.Label("Ctrl+N") + ")");
        var more = Ui.IconButton("ellipsis", s["More"]);
        more.Flyout = MoreMenu(w);
        var inspector = Ui.IconButton("panel-right", s["ToggleInspector"]);
        inspector.Click += (_, _) => m.Select(m.Selection is null ? new Selection("project", d.Id.Value) : null);

        var meta = Ui.H(12,
            Ui.H(5, Ui.Icon("images", 13, "Text.Subtle"), Ui.Text(d.Library.Count == 0 ? s["NoPhotosYet"] : s.Format("PhotosCount", d.Library.Count), "caption")),
            Ui.H(5, Ui.Icon("layers", 13, "Text.Subtle"), Ui.Text(s.Format("OutputsCount", d.Productions.Count), "caption")),
            SaveState(w, sidebar: false),
            TripState(w));
        var left = Ui.H(10, titleButton, trip);
        left.ClipToBounds = true;
        var right = Ui.H(8, bell, openJourfold, export, add, more, inspector);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        grid.Children.Add(left);
        grid.Children.Add(right.Margin(12, 0, 0, 0).Col(1));
        grid.Children.Add(meta.Margin(4, 4, 0, 0).Row(1).Col(0, 2));
        return new Border { Child = grid, Padding = new Thickness(20, 12, 16, 12) };
    }

    private static Control BellButton(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var count = m.Checks().Count;
        var icon = Ui.Icon("bell", 17);
        var panel = new Panel { Children = { icon } };
        if (count > 0)
        {
            panel.Children.Add(new Border
            {
                Child = Ui.Text(count.ToString(s.Culture)),
                Classes = { "badge" },
                MinWidth = 16,
                Height = 16,
                Padding = new Thickness(4, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -8, -10, 0),
            });
        }
        var bell = new Button { Content = panel }.Classed("icon").Named(count == 0 ? s["Bell"] : s.Format("BellWithChecks", count));
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = BellView.Build(w) };
        bell.Flyout = flyout;
        flyout.Closed += (_, _) => m.BellOpen = false;
        // The problems line in the sidebar opens the same flyout.
        if (m.BellOpen) bell.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (m.BellOpen) flyout.ShowAt(bell); });
        return bell;
    }

    private static MenuFlyout AddMenu(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var menu = new MenuFlyout();
        MenuItem Item(string text, string icon, string? hint, Func<Task>? action)
        {
            var item = new MenuItem { Header = Ui.V(0, Ui.Text(text).Also(t => t.FontWeight = FontWeight.Medium), hint is null ? null : Ui.Text(hint, "caption")), Icon = Ui.Icon(icon, 16), IsEnabled = action is not null };
            AutomationProperties.SetName(item, hint is null ? text : text + ". " + hint);
            if (action is not null) item.Click += async (_, _) => await action();
            return item;
        }
        menu.Items.Add(Item(s["AddPhotos"], "images", null, m.Workspace is { ReadOnly: false } ? m.AddPhotosAsync : null));
        menu.Items.Add(Item(s["AddSource"], "folder-open", null, m.Workspace is { ReadOnly: false } ? m.AddSourceAsync : null));
        menu.Items.Add(Item(s["BrowseSources"], "search", s["BrowseSourcesHint"], m.Workspace is { ReadOnly: false } ? () => m.BrowseSourcesAsync() : null));
        menu.Items.Add(Item(s["AddImmich"], "hard-drive", s["AddImmichHint"], m.Workspace is { ReadOnly: false } ? m.AddImmichAsync : null));
        menu.Items.Add(Item(s["AddRecordings"], "route", s["AddRecordingsHint"], m.Workspace is { ReadOnly: false } ? m.AddRecordingsAsync : null));
        menu.Items.Add(Item(s["AddPage"], "file", null, m.OpenProduction is not null && m.Workspace is { ReadOnly: false } ? () => { m.Navigate("Pages"); m.AddPage(m.PageTemplates().FirstOrDefault(t => t.Id == "jourfin.pages.photos")?.Id ?? "jourfin.pages.photos"); return Task.CompletedTask; } : null));
        menu.Items.Add(Item(s["NewChapter"], "layout-grid", null, m.NewChapterAsync));
        menu.Items.Add(Item(s["NewOutput"], "layers", null, m.NewOutputAsync));
        return menu;
    }

    private static MenuFlyout MoreMenu(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var menu = new MenuFlyout();
        var undo = new MenuItem { Header = m.UndoLabel ?? s["Undo"], Icon = Ui.Icon("undo-2", 16), IsEnabled = m.UndoLabel is not null, InputGesture = Shortcuts.Gesture("Ctrl+Z") };
        undo.Click += (_, _) => m.Undo();
        var redo = new MenuItem { Header = m.RedoLabel ?? s["Redo"], Icon = Ui.Icon("redo-2", 16), IsEnabled = m.RedoLabel is not null, InputGesture = Shortcuts.Gesture("Ctrl+Shift+Z") };
        redo.Click += (_, _) => m.Redo();
        var save = new MenuItem { Header = s["Save"], Icon = Ui.Icon("save", 16), InputGesture = Shortcuts.Gesture("Ctrl+S"), IsEnabled = m.Workspace is { ReadOnly: false } };
        save.Click += async (_, _) => await m.SaveAsync();
        var close = new MenuItem { Header = s["CloseProject"], Icon = Ui.Icon("x", 16) };
        close.Click += async (_, _) => await m.CloseAsync();
        var about = new MenuItem { Header = s["AboutJourfin"], Icon = Ui.Icon("info", 16) };
        about.Click += async (_, _) => await m.Interaction.AboutAsync(m);
        var whatsNew = new MenuItem { Header = s["WhatsNewInJourfin"], Icon = Ui.Icon("sparkles", 16) };
        whatsNew.Click += async (_, _) => await m.VersionHistoryAsync();
        menu.Items.Add(undo);
        menu.Items.Add(redo);
        menu.Items.Add(new Separator());
        var exportItem = new MenuItem { Header = s["ExportMenu"], Icon = Ui.Icon("download", 16), InputGesture = Shortcuts.Gesture("Ctrl+E"), IsEnabled = m.ExportableOutput is not null };
        exportItem.Click += async (_, _) => await m.ExportAsync();
        var assistant = new MenuItem { Header = s["ConnectAssistant"], Icon = Ui.Icon("bot", 16) };
        assistant.Click += async (_, _) => await m.ConnectAssistantAsync();
        var presets = new MenuItem { Header = s["PresetsMenu"], Icon = Ui.Icon("ruler", 16) };
        presets.Click += async (_, _) => await m.PresetsAsync();
        menu.Items.Add(save);
        menu.Items.Add(exportItem);
        menu.Items.Add(presets);
        menu.Items.Add(assistant);
        menu.Items.Add(close);
        menu.Items.Add(new Separator());
        menu.Items.Add(whatsNew);
        menu.Items.Add(about);
        return menu;
    }

    /// <summary>The toolbar row on the app background: the page, a short status and its actions.</summary>
    public static Control Toolbar(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        Control? left;
        string status;
        Control? actions = null;
        switch (m.Page)
        {
            case "Photos":
                left = Segmented([("Grid", s["ViewGrid"], "layout-grid"), ("List", s["ViewList"], "list"), ("Map", s["Map"], "map")], PhotosView.Mode, v => { PhotosView.Mode = v; m.Refresh(); });
                status = d.Library.Count == 0 ? s["PhotosStatusEmpty"] : s.Format("PhotosSummary", d.Library.Count, d.Library.Count(x => x.Position is not null));
                actions = d.Library.Count == 0 ? null : PhotosView.Actions(w);
                break;
            case "Timeline" when !m.HasTimes:
                left = null;
                status = s["TimelineStatusEmpty"];
                break;
            case "Timeline":
                {
                    left = Segmented([("Days", s["ViewDays"], null), ("Cameras", s["ViewCameras"], null), ("Whole", s["ViewWholeTrip"], null)], m.TimelineMode, v => { m.TimelineMode = v; m.Refresh(); });
                    var days = m.TimelineDays();
                    var cameras = Jourfin.Application.Timeline.Fusion.Cameras(d).Count;
                    var parts = new List<string>();
                    if (days.Count > 0) parts.Add(days[0].Date == days[^1].Date ? days[0].Date.ToString("d MMM yyyy", s.Culture) : days[0].Date.ToString("d MMM", s.Culture) + " – " + days[^1].Date.ToString("d MMM yyyy", s.Culture));
                    var timed = d.Library.Count(x => x.Taken?.Instant is not null);
                    parts.Add(cameras == 1 ? s["OneCamera"] : s.Format("CamerasCount", cameras));
                    parts.Add(d.Tracks.Count == 1 ? s["OneTrack"] : s.Format("TracksCount", d.Tracks.Count));
                    parts.Add(timed == 1 ? s["OnePhoto"] : s.Format("PhotosCount", timed));
                    status = string.Join(" · ", parts);
                }
                break;
            case "Map":
                {
                    left = null;
                    var placed = d.Library.Count(x => x.Position is not null);
                    status = s.Format("MapStatus", placed, d.Library.Count - placed, d.Tracks.Count == 1 ? s["OneTrack"] : s.Format("TracksCount", d.Tracks.Count));
                }
                break;
            case "Pages":
                left = d.Productions.Count == 0 ? null : Segmented(d.Productions.Select(p => (p.Id.Value.ToString(), p.Title, (string?)null)), m.CurrentOutput?.ToString() ?? "", key => m.OpenOutput(Guid.Parse(key)));
                status = m.OpenProduction is not { } open ? s["PagesStatusChoose"] : open.Pages.Count == 0 ? s["PagesStatusEmpty"] : s.Format("PageOf", open.Pages.ToList().FindIndex(x => x.Id == m.OpenPage!.Id) + 1, open.Pages.Count);
                if (m.OpenProduction is { Kind.Value: "photobook" } || m.OpenProduction is { Pages.Count: > 0 }) actions = PageEditorView.Actions(w);
                break;
            case "Storyboard":
                left = null;
                status = s.Format("ChaptersCount", d.Storyboard.Chapters.Count);
                actions = StoryboardView.Actions(w);
                break;
            case "TrackEditor":
                {
                    var back = Ui.Button(s["Tracks"], "arrow-left", "ghost", "compact");
                    back.Click += (_, _) => m.CloseTrackEditor();
                    AutomationProperties.SetName(back, s["BackToTracks"]);
                    var tools = Segmented(
                        [("Select", s["ToolSelect"], null), ("Draw", s["ToolDraw"], "pencil"), ("Leg", s["ToolLeg"], "plane"), ("Move", s["ToolMove"], "move"), ("Remove", s["ToolRemove"], "x")],
                        m.EditorTool.ToString(), v => m.SetTool(Enum.Parse<TrackTool>(v)));
                    left = Ui.H(12, back, tools);
                    var track = m.OpenTrack;
                    status = track is null ? "" : track.Name + " · " + s["TrackKind." + track.Kind];
                    actions = m.EditorTool == TrackTool.Draw ? Ui.Button(s["FinishDrawing"], "check", "primary", "compact").Also(b => { b.IsEnabled = m.DrawnPoints.Count >= 2; b.Click += (_, _) => m.FinishDrawing(); }) : null;
                }
                break;
            case "Outputs":
                left = null;
                status = s.Format("OutputsCount", d.Productions.Count);
                actions = Ui.Button(s["NewOutput"], "plus").Also(b => b.Click += async (_, _) => await m.NewOutputAsync());
                break;
            default:
                left = null;
                status = s[m.Page + "Status"];
                break;
        }
        var grid = Ui.Columns("Auto,*,Auto", left?.Margin(0, 0, 12, 0), Ui.Text(status, "caption").Also(t => t.VerticalAlignment = VerticalAlignment.Center), actions);
        return new Border { Child = grid, Padding = new Thickness(20, 10, 16, 10) };
    }
}
