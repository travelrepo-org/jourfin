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
            case "TrackEditor":
                return TrackEditorView.Build(w);
            case "Tracks" when d.Recordings.Count > 0 || d.Tracks.Count > 0:
                return Ui.Scroll(Recordings(w), 24);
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
            "Tracks" => Ui.EmptyState("route", s["TracksEmptyTitle"], s["TracksEmptyBody"], Action("AddRecordings", "plus", m.Workspace.ReadOnly ? null : m.AddRecordingsAsync)),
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
            StyleId = w.Model.MapBackground,
            Tiles = w.Model.EditorTiles,
        };
        Avalonia.Automation.AutomationProperties.SetName(map, s["Map"]);
        Avalonia.Automation.AutomationProperties.SetHelpText(map, s["MapKeys"]);
        var background = BackgroundMenu(w);
        background.HorizontalAlignment = HorizontalAlignment.Right;
        background.VerticalAlignment = VerticalAlignment.Top;
        background.Margin = new Thickness(12);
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
        return placed.Count > 0 ? new Grid { Children = { map, background } } : new Grid { Children = { map, note, background } };
    }

    /// <summary>
    /// The background menu of map views (mockup TrackDraw): the offline styles and the editors' online map, each with a
    /// badge that says whether it stays on this computer.
    /// </summary>
    public static Button BackgroundMenu(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var current = Jourfin.Templates.BuiltInTemplates.MapStyle(m.MapBackground)!;
        var button = Ui.Button(s.Format("MapBackgroundIs", s[current.NameKey]), "layers", "compact");
        AutomationProperties.SetName(button, s.Format("MapBackgroundIs", s[current.NameKey]));
        var menu = new MenuFlyout();
        foreach (var style in Jourfin.Templates.BuiltInTemplates.MapStyles)
        {
            var online = style.Tiles is not null;
            var badge = online ? s.Format("MapOnlineBadge", Jourfin.Infrastructure.EditorMap.Host(m.EditorProvider)) : s["MapOfflineBadge"];
            var item = new MenuItem
            {
                Header = Ui.V(0, Ui.Text(s[style.NameKey]).Also(t => t.FontWeight = style.Id == current.Id ? FontWeight.SemiBold : FontWeight.Normal), Ui.Text(badge, "caption")),
                Icon = Ui.Icon(style.Id == current.Id ? "check" : online ? "globe" : "hard-drive", 16),
            };
            AutomationProperties.SetName(item, s[style.NameKey] + ". " + badge);
            var id = style.Id;
            item.Click += async (_, _) => await m.SetMapBackgroundAsync(id);
            menu.Items.Add(item);
        }
        button.Flyout = menu;
        return button;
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

    /// <summary>A small offline map of a track for its card: the line by provenance, no tiles, not interactive.</summary>
    private static Control SmallMap(Jourfin.Geo.Tracks.BuiltTrack built)
    {
        var all = built.Points.Select(p => new Jourfin.Geo.GeoPoint(p.Latitude, p.Longitude)).ToList();
        if (all.Count < 2) return new Border { Width = 0 };
        var map = new MapView
        {
            Width = 148,
            Height = 84,
            Lines = [.. built.Sections.SelectMany(TrackEditorView.ByProvenance)],
            Content = Jourfin.Geo.GeoBounds.Of(all),
            IsHitTestVisible = false,
            Focusable = false,
            FitPadding = 6,
            FitMinimumDegrees = 0.0003,
        };
        Avalonia.Automation.AutomationProperties.SetAccessibilityView(map, Avalonia.Automation.AccessibilityView.Raw);
        return new Border { Child = map, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>
    /// Tracks and recordings (T05, T06; mockup Tracks): joined recordings first, with "Keep separate"; then the tracks
    /// with their kind, where they come from, time, distance and ascent; then the recordings no track uses, such as a
    /// reference next to a more precise duplicate.
    /// </summary>
    private static Control Recordings(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var writable = !m.Workspace.ReadOnly;
        var list = Ui.V(8);
        list.MaxWidth = 860;
        list.HorizontalAlignment = HorizontalAlignment.Left;
        var recordings = d.Recordings.OrderBy(r => r.Span?.From ?? NodaTime.Instant.MaxValue).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList();
        var add = Ui.Button(s["AddRecordings"], "plus", "compact");
        add.IsEnabled = writable;
        add.Click += async (_, _) => await m.AddRecordingsAsync();
        var newTrack = Ui.Button(s["NewTrack"], "pencil", "compact");
        newTrack.IsEnabled = writable;
        newTrack.Click += (_, _) => m.NewTrack();
        list.Children.Add(Ui.Columns("*,Auto", Ui.Text(s.Format("TracksAndRecordings", d.Tracks.Count, recordings.Count), "muted").Also(t => t.VerticalAlignment = VerticalAlignment.Center), Ui.H(6, newTrack, add)).Margin(0, 0, 0, 6));

        // "Joined 60 recordings into one track": the suggestion is in place; keeping them separate is one click.
        foreach (var group in recordings.Where(r => r.JoinGroup.Value is not null && !r.JoinGroup.IsOverridden).GroupBy(r => r.JoinGroup.Value!.Value))
        {
            var members = group.ToList();
            var joinedTrack = d.Tracks.FirstOrDefault(t => t.Source?.Kind == "join" && t.Source.Group == group.Key);
            if (joinedTrack is null || joinedTrack.Edited) continue;
            var first = members[0];
            var device = first.Device ?? s["Format." + first.SourceFormat];
            var body = Ui.V(6,
                Ui.Text(s.Format("JoinedTitle", members.Count), "title"),
                Ui.Text(s.Format("JoinedBody", device, m.RecordingWhen(first).Split(" · ")[0], members.Count), "muted").Also(t => t.TextWrapping = TextWrapping.Wrap),
                Ui.Text(string.Join(" · ", members.Take(3).Select(r => r.SourceName)) + (members.Count > 3 ? " · " + s.Format("AndMore", members.Count - 3) : ""), "caption").Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
            var actions = Ui.Flow(6);
            if (writable)
            {
                var separate = Ui.Button(s.Format("KeepSeparate", members.Count), null, "compact");
                separate.Click += (_, _) => m.KeepRecordingsSeparate(group.Key);
                actions.Children.Add(separate);
            }
            var card = Ui.Card(Ui.Columns("Auto,*", Ui.Icon("sparkles", 18, "Accent"), Ui.V(10, body, actions).Margin(12, 0, 0, 0)), 14, "card");
            AutomationProperties.SetName(card, s.Format("JoinedTitle", members.Count));
            list.Children.Add(card);
        }

        // The tracks: what maps, profiles and animations show.
        if (d.Tracks.Count > 0) list.Children.Add(Ui.Text(s["TracksShown"], "label").Margin(0, 10, 0, 2));
        foreach (var track in d.Tracks)
        {
            var built = m.Built(track);
            var origin = track.Source is null ? s["TrackByHand"] : track.Edited ? s["TrackEdited"] : s["TrackSuggested." + track.Source.Kind];
            var facts = new List<string> { s["TrackKind." + track.Kind] };
            if (m.TrackWhen(built) is { } when) facts.Add(when);
            if (built.Total.DistanceMetres > 0) facts.Add(built.Bindings(s.Culture)["track.distance"]);
            if (built.Total.Ascent is { } ascent && ascent >= 1) facts.Add("↑ " + ascent.ToString("#,0", s.Culture) + " m");
            if (built.Total.MovingTime is { } moving) facts.Add(s.Format("MovingTime", built.Bindings(s.Culture)["track.moving_time"]));
            var recordingsUsed = track.Recordings.Count();
            var line = new List<string> { origin };
            line.Add(track.Parts.All(x => x is RecordingPart)
                ? recordingsUsed == 1 ? s["TrackOneRecording"] : s.Format("TrackRecordings", recordingsUsed)
                : track.Parts.Count == 1 ? s["TrackOnePart"] : s.Format("TrackPartsCount", track.Parts.Count));
            if (built.Pauses.Count > 0) line.Add(built.Pauses.Count == 1 ? s["TrackOnePause"] : s.Format("TrackPauses", built.Pauses.Count));
            var delete = Ui.IconButton("trash-2", s.Format("DeleteTrackNamed", track.Name), "small");
            delete.IsEnabled = writable;
            delete.Click += async (_, _) => await m.RemoveTrackAsync(track.Id);
            var body = Ui.V(2, Ui.Line(track.Name, "title"), Ui.Text(string.Join(" · ", facts), "muted").Also(t => t.TextWrapping = TextWrapping.Wrap),
                Ui.Text(string.Join(" · ", line), "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
            var open = new Button { Content = Ui.Columns("Auto,*,Auto", Ui.Icon(Dialogs.ActivityIcon(TrackIconKind(track.Kind)), 20, "Accent"), body.Margin(12, 0), SmallMap(built)), HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0) }.Classed("ghost");
            var id = track.Id;
            open.Click += (_, _) => m.OpenTrackEditor(id);
            ToolTip.SetTip(open, s["OpenInEditor"]);
            var card = Ui.Card(Ui.Columns("*,Auto", open, delete), 14);
            AutomationProperties.SetName(open, track.Name + ", " + string.Join(", ", facts) + ", " + origin + ". " + s["OpenInEditor"]);
            list.Children.Add(card);
        }

        var inTracks = d.Tracks.SelectMany(t => t.Recordings).ToHashSet();
        var loose = recordings.Where(r => !inTracks.Contains(r.Id)).ToList();
        if (loose.Count > 0) list.Children.Add(Ui.Text(s["RecordingsNotInATrack"], "label").Margin(0, 10, 0, 2));
        var names = d.Recordings.ToDictionary(r => r.Id, r => r.Name);
        var items = d.TripSnapshots.SelectMany(t => t.Items).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First().Title);
        foreach (var r in loose)
        {
            var facts = new List<string>();
            if (r.SourceName is { } file && !Path.GetFileNameWithoutExtension(file).Equals(r.Name, StringComparison.Ordinal)) facts.Add(file);
            facts.Add(s["Format." + r.SourceFormat]);
            if (r.Device is { } device && !device.Equals(s["Format." + r.SourceFormat], StringComparison.Ordinal)) facts.Add(device);
            facts.Add(m.RecordingWhen(r));
            facts.Add(s.Format("PointsCount", r.Points.Count()));
            if (r.Range is not null) facts.Add(s["RangeOnly"]);
            var lines = Ui.V(2, Ui.Line(r.Name, "title"), Ui.Text(string.Join(" · ", facts), "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
            foreach (var origin in r.Origins.Where(o => o.Kind == "trip"))
            {
                var where = origin.Item is { } item && items.TryGetValue(item, out var title) ? s.Format("FromTripItem", title) : s["FromTrip"];
                lines.Children.Add(Ui.H(5, Ui.Icon(origin.Gone ? "triangle-alert" : "map-pin", 13, origin.Gone ? "Warning" : "Text.Subtle"),
                    Ui.Text(origin.Gone ? where + " · " + s["NoLongerInTrip"] : where, "caption")));
            }
            Control? action = null;
            if (r.SameAs is { } other && names.TryGetValue(other, out var otherName))
            {
                lines.Children.Add(Ui.H(5, Ui.Icon(r.ReferenceOnly.Value ? "eye-off" : "circle-check", 13, "Text.Subtle"),
                    Ui.Text(r.ReferenceOnly.Value ? s.Format("ReferenceOnly", otherName) : s.Format("UsedInsteadOf", otherName), "caption").Also(t => t.TextWrapping = TextWrapping.Wrap)));
                if (r.ReferenceOnly.Value && writable)
                {
                    var use = Ui.Button(s["UseThisOne"], null, "compact");
                    use.Click += (_, _) => m.UseRecording(r.Id);
                    action = use;
                }
            }
            var remove = Ui.IconButton("trash-2", s.Format("RemoveRecordingNamed", r.Name), "small");
            remove.IsEnabled = writable;
            remove.Click += async (_, _) => await m.RemoveRecordingAsync(r.Id);
            var icon = r.ReferenceOnly.Value ? "eye-off" : r.SourceFormat == "google-history" ? "globe" : "route";
            var row = Ui.Card(Ui.Columns("Auto,*,Auto,Auto", Ui.Icon(icon, 18, r.ReferenceOnly.Value ? "Text.Subtle" : "Accent"), lines.Margin(12, 0), action, remove), 12);
            if (r.ReferenceOnly.Value) row.Opacity = 0.75;
            AutomationProperties.SetName(row, r.Name + ", " + string.Join(", ", facts) + (r.ReferenceOnly.Value ? ", " + s["Reference"] : ""));
            list.Children.Add(row);
        }

        var drop = new Border
        {
            Child = Ui.V(4, Ui.H(8, Ui.Icon("upload", 16, "Text.Muted"), Ui.Text(s["DropRecordingsHere"], "strong")), Ui.Text(s["DropRecordingsFormats"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap)),
            Padding = new Thickness(16, 14),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 10, 0, 0),
        }.Res(Border.BorderBrushProperty, "Line.Strong");
        list.Children.Add(drop);
        return list;
    }

    /// <summary>The activity icon for a track kind.</summary>
    private static string TrackIconKind(string kind) => kind switch
    {
        "hike" or "walk" or "run" => "walk",
        "car" or "bus" or "train" or "ferry" or "flight" or "bike" => kind,
        _ => "walk",
    };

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

            // Items of the trip that have a track of their own lead to it, such as a hike with its GPX.
            Control? itemTracks = null;
            if (snapshot is not null)
            {
                var withTracks = snapshot.Items.Where(i => d.Tracks.Any(tr => tr.Source?.Item == i.Id)).ToList();
                if (withTracks.Count > 0)
                {
                    var flow = Ui.Flow(6, Ui.Text(s["TripItemTracks"], "caption").Also(x => x.VerticalAlignment = VerticalAlignment.Center));
                    foreach (var item in withTracks)
                    {
                        var itemId = item.Id;
                        var go = Ui.Button(item.Title, "route", "ghost", "compact");
                        AutomationProperties.SetName(go, s.Format("OpenTrackOfItem", item.Title));
                        go.Click += (_, _) => m.OpenTrackOfItem(itemId);
                        flow.Children.Add(go);
                    }
                    itemTracks = flow;
                }
            }

            // The folder is a detail: shown when it is missing, otherwise on hover.
            var heading = Ui.Text(title, "title");
            ToolTip.SetTip(heading, t.Path);
            var body = Ui.V(4,
                heading,
                Ui.Text(string.Join(" · ", facts), "muted").Also(x => x.TextWrapping = TextWrapping.Wrap),
                state.Status == TripStatusKind.Missing ? Ui.Text(t.Path, "caption").Also(x => x.TextTrimming = TextTrimming.PrefixCharacterEllipsis) : null,
                Ui.H(6, Ui.Icon(icon, 14, tone), Ui.Text(line, tone == "Warning" ? "warning" : "caption").Also(x => x.TextWrapping = TextWrapping.Wrap), version is null ? null : Ui.Text(version, "caption")),
                itemTracks,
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
