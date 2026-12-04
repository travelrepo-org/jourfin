using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Core;
using Jourfin.Core.Model;
using TripStatusKind = Jourfin.Application.Trips.TripStatus;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>
/// The pages of the workspace. In 0.1 most are empty states that say what will appear and offer the one action that
/// exists; Outputs and Storyboard list what the project holds.
/// </summary>
public static class PageViews
{
    /// <summary>The content of the current page.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        Button Action(string key, string icon, Func<Task>? run, bool primary = true)
        {
            var b = Ui.Button(s[key], icon, primary ? "primary" : "");
            if (run is null)
            {
                b.IsEnabled = false;
                ToolTip.SetTip(b, s["ComesIn02"]);
            }
            else
            {
                b.Click += async (_, _) => await run();
            }
            return b;
        }
        switch (m.Page)
        {
            case "Outputs" when d.Productions.Count > 0:
                return Ui.Scroll(Outputs(w), 24);
            case "Storyboard" when d.Storyboard.Chapters.Count > 0:
                return Ui.Scroll(Chapters(w), 24);
            case "Trips" when d.Trips.Count > 0:
                return Ui.Scroll(Trips(w), 24);
            case "Photos" when d.Library.Count > 0:
                return PhotosView.Build(w);
            case "Sources" when d.Sources.Any(x => x.Kind != Jourfin.Core.Model.SourceKind.Added):
                return Ui.Scroll(Sources(w), 24);
            case "Pages" when m.CurrentOutput is { } id && d.Productions.FirstOrDefault(p => p.Id.Value == id) is { } output:
                return Ui.EmptyState("file", output.Title, s.Format("PagesEmptyFor", s["Kind." + output.Kind.Value]));
        }
        return m.Page switch
        {
            "Trips" => Ui.EmptyState("map-pin", s["TripsEmptyTitle"], s["TripsEmptyBody"], Action("LinkTrip", "plus", m.Workspace.ReadOnly ? null : () => m.LinkTripAsync())),
            "Photos" => Ui.EmptyState("images", s["PhotosEmptyTitle"], s["PhotosEmptyBody"], Action("AddPhotos", "plus", m.AddPhotosAsync), Action("AddSource", "folder-open", m.AddSourceAsync, false)),
            "Sources" => Ui.EmptyState("folder", s["SourcesEmptyTitle"], s["SourcesEmptyBody"], Action("AddSource", "plus", m.AddSourceAsync)),
            "Tracks" => Ui.EmptyState("route", s["TracksEmptyTitle"], s["TracksEmptyBody"], Action("AddTrack", "plus", null)),
            "Timeline" => Ui.EmptyState("chart-gantt", s["TimelineEmptyTitle"], s["TimelineEmptyBody"]),
            "Map" => MapPage(w),
            "Storyboard" => Ui.EmptyState("layout-grid", s["StoryboardEmptyTitle"], s["StoryboardEmptyBody"], Action("NewChapter", "plus", m.NewChapterAsync)),
            "Pages" => Ui.EmptyState("book-open", s["PagesEmptyTitle"], s["PagesEmptyBody"], Action("NewOutput", "plus", m.NewOutputAsync)),
            _ => Ui.EmptyState("layers", s["OutputsEmptyTitle"], s["OutputsEmptyBody"], Action("NewOutput", "plus", m.NewOutputAsync)),
        };
    }

    /// <summary>The sources with their folder, how many items come from each, and whether the folder is there.</summary>
    private static Control Sources(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var list = Ui.V(10);
        foreach (var source in d.Sources.Where(x => x.Kind != Jourfin.Core.Model.SourceKind.Added))
        {
            var count = d.Library.Count(x => x.Source == source.Id);
            var there = source.Root is { } root && Directory.Exists(root);
            var rescan = Ui.Button(s["Rescan"], "refresh-cw", "ghost", "compact");
            rescan.Click += async (_, _) => { if (source.Root is { } r) await m.ImportAsync([r], source.Id); };
            rescan.IsEnabled = there && !m.Workspace!.ReadOnly;
            var card = Ui.Card(Ui.Columns("Auto,*,Auto",
                Ui.Icon("folder", 22, "Accent").Margin(0, 0, 12, 0),
                Ui.V(2, Ui.Text(source.Name ?? source.Root ?? "", "strong"), Ui.Text(source.Root ?? "", "caption"),
                    Ui.Text(there ? s.Format("SourceItems", count) : s["SourceMissing"], there ? "muted" : "warning")),
                rescan), 14);
            AutomationProperties.SetName(card, (source.Name ?? "") + ", " + (there ? s.Format("SourceItems", count) : s["SourceMissing"]));
            list.Children.Add(card);
        }
        list.Children.Add(Ui.Button(s["AddSource"], "plus", "primary").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Click += async (_, _) => await m.AddSourceAsync(); }));
        return list;
    }

    /// <summary>The whole project on one map (T01: the map itself; photos, tracks and places arrive with T09).</summary>
    private static Control MapPage(MainWindow w)
    {
        var s = w.Model.Strings;
        // Photos that know their place, as markers; tracks and trip places follow with the timeline (T09).
        var placed = w.Model.Workspace!.Document.Library.Where(x => x.Position is not null).Select(x => new Jourfin.Geo.GeoPoint(x.Position!.Latitude, x.Position.Longitude)).ToList();
        var map = new MapView
        {
            Language = s.Language,
            Markers = [.. placed.Select(p => new Jourfin.Rendering.Maps.MapMarker(p))],
            Content = Jourfin.Geo.GeoBounds.Of(placed),
        };
        Avalonia.Automation.AutomationProperties.SetName(map, s["Map"]);
        Avalonia.Automation.AutomationProperties.SetHelpText(map, s["MapKeys"]);
        var note = new Border
        {
            Child = Ui.EmptyState("map", s["MapEmptyTitle"], s["MapEmptyBody"]).Also(e => e.Margin = new Thickness(24, 16)),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(24),
            MaxWidth = 520,
        }.Res(Border.BackgroundProperty, "Bg.Surface").Res(Border.BorderBrushProperty, "Line");
        return placed.Count > 0 ? map : new Grid { Children = { map, note } };
    }

    private static Control Outputs(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var grid = new WrapPanel { ItemSpacing = 16, LineSpacing = 16 };
        foreach (var p in m.Workspace!.Document.Productions)
        {
            var size = p.Unit == PageUnit.Millimetres ? $"{p.PageSize.Width:0} × {p.PageSize.Height:0} mm" : $"{p.PageSize.Width:0} × {p.PageSize.Height:0} px";
            var content = Ui.V(8, Ui.KindMark(w, p.Kind.Value, 48), Ui.Line(p.Title, "h3"), Ui.Text(s["Kind." + p.Kind.Value], "muted"),
                Ui.Text(s.Format("PagesAndSize", p.Pages.Count, size), "caption"));
            content.Margin = new Thickness(16);
            var card = new Button { Width = 240, Content = content, Tag = p.Id.Value }.Classed("card").Named(p.Title + ", " + s["Kind." + p.Kind.Value]);
            if (m.Selection?.Id == p.Id.Value) card.Classes.Add("selected");
            card.Click += (_, _) => m.Select(new Selection("output", p.Id.Value));
            card.DoubleTapped += (_, _) => m.OpenOutput(p.Id.Value);
            grid.Children.Add(card);
        }
        return grid;
    }

    private static Control Chapters(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var list = Ui.V(6);
        list.MaxWidth = 760;
        list.HorizontalAlignment = HorizontalAlignment.Left;
        var d = m.Workspace!.Document;
        list.Children.Add(Ui.Text(d.Trips.Count > 0 ? s["StoryboardIntroTrip"] : s["StoryboardIntro"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap).Margin(0, 0, 0, 8));
        foreach (var c in d.Storyboard.Chapters)
        {
            var origin = c.Title.IsOverridden || c.Title.Suggestion is null ? s["ByHand"] : s["Suggested"];
            var line = s.Format("ChapterLine", c.Media.Value.Count, origin);
            var days = c.Span.Value.Days;
            if (days.Count > 0)
            {
                var when = days.Count == 1 ? days[0].ToString("ddd d MMM", s.Culture) : days.Min().ToString("d MMM", s.Culture) + " – " + days.Max().ToString("d MMM", s.Culture);
                line = when + " · " + line;
            }
            var row = new Button
            {
                Content = Ui.Columns("Auto,*,Auto", Ui.Icon("layout-grid", 17, "Accent"), Ui.V(1, Ui.Line(c.Title.Value, "title"), Ui.Text(line, "caption")).Margin(12, 0), Ui.Icon("chevron-right", 14, "Text.Subtle")),
                Tag = c.Id.Value,
            }.Classed("row").Named(c.Title.Value);
            if (m.Selection?.Id == c.Id.Value) row.Classes.Add("selected");
            row.Click += (_, _) => m.Select(new Selection("chapter", c.Id.Value));
            list.Children.Add(row);
        }
        return list;
    }

    /// <summary>
    /// The linked trips (T04 §6): each with its dates, zone, what it holds and how it stands, with Update, Use them
    /// now, how to follow it, Open in Jourfold and Unlink.
    /// </summary>
    private static Control Trips(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var writable = !m.Workspace.ReadOnly;
        var list = Ui.V(10);
        list.MaxWidth = 820;
        list.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var t in d.Trips)
        {
            var snapshot = d.TripSnapshots.FirstOrDefault(x => x.Id == t.Id);
            var state = m.TripState(t.Id);
            var title = ShellModel.TripTitle(d, t.Id);

            var facts = new List<string>();
            if (snapshot?.Start is { } first && snapshot.End is { } last)
            {
                facts.Add(first == last ? first.ToString("D", s.Culture) : first.ToString("d MMM", s.Culture) + " – " + last.ToString("d MMM yyyy", s.Culture));
            }
            if (snapshot?.Zone is { } zone) facts.Add(zone);
            if (snapshot is not null)
            {
                facts.Add(s.Format("TripDays", snapshot.Days.Count));
                facts.Add(s.Format("TripPlaces", snapshot.Places.Count));
                if (snapshot.Legs.Count > 0) facts.Add(s.Format("TripJourneys", snapshot.Legs.Count));
                if (snapshot.People.Count > 0) facts.Add(string.Join(", ", snapshot.People.Select(p => p.Name)));
            }

            var (icon, tone, line) = state.Status switch
            {
                TripStatusKind.Missing => ("triangle-alert", "Warning", s["TripFolderMissingSnapshot"]),
                TripStatusKind.Changed => ("refresh-cw", "Info", s["TripChangedNotFollowing"]),
                TripStatusKind.Unsaved => ("pencil", "Info", s["TripUnsavedChanges"]),
                _ when t.Unsaved => ("pencil", "Text.Subtle", s["TripVersionPlusUnsaved"]),
                _ => ("circle-check", "Success", s["TripUpToDate"]),
            };
            var version = m.ShowIds && t.Commit is { Length: >= 7 } commit ? s.Format("TripVersionIs", commit[..7], t.Variant ?? "") : null;

            var actions = Ui.Flow(6);
            if (writable && state.Status != TripStatusKind.Missing)
            {
                var update = Ui.Button(state.Status == TripStatusKind.Unsaved ? s["UseThemNow"] : s["Command.UpdateFromTrip"], "refresh-cw", state.Status is TripStatusKind.Changed or TripStatusKind.Unsaved ? "primary" : "", "compact");
                update.Click += async (_, _) => await m.UpdateTripAsync(t.Id, unsaved: state.Status == TripStatusKind.Unsaved);
                actions.Children.Add(update);
            }
            if (m.Jourfold.Executable is not null && state.Status != TripStatusKind.Missing)
            {
                var open = Ui.Button(s["OpenInJourfold"], "external-link", "compact");
                open.Click += (_, _) => m.OpenTripInJourfold(t.Id);
                actions.Children.Add(open);
            }
            if (writable)
            {
                var choices = new[]
                {
                    new Choice(nameof(TripFollow.Versions), s["FollowVersions"]),
                    new Choice(nameof(TripFollow.Changes), s["FollowChanges"]),
                    new Choice(nameof(TripFollow.Off), s["FollowOff"]),
                };
                var follow = new ComboBox { ItemsSource = choices, SelectedItem = choices.First(c => c.Id == t.Follow.ToString()), MinWidth = 200, DisplayMemberBinding = new Avalonia.Data.Binding(nameof(Choice.Label)) };
                AutomationProperties.SetName(follow, s["FollowTrip"]);
                ToolTip.SetTip(follow, s["FollowTripHint"]);
                follow.SelectionChanged += async (_, _) =>
                {
                    if (follow.SelectedItem is Choice c && c.Id != t.Follow.ToString()) await m.SetTripFollowAsync(t.Id, Enum.Parse<TripFollow>(c.Id));
                };
                actions.Children.Add(follow);
                var unlink = Ui.Button(s["Unlink"], "unlink", "ghost", "compact");
                unlink.Click += async (_, _) => await m.UnlinkTripAsync(t.Id);
                actions.Children.Add(unlink);
            }

            // The folder is a detail: shown when it is missing, otherwise on hover.
            var heading = Ui.Text(title, "title");
            ToolTip.SetTip(heading, t.Path);
            var body = Ui.V(4,
                heading,
                Ui.Text(string.Join(" · ", facts), "muted").Also(x => x.TextWrapping = TextWrapping.Wrap),
                state.Status == TripStatusKind.Missing ? Ui.Text(t.Path, "caption").Also(x => x.TextTrimming = TextTrimming.PrefixCharacterEllipsis) : null,
                Ui.H(6, Ui.Icon(icon, 14, tone), Ui.Text(line, tone == "Warning" ? "warning" : "caption").Also(x => x.TextWrapping = TextWrapping.Wrap), version is null ? null : Ui.Text(version, "caption")),
                actions.Margin(0, 6, 0, 0));
            var card = Ui.Card(Ui.Columns("Auto,*", Ui.Icon("map-pin", 20, "Accent"), body.Margin(12, 0, 0, 0)), 14);
            AutomationProperties.SetName(card, title + ", " + line);
            list.Children.Add(card);
        }
        if (writable)
        {
            list.Children.Add(Ui.Button(s["LinkAnotherTrip"], "plus", "primary").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Click += async (_, _) => await m.LinkTripAsync(); }));
        }
        return list;
    }
}
