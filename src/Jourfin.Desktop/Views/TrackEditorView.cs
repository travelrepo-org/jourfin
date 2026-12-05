using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Application.Recordings;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Tracks;
using Jourfin.Rendering.Maps;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>
/// The track editor (TRACKS.md §4; mockups TrackEditor, TrackDraw): parts, filters and pauses on the left; the map with
/// the track per part and provenance, recordings not used faintly and photos as markers; the profile with the selected
/// range shared with the map; on the right the selection with its tools and the track's statistics.
/// </summary>
public static class TrackEditorView
{
    /// <summary>The editor for the open track.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        if (m.OpenTrack is not { } track || m.EditorBuilt() is not { } b) return Ui.EmptyState("route", s["TrackGone"], s["TrackGoneBody"]);
        var (built, points) = b;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("280,*,300") };
        grid.Children.Add(new ScrollViewer { Content = Parts(w, track, built).Margin(16, 12, 12, 16) }.Also(x => Grid.SetColumn(x, 0)));
        grid.Children.Add(Center(w, track, built, points).Also(x => Grid.SetColumn(x, 1)));
        grid.Children.Add(new ScrollViewer { Content = Inspector(w, track, built, points).Margin(12, 12, 16, 16) }.Also(x => Grid.SetColumn(x, 2)));
        return grid;
    }

    /// <summary>
    /// The editor's keys (TRACKS.md §4): C cut out, K keep only, S split, P trim the pause, D draw, L leg, M move a
    /// point, X remove a point, V select, Enter finish a drawing, Escape back to selecting. True when the key was one.
    /// </summary>
    public static bool Shortcut(ShellModel m, Avalonia.Input.Key key)
    {
        switch (key)
        {
            case Avalonia.Input.Key.C: m.CutSelection(); return true;
            case Avalonia.Input.Key.K: m.KeepSelection(); return true;
            case Avalonia.Input.Key.S: m.SplitAtSelection(); return true;
            case Avalonia.Input.Key.P: m.TrimPauseInSelection(); return true;
            case Avalonia.Input.Key.D: m.SetTool(TrackTool.Draw); return true;
            case Avalonia.Input.Key.L: m.SetTool(TrackTool.Leg); return true;
            case Avalonia.Input.Key.M: m.SetTool(TrackTool.Move); return true;
            case Avalonia.Input.Key.X: m.SetTool(TrackTool.Remove); return true;
            case Avalonia.Input.Key.V: m.SetTool(TrackTool.Select); return true;
            case Avalonia.Input.Key.Enter when m.EditorTool == TrackTool.Draw: m.FinishDrawing(); return true;
            case Avalonia.Input.Key.Escape when m.EditorTool != TrackTool.Select: m.SetTool(TrackTool.Select); return true;
            default: return false;
        }
    }

    private static (Guid Part, Point From)? dragging;

    // ---- left: parts, filters, pauses ----

    private static Control Parts(MainWindow w, Track track, BuiltTrack built)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var writable = !m.Workspace.ReadOnly;
        var list = Ui.V(6, Ui.Text(s["EditorParts"], "label"));
        foreach (var (part, index) in track.Parts.Select((p, i) => (p, i)))
        {
            var stats = built.Parts.FirstOrDefault(x => x.Part == part.Id).Statistics;
            var (icon, title) = part switch
            {
                RecordingPart r => ("route", d.Recordings.FirstOrDefault(x => x.Id == r.Recording)?.Name ?? s["PartRecording"]),
                DrawnPart => ("pencil", s["PartDrawn"]),
                PhotosPart => ("images", s["PartPhotos"]),
                LegPart l => (Dialogs.ActivityIcon(l.Kind ?? "flight"), s["TrackKind." + (l.Kind ?? "other")]),
                _ => ("route", s["PartRecording"]),
            };
            var facts = new List<string>();
            if (Jourfin.Core.Commands.TrackEdits.SpanOf(part, d) is { } span) facts.Add(m.TrackWhenSpan(span));
            if (stats is not null && stats.DistanceMetres > 0) facts.Add((stats.DistanceMetres / 1000).ToString("0.0", s.Culture) + " km");
            if (part is RecordingPart { Cuts.Count: > 0 } rp) facts.Add(rp.Cuts.Count == 1 ? s["OneCut"] : s.Format("Cuts", rp.Cuts.Count));
            if (part is RecordingPart { Keep: not null }) facts.Add(s["Trimmed"]);
            if (part is DrawnPart dp) facts.Add(s.Format("DrawnPoints", dp.Waypoints.Count, dp.Waypoints.Count(x => x.Media is not null)));
            var row = new Button
            {
                Content = Ui.Columns("Auto,*", Ui.Icon(icon, 16, "Accent").Margin(0, 2, 10, 0), Ui.V(1, Ui.Line(title, "strong"), Ui.Text(string.Join(" · ", facts), "caption").Also(t => t.TextWrapping = TextWrapping.Wrap))),
                Tag = part.Id,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            }.Classed("row").Named(title + ", " + string.Join(", ", facts));
            if (m.EditorPart == part.Id) row.Classes.Add("selected");
            row.Click += (_, _) => { m.EditorPart = part.Id; m.Refresh(); };
            AutomationProperties.SetAutomationId(row, "part-" + part.Id);
            if (writable)
            {
                // Alt+↑/↓ moves the part; dragging it onto another puts it before that one.
                row.KeyDown += (_, e) =>
                {
                    if (e.KeyModifiers != Avalonia.Input.KeyModifiers.Alt || e.Key is not (Avalonia.Input.Key.Up or Avalonia.Input.Key.Down)) return;
                    m.EditorPart = part.Id;
                    m.MovePartBy(part.Id, up: e.Key == Avalonia.Input.Key.Up);
                    e.Handled = true;
                };
                row.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, (_, e) => dragging = (part.Id, e.GetPosition(list)), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
                row.AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent, (_, e) =>
                {
                    if (dragging is not { } drag || drag.Part != part.Id) return;
                    dragging = null;
                    var at = e.GetPosition(list);
                    if (Math.Abs(at.Y - drag.From.Y) < 8) return;
                    var target = list.GetVisualAt(at) is Avalonia.Visual hit ? hit.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault(b => b.Tag is Guid) : null;
                    if (target?.Tag is not Guid over || over == part.Id) return;
                    var parts = track.Parts.Select(p => p.Id).ToList();
                    var before = parts.IndexOf(over) > parts.IndexOf(part.Id) ? parts.ElementAtOrDefault(parts.IndexOf(over) + 1) : over;
                    m.MovePartBefore(part.Id, before == Guid.Empty ? null : before);
                    e.Handled = true;
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            }
            list.Children.Add(row);
            if (m.EditorPart == part.Id && writable)
            {
                var actions = Ui.Flow(4,
                    Ui.IconButton("chevron-up", s["MoveUp"], "small").Also(x => { x.IsEnabled = index > 0; x.Click += (_, _) => m.MovePartBy(part.Id, up: true); }),
                    Ui.IconButton("chevron-down", s["MoveDown"], "small").Also(x => { x.IsEnabled = index < track.Parts.Count - 1; x.Click += (_, _) => m.MovePartBy(part.Id, up: false); }),
                    Ui.IconButton("rotate-cw", s["ReversePart"], "small").Also(x => x.Click += (_, _) => m.ReversePart(part.Id)),
                    Ui.IconButton("trash-2", s["RemovePart"], "small").Also(x => x.Click += (_, _) => m.RemovePart(part.Id)));
                if (index > 0)
                {
                    var joins = new[] { (TrackJoin.Direct, s["JoinDirect"]), (TrackJoin.Line, s["JoinLine"]), (TrackJoin.Gap, s["JoinGap"]) };
                    var join = new ComboBox { ItemsSource = joins.Select(j => j.Item2).ToList(), SelectedIndex = Array.FindIndex(joins, j => j.Item1 == part.Join), MinWidth = 120 };
                    AutomationProperties.SetName(join, s["JoinToBefore"]);
                    join.SelectionChanged += (_, _) => { if (join.SelectedIndex >= 0 && joins[join.SelectedIndex].Item1 != part.Join) m.SetJoin(part.Id, joins[join.SelectedIndex].Item1); };
                    actions.Children.Add(join);
                }
                list.Children.Add(actions.Margin(26, 0, 0, 4));
            }
        }
        if (writable) list.Children.Add(AddMenu(w, track).Also(x => x.HorizontalAlignment = HorizontalAlignment.Left));

        list.Children.Add(Ui.Text(s["EditorFilters"], "label").Margin(0, 14, 0, 0));
        var f = track.Filters;
        list.Children.Add(Switch(w, s["FilterSpikes"], f.Spikes, on => m.SetFilters(x => x with { Spikes = on })));
        var smooth = new ComboBox { ItemsSource = new[] { s["SmoothOff"], s["SmoothLight"], s["SmoothMedium"], s["SmoothStrong"] }, SelectedIndex = (int)f.Smooth, MinWidth = 120, IsEnabled = writable };
        AutomationProperties.SetName(smooth, s["FilterSmooth"]);
        smooth.SelectionChanged += (_, _) => { if (smooth.SelectedIndex >= 0 && smooth.SelectedIndex != (int)track.Filters.Smooth) m.SetFilters(x => x with { Smooth = (SmoothStrength)smooth.SelectedIndex }); };
        list.Children.Add(Ui.Columns("*,Auto", Ui.Text(s["FilterSmooth"]).Also(t => t.VerticalAlignment = VerticalAlignment.Center), smooth));
        list.Children.Add(Switch(w, s["FilterSimplify"], f.Simplify, on => m.SetFilters(x => x with { Simplify = on })));
        list.Children.Add(Switch(w, s.Format("FilterPauses", built.Pauses.Count), f.Pauses, on => m.SetFilters(x => x with { Pauses = on })));
        list.Children.Add(Switch(w, s["FilterElevation"], f.FillElevation, on => m.SetFilters(x => x with { FillElevation = on })));

        if (built.Pauses.Count > 0)
        {
            list.Children.Add(Ui.Text(s["EditorPauses"], "label").Margin(0, 14, 0, 0));
            var zone = m.HistoryZone();
            foreach (var pause in built.Pauses)
            {
                var label = s.Format("PauseLine", pause.From.InZone(zone).TimeOfDay.ToString("HH:mm", s.Culture), (int)Math.Round(pause.Length.TotalMinutes));
                var choice = new ComboBox { ItemsSource = new[] { s["PauseKeep"], s["PauseCollapse"], s["PauseTrim"] }, SelectedIndex = (int)pause.Action, MinWidth = 110, IsEnabled = writable };
                AutomationProperties.SetName(choice, label);
                choice.SelectionChanged += (_, _) => { if (choice.SelectedIndex >= 0 && choice.SelectedIndex != (int)pause.Action) m.DecidePause(pause, (PauseAction)choice.SelectedIndex); };
                list.Children.Add(Ui.Columns("*,Auto", Ui.V(0, Ui.Text(label), Ui.Text(pause.Decided ? s["PauseDecided"] : s["PauseFound"], "caption")).Also(x => x.VerticalAlignment = VerticalAlignment.Center), choice));
            }
        }
        return list;
    }

    private static Control Switch(MainWindow w, string label, bool value, Action<bool> change)
    {
        var toggle = new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null, IsEnabled = !w.Model.Workspace!.ReadOnly };
        AutomationProperties.SetName(toggle, label);
        toggle.IsCheckedChanged += (_, _) => { if (toggle.IsChecked != value) change(toggle.IsChecked == true); };
        return Ui.Columns("*,Auto", Ui.Text(label).Also(t => t.VerticalAlignment = VerticalAlignment.Center), toggle);
    }

    private static Button AddMenu(MainWindow w, Track track)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var button = Ui.Button(s["AddPart"], "plus", "compact");
        var menu = new MenuFlyout();
        var used = track.Recordings.ToHashSet();
        var recordings = new MenuItem { Header = s["AddPartRecording"], Icon = Ui.Icon("route", 16) };
        foreach (var r in d.Recordings.Where(r => !used.Contains(r.Id)).OrderBy(r => r.Span?.From ?? NodaTime.Instant.MaxValue))
        {
            var id = r.Id;
            recordings.Items.Add(new MenuItem { Header = r.Name + " · " + m.RecordingWhen(r) }.Also(x => x.Click += (_, _) => m.AddRecordingPart(id)));
        }
        recordings.IsEnabled = recordings.Items.Count > 0;
        menu.Items.Add(recordings);
        menu.Items.Add(new MenuItem { Header = s["AddPartDraw"], Icon = Ui.Icon("pencil", 16) }.Also(x => x.Click += (_, _) => m.SetTool(TrackTool.Draw)));
        menu.Items.Add(new MenuItem { Header = s["AddPartPhotos"], Icon = Ui.Icon("images", 16) }.Also(x => x.Click += (_, _) => m.AddPhotosPart()));
        var legs = new MenuItem { Header = s["AddPartLegFromTrip"], Icon = Ui.Icon("plane", 16) };
        foreach (var snapshot in d.TripSnapshots)
        {
            foreach (var leg in snapshot.Legs)
            {
                var item = snapshot.Items.FirstOrDefault(i => i.Id == leg.Id);
                var places = snapshot.Places.ToDictionary(p => p.Id, p => p.Name);
                var name = item?.Title ?? $"{places.GetValueOrDefault(leg.From)} → {places.GetValueOrDefault(leg.To)}";
                var copy = leg;
                legs.Items.Add(new MenuItem { Header = name }.Also(x => x.Click += (_, _) => m.AddLegFromTrip(copy)));
            }
        }
        legs.IsEnabled = legs.Items.Count > 0;
        menu.Items.Add(legs);
        menu.Items.Add(new MenuItem { Header = s["AddPartLegByClicks"], Icon = Ui.Icon("route", 16) }.Also(x => x.Click += (_, _) => m.SetTool(TrackTool.Leg)));
        var join = new MenuItem { Header = s["JoinWithTrack"], Icon = Ui.Icon("link", 16) };
        foreach (var other in d.Tracks.Where(t => t.Id != track.Id))
        {
            var id = other.Id;
            join.Items.Add(new MenuItem { Header = other.Name }.Also(x => x.Click += (_, _) => m.JoinWith(id)));
        }
        join.IsEnabled = join.Items.Count > 0;
        menu.Items.Add(join);
        menu.Items.Add(new MenuItem { Header = s["SortPartsByTime"], Icon = Ui.Icon("clock", 16) }.Also(x => x.Click += (_, _) => m.SortParts()));
        button.Flyout = menu;
        return button;
    }

    // ---- centre: map and profile ----

    private static Control Center(MainWindow w, Track track, BuiltTrack built, IReadOnlyList<AlongPoint> points)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var lines = new List<MapLine>();
        // Recordings no track part uses are shown faintly, as references.
        foreach (var r in d.Recordings.Where(r => !track.Recordings.Contains(r.Id)))
        {
            foreach (var segment in r.Segments) lines.Add(new MapLine([.. segment.Points.Select(p => new GeoPoint(p.Latitude, p.Longitude))], MapLineKind.Measured, "@inferred"));
        }
        foreach (var section in built.Sections) lines.AddRange(ByProvenance(section));
        var photos = m.EditorPhotoSelection().ToList();
        // Photos as thumbnails while they are few enough to tell apart; beyond that as dots.
        var thumbnails = photos.Count <= 80;
        var markers = photos.Select(x => new MapMarker(new GeoPoint(x.Position!.Latitude, x.Position.Longitude), x.Position.Provenance != Provenance.Measured, thumbnails ? m.MapThumbnail(x) : null)).ToList();
        markers.AddRange(m.DrawnPoints.Select(p => new MapMarker(new GeoPoint(p.At.Latitude, p.At.Longitude), p.Media is null)));
        if (m.EditorRange is { } range)
        {
            var selected = points.Where(p => p.Along >= range.From && p.Along <= range.To).Select(p => new GeoPoint(p.Point.Latitude, p.Point.Longitude)).ToList();
            var highlight = w.TryFindResource("Highlight", w.ActualThemeVariant, out var hb) && hb is ISolidColorBrush brush ? "#" + brush.Color.ToString()[3..] : "#D9731A";
            if (selected.Count > 1) lines.Add(new MapLine(selected, MapLineKind.Measured, highlight));
        }
        if (m.DrawnPoints.Count > 1) lines.Add(new MapLine([.. m.DrawnPoints.Select(p => new GeoPoint(p.At.Latitude, p.At.Longitude))], MapLineKind.Manual));
        var all = built.Points.Select(p => new GeoPoint(p.Latitude, p.Longitude)).ToList();
        var map = new MapView
        {
            Language = s.Language,
            Lines = lines,
            Markers = markers,
            Content = Jourfin.Geo.GeoBounds.Of(all.Count > 0 ? all : [.. photos.Select(x => new GeoPoint(x.Position!.Latitude, x.Position.Longitude))]),
            StyleId = m.MapBackground,
            Tiles = m.EditorTiles,
            Crosshair = m.EditorTool != TrackTool.Select,
        };
        AutomationProperties.SetName(map, s["EditorMap"]);
        AutomationProperties.SetAutomationId(map, "track-map");
        if (m.EditorCamera is { } camera) map.Camera = camera;
        map.CameraChanged += (_, _) => m.EditorCamera = map.Camera;
        AutomationProperties.SetHelpText(map, m.EditorTool == TrackTool.Select ? s["MapKeys"] + " " + s["EditorMapSelect"] : s["EditorMapKeys"]);
        map.Clicked += (_, click) => m.MapClicked(click);
        var background = PageViews.BackgroundMenu(w);
        background.HorizontalAlignment = HorizontalAlignment.Right;
        background.VerticalAlignment = VerticalAlignment.Top;
        background.Margin = new Thickness(12);
        var hint = m.EditorTool switch
        {
            TrackTool.Draw => s.Format("ToolDrawHint", m.DrawnPoints.Count),
            TrackTool.Leg => m.LegStart is null ? s["ToolLegStartHint"] : s["ToolLegEndHint"],
            TrackTool.Move => m.MovingPoint is null ? s["ToolMovePickHint"] : s["ToolMovePlaceHint"],
            TrackTool.Remove => s["ToolRemoveHint"],
            _ => null,
        };
        var mapArea = new Grid { Children = { map, background, PhotoSelector(w).Also(x => { x.HorizontalAlignment = HorizontalAlignment.Left; x.VerticalAlignment = VerticalAlignment.Bottom; x.Margin = new Thickness(12); }) } };
        if (hint is not null)
        {
            mapArea.Children.Add(new Border
            {
                Child = Ui.Text(hint, "strong"),
                Padding = new Thickness(12, 6),
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(12),
            }.Res(Border.BackgroundProperty, "Bg.Surface"));
        }
        var profile = Profile(w, built, points);
        var rows = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        rows.Children.Add(mapArea);
        rows.Children.Add(profile.Also(x => Grid.SetRow(x, 1)));
        return rows;
    }

    /// <summary>Which photos the map shows: all, none, a chapter, a day, a camera, a source or a tag.</summary>
    private static Control PhotoSelector(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var located = d.Library.Where(x => x.Position is not null).ToList();
        var zone = m.HistoryZone();
        var options = new List<(string Key, string Label)> { ("all", s.Format("PhotosAll", located.Count)), ("none", s["PhotosNone"]) };
        options.AddRange(d.Storyboard.Chapters.Select(c => ("chapter:" + c.Id.Value, s["Chapter"] + ": " + c.Title.Value)));
        options.AddRange(located.Where(x => x.Taken?.Instant is not null).Select(x => x.Taken!.Instant!.Value.InZone(zone).Date).Distinct().Order()
            .Select(day => ("day:" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), s["Day"] + ": " + day.ToString("ddd d MMM", s.Culture))));
        options.AddRange(located.Select(x => x.Camera).OfType<string>().Distinct().Order().Select(c => ("camera:" + c, s["Camera"] + ": " + c)));
        var sources = located.Select(x => x.Source).Distinct().ToList();
        if (sources.Count > 1) options.AddRange(sources.Select(id => ("source:" + id.Value, s["Source"] + ": " + (d.Sources.FirstOrDefault(x => x.Id == id)?.Name ?? s["SourceAdded"]))));
        options.AddRange(located.SelectMany(x => x.Tags).Distinct().Order().Select(t => ("tag:" + t, "#" + t)));
        options.AddRange(d.Productions.Where(p => located.Any(x => d.UsedIn(x.Id).Any(u => u.Production == p.Id))).Select(p => ("output:" + p.Id.Value, s.Format("UsedInOutput", p.Title))));
        var box = new ComboBox { ItemsSource = options.Select(o => o.Label).ToList(), SelectedIndex = Math.Max(0, options.FindIndex(o => o.Key == m.EditorPhotos)), MinWidth = 160, MaxWidth = 280 };
        AutomationProperties.SetName(box, s["PhotosOnMap"]);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0 || options[box.SelectedIndex].Key == m.EditorPhotos) return;
            m.EditorPhotos = options[box.SelectedIndex].Key;
            m.Refresh();
        };
        return box;
    }

    /// <summary>A section drawn in pieces by how each stretch is known: recorded solid, drawn dashed, legs dashed, gaps dotted.</summary>
    internal static IEnumerable<MapLine> ByProvenance(ValueList<BuiltPoint> section)
    {
        if (section.Count < 2) yield break;
        static MapLineKind Kind(BuiltPoint p) => p.Lead switch
        {
            Provenance.Interpolated => MapLineKind.Interpolated,
            Provenance.Inferred => MapLineKind.Leg,
            Provenance.Manual => MapLineKind.Manual,
            _ => p.Provenance switch { Provenance.Inferred => MapLineKind.Leg, Provenance.Manual => MapLineKind.Manual, _ => MapLineKind.Measured },
        };
        var current = new List<GeoPoint> { new(section[0].Latitude, section[0].Longitude) };
        var kind = Kind(section[1]);
        for (var i = 1; i < section.Count; i++)
        {
            var k = Kind(section[i]);
            if (k != kind)
            {
                yield return new MapLine(current, kind is MapLineKind.Leg ? MapLineKind.Inferred : kind);
                current = [current[^1]];
                kind = k;
            }
            current.Add(new GeoPoint(section[i].Latitude, section[i].Longitude));
        }
        yield return new MapLine(current, kind is MapLineKind.Leg ? MapLineKind.Inferred : kind);
    }

    private static Control Profile(MainWindow w, BuiltTrack built, IReadOnlyList<AlongPoint> points)
    {
        var m = w.Model;
        var s = m.Strings;
        var byTime = m.ProfileAxis == "time" && built.Timing != TrackTiming.Untimed;
        var speed = m.ProfileValue == "speed" && built.Timing != TrackTiming.Untimed;
        double X(AlongPoint p) => byTime && p.Point.Time is { } t ? built.Axis(t).TotalSeconds : p.Along;
        var samples = new List<(double X, double Y)>();
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            if (byTime && p.Point.Time is null) continue;
            double y;
            if (speed)
            {
                var j = Math.Max(0, i - 3);
                var dt = p.Point.Time is { } t1 && points[j].Point.Time is { } t0 ? (t1 - t0).TotalHours : 0;
                y = dt > 0 ? (p.Along - points[j].Along) / 1000 / dt : double.NaN;
            }
            else y = p.Point.Elevation ?? double.NaN;
            samples.Add((X(p), y));
        }
        if (byTime) samples.Sort((a, b) => a.X.CompareTo(b.X));
        double ToX(double metres) => byTime && TrackEditing.TimeAt(points, metres) is { } t ? built.Axis(t).TotalSeconds : metres;
        double ToMetres(double x)
        {
            if (!byTime) return x;
            var hit = points.FirstOrDefault(p => p.Point.Time is { } t && built.Axis(t).TotalSeconds >= x);
            return hit.Point.Time is null ? points[^1].Along : hit.Along;
        }
        var length = points.Count > 0 ? points[^1].Along : 0;
        var view = new ProfileView
        {
            Height = 170,
            Samples = samples,
            Pauses = [.. built.Pauses.Select(p => (ToX(TrackEditing.MetresAt(points, p.From) ?? 0), ToX(TrackEditing.MetresAt(points, p.To) ?? 0)))],
            Breaks = [.. points.Where((p, i) => i > 0 && p.Section != points[i - 1].Section).Select(p => X(p))],
            Photos = [.. m.EditorPhotoSelection().Select(x => x.Taken?.Instant).OfType<NodaTime.Instant>()
                .Where(t => points.Count > 0 && points[0].Point.Time <= t && t <= points[^1].Point.Time)
                .Select(t => TrackEditing.MetresAt(points, t)).OfType<double>().Select(ToX)],
            Selection = m.EditorRange is { } r ? (ToX(r.From), ToX(r.To)) : null,
            FormatY = v => speed ? v.ToString("0", s.Culture) + " km/h" : v.ToString("#,0", s.Culture) + " m",
            FormatX = v => byTime ? $"{(int)(v / 3600)}:{(int)(v % 3600 / 60):00}" : (v / 1000).ToString(length < 2_000 ? "0.00" : length < 20_000 ? "0.0" : "0", s.Culture) + " km",
            Describe = r => TrackEditing.Describe(points, new TrackRange(ToMetres(r.From), ToMetres(r.To)), s),
            Margin = new Thickness(8, 0, 8, 4),
        };
        if (w.TryFindResource("Accent", w.ActualThemeVariant, out var accent) && accent is IBrush line) view.Line = line;
        if (w.TryFindResource("Highlight", w.ActualThemeVariant, out var highlightBrush) && highlightBrush is IBrush hl) view.Highlight = hl;
        if (w.TryFindResource("Text.Muted", w.ActualThemeVariant, out var muted) && muted is IBrush mutedBrush) view.Muted = mutedBrush;
        AutomationProperties.SetName(view, speed ? s["ProfileSpeed"] : s["ProfileElevation"]);
        AutomationProperties.SetAutomationId(view, "track-profile");
        AutomationProperties.SetHelpText(view, m.EditorRange is { } sel ? TrackEditing.Describe(points, sel, s) : s["ProfileKeys"]);
        view.SelectionChanged += (_, sel) => m.SelectRange(sel is { } x ? new TrackRange(ToMetres(x.From), ToMetres(x.To)) : null);
        if (built.Points.All(p => p.Elevation is null) && !speed) view.IsVisible = false;
        var noHeights = Ui.Text(s["ProfileNoElevation"], "caption").Also(t => { t.IsVisible = !view.IsVisible; t.Margin = new Thickness(16, 8); });
        var modes = Ui.H(12,
            Ui.Text(s["Profile"], "label").Also(t => t.VerticalAlignment = VerticalAlignment.Center),
            ShellViews.Segmented([("elevation", s["ProfileElevation"], null), ("speed", s["ProfileSpeed"], null)], m.ProfileValue, v => { m.ProfileValue = v; m.Refresh(); }),
            ShellViews.Segmented([("distance", s["ByDistance"], null), ("time", s["ByTime"], null)], m.ProfileAxis, v => { m.ProfileAxis = v; m.Refresh(); }),
            Ui.Text(byTime || m.ProfileAxis != "time" ? s["ProfileKeysShort"] : s["ProfileNoTime"], "caption").Also(t => t.VerticalAlignment = VerticalAlignment.Center));
        return new Border { Child = Ui.V(4, modes.Margin(16, 8, 16, 0), view, noHeights), BorderThickness = new Thickness(0, 1, 0, 0) }.Res(Border.BorderBrushProperty, "Line");
    }

    // ---- right: selection and statistics ----

    private static Control Inspector(MainWindow w, Track track, BuiltTrack built, IReadOnlyList<AlongPoint> points)
    {
        var m = w.Model;
        var s = m.Strings;
        var writable = !m.Workspace!.ReadOnly;
        var panel = Ui.V(8);
        if (m.EditorRange is { } range && range.Length > 0)
        {
            var times = TrackEditing.Times(points, range);
            panel.Children.Add(Ui.Text(s["SelectedRange"], "label"));
            panel.Children.Add(Ui.Text(TrackEditing.Describe(points, range, s), "strong").Also(t => t.TextWrapping = TextWrapping.Wrap));
            var pause = TrackEditing.PauseIn(built, points, range);
            if (pause is not null)
            {
                panel.Children.Add(Ui.Text(s.Format("RangeHoldsPause", (int)Math.Round(pause.Length.TotalMinutes)), "muted").Also(t => t.TextWrapping = TextWrapping.Wrap));
            }
            var tools = Ui.V(6);
            Button Tool(string key, string icon, string shortcut, Action run, bool enabled = true)
            {
                var b = Ui.Button(s[key], icon);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.IsEnabled = writable && enabled;
                ToolTip.SetTip(b, s[key] + " (" + shortcut + ")");
                b.Click += (_, _) => run();
                return b;
            }
            tools.Children.Add(Tool("CutOut", "scissors", "C", m.CutSelection, times is not null));
            if (pause is not null) tools.Children.Add(Tool("TrimOnlyPause", "timer", "P", m.TrimPauseInSelection));
            tools.Children.Add(Tool("KeepOnly", "crop", "K", m.KeepSelection, times is not null));
            tools.Children.Add(Tool("SplitHere", "scissors", "S", m.SplitAtSelection, times is not null));
            if (times is null) tools.Children.Add(Ui.Text(s["RangeWithoutTime"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
            panel.Children.Add(tools);
            panel.Children.Add(Ui.Divider().Margin(0, 6));
        }
        else
        {
            panel.Children.Add(Ui.Text(s["SelectRangeHint"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap));
            panel.Children.Add(Ui.Divider().Margin(0, 6));
        }
        if (m.EditorPart is { } partId && track.Parts.FirstOrDefault(p => p.Id == partId) is { } part && built.Parts.FirstOrDefault(x => x.Part == partId).Statistics is { } ps)
        {
            panel.Children.Add(Ui.Text(s["EditorPartStats"], "label"));
            if (part is RecordingPart rp && m.Workspace.Document.Recordings.FirstOrDefault(r => r.Id == rp.Recording) is { } recording)
            {
                panel.Children.Add(Ui.Text(recording.Name, "strong").Also(t => t.TextWrapping = TextWrapping.Wrap));
                panel.Children.Add(Ui.Text(string.Join(" · ", new string?[] { recording.SourceName, recording.Device, recording.SourceFormat.ToUpperInvariant() }.Where(x => !string.IsNullOrEmpty(x))), "caption"));
            }
            panel.Children.Add(Ui.Columns("*,Auto", Ui.Text(s["StatDistance"], "muted"), Ui.Text((ps.DistanceMetres / 1000).ToString("0.0", s.Culture) + " km", "strong")));
            if (ps.Ascent is { } pu && ps.Descent is { } pd) panel.Children.Add(Ui.Columns("*,Auto", Ui.Text(s["StatAscent"], "muted"), Ui.Text($"↑ {pu.ToString("#,0", s.Culture)} m · ↓ {pd.ToString("#,0", s.Culture)} m", "strong")));
            panel.Children.Add(Ui.Text(s["ProvenanceLegend"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
            panel.Children.Add(Ui.Divider().Margin(0, 6));
        }
        panel.Children.Add(Ui.Text(s["EditorTrackStats"], "label"));
        var t = built.Total;
        var bindings = built.Bindings(s.Culture);
        void Row(string key, string? value)
        {
            if (value is null) return;
            panel.Children.Add(Ui.Columns("*,Auto", Ui.Text(s[key], "muted"), Ui.Text(value, "strong")));
        }
        Row("StatDistance", bindings.GetValueOrDefault("track.distance"));
        Row("StatMoving", bindings.GetValueOrDefault("track.moving_time"));
        Row("StatTotal", t.TotalTime is { } total ? bindings["track.total_time"] + (built.Pauses.Any(p => p.Action == PauseAction.Trim) ? " · " + s.Format("PausesTrimmed", built.Pauses.Count(p => p.Action == PauseAction.Trim)) : "") : null);
        Row("StatAscent", t.Ascent is { } up && t.Descent is { } down ? $"↑ {up.ToString("#,0", s.Culture)} m · ↓ {down.ToString("#,0", s.Culture)} m" : null);
        Row("StatHighest", t.Highest is { } high ? high.ToString("#,0", s.Culture) + " m" : null);
        Row("StatSpeed", bindings.GetValueOrDefault("track.speed"));
        panel.Children.Add(Ui.Text(s["RecordingsUnchanged"], "caption").Also(x => x.TextWrapping = TextWrapping.Wrap).Margin(0, 10, 0, 0));
        return panel;
    }
}
