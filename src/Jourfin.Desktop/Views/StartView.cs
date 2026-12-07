using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Infrastructure;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>The start screen: the project library, as Jourfold's trip library (JOURFIN_UX.md §2.6).</summary>
public static class StartView
{
    /// <summary>Builds the start screen.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var logo = new Image { Source = ShellViews.Lockup(w), Height = 30, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(logo, "Jourfin");
        var searchBox = new TextBox { PlaceholderText = s["SearchProjects"], Width = 320, Text = m.StartQuery }.Classed("search").Named(s["SearchProjects"]);
        var search = new Panel { Children = { searchBox, Ui.Icon("search", 15, "Text.Subtle").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(11, 0, 0, 0); }) } };
        var settings = Ui.IconButton("settings", s["Settings"]);
        settings.Click += async (_, _) => await m.Interaction.SettingsAsync(m);
        var open = Ui.Button(s["Open"], "folder-open");
        open.Click += async (_, _) => await m.OpenAsync();
        var create = Ui.Button(s["NewProject"], "plus", "primary");
        create.Click += async (_, _) => await m.NewProjectAsync();
        var top = new Border
        {
            Padding = new Thickness(28, 16),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Ui.Columns("*,Auto,*", logo, search, Ui.H(8, settings, open, create).Also(h => h.HorizontalAlignment = HorizontalAlignment.Right)),
        }.Res(Border.BackgroundProperty, "Bg.Surface").Res(Border.BorderBrushProperty, "Line");

        var body = Ui.V(20);
        body.Margin = new Thickness(40, 32, 40, 40);
        body.MaxWidth = 1320;
        body.Children.Add(Ui.Columns("*,Auto",
            Ui.V(4, Ui.Text(s["YourProjects"], "h1"), Ui.Text(s["YourProjectsHint"], "muted")),
            ShellViews.Segmented([("All", s["AllProjects"], null), ("Recent", s["Recent"], "clock"), ("FromTrip", s["FromATrip"], "map-pin")], m.StartFilter, key => { m.StartFilter = key; m.Refresh(); })
                .Also(c => c.VerticalAlignment = VerticalAlignment.Bottom)));
        var grid = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 20, LineSpacing = 20 };
        void Fill()
        {
            grid.Children.Clear();
            var visible = m.VisibleRecent();
            foreach (var project in visible) grid.Children.Add(Card(w, project));
            if (m.StartQuery.Length == 0) grid.Children.Add(NewCard(w));
            if (visible.Count == 0 && m.StartQuery.Length > 0) grid.Children.Add(Ui.Text(s.Format("NoProjectsMatch", m.StartQuery), "muted"));
        }
        Fill();
        searchBox.TextChanged += (_, _) => { m.StartQuery = searchBox.Text ?? ""; Fill(); };
        body.Children.Add(grid);

        var dock = new DockPanel { Children = { top.Also(t => DockPanel.SetDock(t, Dock.Top)) } };
        if (m.UpdateOffer is { } release) dock.Children.Add(UpdateNotice(w, release).Also(n => DockPanel.SetDock(n, Dock.Top)));
        if (m.FromTrip is { } trip) dock.Children.Add(FromTripBar(w, trip).Also(b => DockPanel.SetDock(b, Dock.Top)));
        dock.Children.Add(new ScrollViewer { Content = new Border { Child = body, HorizontalAlignment = HorizontalAlignment.Center } });
        return dock;
    }

    /// <summary>A newer Jourfin on GitHub: view it, skip it, or stop looking (docs/RELEASES.md §7).</summary>
    public static Control UpdateNotice(MainWindow w, Jourfin.Application.AppRelease release)
    {
        var m = w.Model;
        var s = m.Strings;
        var view = Ui.Button(s["UpdateView"], "external-link", "compact");
        view.Click += (_, _) => m.Interaction.Open(release.Page.AbsoluteUri);
        ToolTip.SetTip(view, release.Page.AbsoluteUri);
        var skip = Ui.Button(s["UpdateSkip"], null, "ghost", "compact");
        skip.Click += (_, _) => m.SkipUpdate(release);
        var stop = Ui.Button(s["UpdateStop"], null, "ghost", "compact");
        stop.Click += (_, _) => { m.SetUpdateChecks(false); m.Interaction.Toast(s["UpdateStopped"]); };
        var text = Ui.V(2, Ui.Text(s.Format("UpdateAvailable", release.Title), "strong"), Ui.Text(s.Format("UpdateInstalled", m.Version), "caption"));
        var notice = new Border
        {
            Padding = new Thickness(28, 10),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Ui.Columns("Auto,*,Auto", Ui.Icon("sparkles", 18, "Info").Also(i => i.VerticalAlignment = VerticalAlignment.Center), text.Margin(12, 0),
                Ui.H(6, view, skip, stop).Also(h => h.VerticalAlignment = VerticalAlignment.Center)),
        }.Res(Border.BackgroundProperty, "Info.Soft").Res(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetName(notice, s.Format("UpdateAvailable", release.Title));
        return notice;
    }

    private static Control FromTripBar(MainWindow w, string trip)
    {
        var m = w.Model;
        var s = m.Strings;
        var name = m.FromTripTitle is { Length: > 0 } title ? title : Path.GetFileName(trip.TrimEnd('/', '\\'));
        // A project that already links this trip comes first; a new one is the second choice.
        var existing = m.ProjectForTrip(trip);
        var create = Ui.Button(s["CreateProjectForTrip"], "plus", existing is null ? "primary" : "ghost", "compact");
        create.Click += async (_, _) => await m.NewProjectAsync(trip, name);
        var open = existing is null ? null : Ui.Button(s.Format("OpenProjectForTrip", existing.Title), "folder-open", "primary", "compact");
        if (open is not null) open.Click += async (_, _) => { m.FromTrip = null; await m.OpenAsync(existing!.Path); };
        var later = Ui.Button(s["NotNow"], null, "ghost", "compact");
        later.Click += (_, _) => { m.FromTrip = null; m.Refresh(); };
        var bar = new Border
        {
            Padding = new Thickness(28, 10),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Ui.Columns("Auto,*,Auto", Ui.Icon("map-pin", 18, "Info"), Ui.Text(s.Format("StartedFromJourfold", name), "strong").Margin(12, 0), Ui.H(6, open, create, later)),
        }.Res(Border.BackgroundProperty, "Info.Soft").Res(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetName(bar, s.Format("StartedFromJourfold", name));
        return bar;
    }

    private static Control Card(MainWindow w, RecentProject recent)
    {
        var m = w.Model;
        var s = m.Strings;
        var exists = File.Exists(recent.Path);
        var cover = new Panel { Height = 120 };
        cover.Children.Add(new Border().Res(Border.BackgroundProperty, "Accent.Soft"));
        cover.Children.Add(Ui.ProjectAvatar(recent.Title, recent.Id, 56).Also(a => { a.HorizontalAlignment = HorizontalAlignment.Center; a.VerticalAlignment = VerticalAlignment.Center; }));
        var kinds = Ui.Flow(4, [.. recent.Kinds.Select(k => (Control)Ui.Pill(s["Kind." + k], null, "Bg.Subtle", "Text.Muted"))]);
        var size = exists ? m.Size(new FileInfo(recent.Path).Length) : "";
        var summary = string.Join(" · ", new[]
        {
            recent.Trips == 0 ? s["NoTrip"] : s.Format("TripsCount", recent.Trips),
            s.Format("PhotosCount", recent.Photos),
            recent.Mode == "portable" ? s.Format("PortableWithSize", size) : s["LinkedShort"],
        });
        var info = Ui.Text(exists ? summary : s["FileMissing"], "caption");
        if (!exists) info.Res(TextBlock.ForegroundProperty, "Warning");
        var footer = Ui.Columns("*,Auto", Ui.Line(s.Format("OpenedAgo", m.Ago(recent.Opened)), "caption"), Ui.H(5, Ui.Icon("monitor", 13, "Text.Subtle"), Ui.Text(s["OnThisComputer"], "caption")));
        var text = Ui.V(5, Ui.Line(recent.Title, "h3"), kinds, info, footer.Margin(0, 6, 0, 0));
        text.Margin = new Thickness(16, 12, 16, 14);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(cover);
        layout.Children.Add(text.Row(1));
        var button = new Button { Width = 300, Height = 260, Content = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = layout } }.Classed("card").Named(recent.Title);
        if (!exists) cover.Opacity = 0.5;
        button.Click += async (_, _) =>
        {
            if (exists) await m.OpenAsync(recent.Path);
            else { m.Store.Forget(recent.Path); m.Interaction.Toast(s.Format("RemovedMissing", recent.Title)); m.Refresh(); }
        };
        var menu = new ContextMenu();
        MenuItem Item(string label, string icon, Action action)
        {
            var item = new MenuItem { Header = label, Icon = Ui.Icon(icon, 16) };
            item.Click += (_, _) => action();
            return item;
        }
        menu.Items.Add(Item(s["ShowInFolder"], "external-link", () => m.Interaction.Open(Path.GetDirectoryName(recent.Path)!)));
        menu.Items.Add(Item(s["RemoveFromList"], "x", () => { m.Store.Forget(recent.Path); m.Refresh(); }));
        button.ContextMenu = menu;
        return button;
    }

    private static Control NewCard(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var blank = Ui.Button(s["Blank"], "file-plus", "primary");
        blank.Click += async (_, _) => await m.NewProjectAsync();
        var fromTrip = Ui.Button(s["FromAJourfoldTrip"], "map-pin");
        var jourfold = m.Jourfold;
        if (jourfold.Trips.Count > 0)
        {
            var menu = new MenuFlyout();
            foreach (var trip in jourfold.Trips.Take(8))
            {
                var item = new MenuItem { Header = trip.Title, Icon = Ui.Icon("map-pin", 16) };
                item.Click += async (_, _) => await m.NewProjectAsync(trip.Path, trip.Title);
                menu.Items.Add(item);
            }
            fromTrip.Flyout = menu;
        }
        else
        {
            fromTrip.IsEnabled = false;
        }
        var found = jourfold.Found
            ? jourfold.Trips.Count > 0 ? s.Format("JourfoldTrips", string.Join(", ", jourfold.Trips.Take(3).Select(t => t.Title))) : s["JourfoldFoundNoTrips"]
            : s["JourfoldNotFoundHint"];
        var content = Ui.V(10,
            Ui.Text(s["NewProject"], "h3"),
            Ui.Text(s["NewProjectCardHint"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap),
            blank.Also(b => b.HorizontalAlignment = HorizontalAlignment.Stretch),
            Ui.Text(s["BlankHint"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap),
            fromTrip.Also(b => b.HorizontalAlignment = HorizontalAlignment.Stretch),
            Ui.Text(found, "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
        content.Margin = new Thickness(18);
        var card = new Border { Width = 300, MinHeight = 260, Child = content, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(12) }.Res(Border.BorderBrushProperty, "Line.Strong").Res(Border.BackgroundProperty, "Bg.Surface");
        AutomationProperties.SetName(card, s["NewProject"]);
        return card;
    }
}
