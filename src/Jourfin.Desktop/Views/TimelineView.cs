using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Application.Timeline;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Timeline;
using Jourfin.Rendering.Maps;
using Jourfin.UI;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>
/// The Timeline (JOURFIN_UX §3, mockups Timeline and Free) and the Map page (T09): days with the plan, the tracks and the
/// photos; a day's map by provenance; the cameras and their clocks; photos without a position, placed by hand.
/// </summary>
public static class TimelineView
{
    private const double DayWidth = 92;

    /// <summary>The Timeline page.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        if (!m.HasTimes) return Calm(w);
        var days = m.TimelineDays();
        if (m.TimelineMode == "Cameras") return Ui.Scroll(Cameras(w), 24);
        var selected = days.FirstOrDefault(d => d.Date == m.TimelineDate) ?? days.FirstOrDefault(d => d.Photos.Count > 0) ?? days.FirstOrDefault();
        var strip = Strip(w, days, selected);
        Control below = m.TimelineMode == "Whole" ? WholeMap(w) : selected is null ? new Border() : Day(w, selected);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        grid.Children.Add(strip);
        grid.Children.Add(below.Also(x => Grid.SetRow(x, 1)));
        return grid;
    }

    /// <summary>Without times: one calm page that says what the Timeline would do and three ways there, none required.</summary>
    private static Control Calm(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var writable = !m.Workspace!.ReadOnly;
        var trip = Ui.Button(s["LinkTrip"], "map-pin", "compact").Also(b => { b.IsEnabled = writable; b.Click += async (_, _) => await m.LinkTripAsync(); });
        var tracks = Ui.Button(s["AddRecordings"], "route", "compact").Also(b => { b.IsEnabled = writable; b.Click += async (_, _) => await m.AddRecordingsAsync(); });
        var dates = Ui.Button(s["TimelineSetChapterDates"], "calendar", "compact").Also(b => b.Click += (_, _) => m.Navigate("Storyboard"));
        return Ui.EmptyState("chart-gantt", s["TimelineEmptyTitle"], s["TimelineEmptyBody"], trip, tracks, dates);
    }

    // ---- the strip of days ----

    private static Control Strip(MainWindow w, IReadOnlyList<TimelineDay> days, TimelineDay? selected)
    {
        var m = w.Model;
        var s = m.Strings;
        var labels = Ui.V(0,
            new Border { Height = 30 },
            Lane(s["LanePlan"]), Lane(s["LaneTracks"]), Lane(s["LanePhotos"]));
        labels.Width = 74;
        var columns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var most = Math.Max(1, days.Max(d => d.Photos.Count));
        foreach (var day in days)
        {
            var header = Ui.Text(day.Date.ToString("ddd d", s.Culture), "strong").Also(t => t.HorizontalAlignment = HorizontalAlignment.Center);
            var plan = new Border
            {
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Child = day.Items.Count == 0 ? null : Ui.Text(day.Items.Count.ToString(s.Culture), "caption").Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
            }.Res(Border.BackgroundProperty, day.Items.Count == 0 ? "Bg.Subtle" : "Accent.Soft");
            var tracks = new Canvas { Height = 18, Width = DayWidth - 8 };
            // Nothing recorded is a dotted line; recorded stretches are solid bars, so the lane does not rely on colour.
            tracks.Children.Add(new Line { StartPoint = new Point(0, 9), EndPoint = new Point(DayWidth - 8, 9), StrokeThickness = 1, StrokeDashArray = [2, 3] }.Res(Shape.StrokeProperty, "Text.Subtle"));
            foreach (var (from, to) in day.Coverage)
            {
                var bar = new Rectangle { Width = Math.Max(3, (to - from) * (DayWidth - 8)), Height = 8, RadiusX = 2, RadiusY = 2 }.Res(Shape.FillProperty, "Accent");
                Canvas.SetLeft(bar, from * (DayWidth - 8));
                Canvas.SetTop(bar, 5);
                tracks.Children.Add(bar);
            }
            var density = new Border { Height = 4 + 14.0 * day.Photos.Count / most, Width = DayWidth - 30, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(2) }
                .Res(Border.BackgroundProperty, day.Photos.Count == 0 ? "Bg.Subtle" : "Accent");
            var photos = Ui.Columns("*,Auto", new Border { Height = 18, Child = density }, Ui.Text(day.Photos.Count.ToString(s.Culture), "caption").Margin(4, 0, 0, 0));
            var column = Ui.V(4, header.Margin(0, 0, 0, 6), plan, tracks, photos);
            var button = new Button { Content = column, Width = DayWidth, Padding = new Thickness(4, 6), Tag = day.Date }.Classed("day");
            if (day == selected && m.TimelineMode == "Days")
            {
                // The chosen day is framed and filled, and screen readers hear it as selected.
                button.Classes.Add("selected");
                button.Res(Button.BackgroundProperty, "Accent.Soft").Res(Button.BorderBrushProperty, "Accent");
                button.BorderThickness = new Thickness(1.5);
                AutomationProperties.SetItemStatus(button, s["Selected"]);
            }
            var described = s.Format("DayDescribed", day.Date.ToString("D", s.Culture), day.Items.Count, day.Photos.Count, day.Unplaced.Count(),
                day.Coverage.Count == 0 ? s["DayNoTracks"] : s["DayTracks"]);
            AutomationProperties.SetName(button, described);
            AutomationProperties.SetAutomationId(button, "day-" + day.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            var date = day.Date;
            button.Click += (_, _) => { m.TimelineDate = date; m.TimelineMode = "Days"; m.Refresh(); };
            columns.Children.Add(button);
        }
        var scroller = new ScrollViewer { Content = columns, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var legend = Ui.Text(s["TimelineLegend"], "caption").Margin(0, 6, 0, 0);
        return new Border
        {
            Child = Ui.V(0, Ui.Columns("Auto,*", labels, scroller), legend),
            Padding = new Thickness(20, 12, 20, 10),
            BorderThickness = new Thickness(0, 0, 0, 1),
        }.Res(Border.BorderBrushProperty, "Line");

        static Control Lane(string text) => new Border { Height = 22, Child = Ui.Text(text, "caption").Also(t => t.VerticalAlignment = VerticalAlignment.Center) };
    }

    // ---- a day ----

    private static Control Day(MainWindow w, TimelineDay day)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var path = m.TripPath();
        var lines = DayLines(m, day).ToList();
        var markers = Markers(m, day.Photos);
        var all = lines.SelectMany(l => l.Points).Concat(day.Photos.Where(p => p.Position is not null).Select(p => new GeoPoint(p.Position!.Latitude, p.Position.Longitude))).ToList();
        var map = new MapView { Language = s.Language, Lines = lines, Markers = markers, Content = Jourfin.Geo.GeoBounds.Of(all), StyleId = m.MapBackground, Tiles = m.EditorTiles };
        AutomationProperties.SetName(map, s.Format("DayMap", day.Date.ToString("D", s.Culture)));
        AutomationProperties.SetHelpText(map, s["MapKeys"]);
        var background = PageViews.BackgroundMenu(w).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(12); });
        var mapArea = new Grid { Children = { map, background } };

        var placed = day.Photos.Count(p => p.Position is not null);
        var km = DayKm(m, day);
        var title = day.Date.ToString("ddd d MMM", s.Culture) + (day.Place is { } place ? " · " + place : "");
        var facts = new List<string> { s.Format("DayPhotos", day.Photos.Count, placed, day.Photos.Count - placed) };
        if (km > 0.05) facts.Add(km.ToString("0.0", s.Culture) + " km");
        var header = Ui.V(2, Ui.Text(title, "title"), Ui.Text(string.Join(" · ", facts), "muted"));

        var side = Ui.V(10, header, Ui.Divider());
        side.Children.Add(Ui.Text(s["CamerasAndClocks"], "label"));
        foreach (var camera in Fusion.Cameras(d).Where(c => day.Photos.Any(p => p.Camera == c.Camera)))
        {
            side.Children.Add(Ui.Columns("*,Auto", Ui.V(0, Ui.Line(camera.Camera, "strong"), Ui.Text(m.ClockBasisText(camera), "caption").Also(t => t.TextWrapping = TextWrapping.Wrap)),
                Ui.Text(camera.Clock is { } c ? m.OffsetText(c.Offset) : "—", "strong").Also(t => t.VerticalAlignment = VerticalAlignment.Top)));
        }
        var unplaced = day.Unplaced.ToList();
        side.Children.Add(Ui.Divider());
        side.Children.Add(Ui.Text(s.Format("WithoutPositionToday", unplaced.Count), "label"));
        if (unplaced.Count > 0)
        {
            side.Children.Add(Ui.Text(s["WithoutPositionHint"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
            side.Children.Add(Tray(w, unplaced, map));
            side.Children.Add(PlaceMenu(w, unplaced.Select(p => p.Id).ToList(), day));
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,340") };
        grid.Children.Add(mapArea);
        grid.Children.Add(new ScrollViewer { Content = side.Margin(16, 14, 20, 16) }.Also(x => Grid.SetColumn(x, 1)));
        return grid;
    }

    /// <summary>The path of a day by provenance: track points of that day, journeys within it.</summary>
    private static IEnumerable<MapLine> DayLines(ShellModel m, TimelineDay day)
    {
        foreach (var track in m.Workspace!.Document.Tracks.Select(m.Built))
        {
            foreach (var section in track.Sections)
            {
                var inside = section.Where(p => p.Time is { } t && t >= day.Start && t < day.End).ToValueList();
                foreach (var line in TrackEditorView.ByProvenance(inside)) yield return line;
            }
        }
        foreach (var trip in m.Workspace.Document.TripSnapshots)
        {
            var places = trip.Places.Where(p => p.Latitude is not null).ToDictionary(p => p.Id);
            foreach (var leg in trip.Legs.Where(l => l.Start < day.End && l.End > day.Start))
            {
                if (!places.TryGetValue(leg.From, out var a) || !places.TryGetValue(leg.To, out var b)) continue;
                var from = new GeoPoint(a.Latitude!.Value, a.Longitude!.Value);
                var to = new GeoPoint(b.Latitude!.Value, b.Longitude!.Value);
                yield return new MapLine(leg.Kind == "flight" ? Geodesy.GreatCircle(from, to, 64) : [from, to], MapLineKind.Leg);
            }
        }
    }

    private static double DayKm(ShellModel m, TimelineDay day)
    {
        var km = 0.0;
        foreach (var section in m.Workspace!.Document.Tracks.Select(m.Built).SelectMany(t => t.Sections))
        {
            var inside = section.Where(p => p.Time is { } t && t >= day.Start && t < day.End && p.Provenance == Provenance.Measured).ToList();
            for (var i = 1; i < inside.Count; i++) km += Geodesy.DistanceKm(new GeoPoint(inside[i - 1].Latitude, inside[i - 1].Longitude), new GeoPoint(inside[i].Latitude, inside[i].Longitude));
        }
        return km;
    }

    /// <summary>
    /// Photo markers: thumbnails while they are few, an open ring when the place is not measured. A photo placed on a
    /// journey's arc is not drawn by default (GEO.md §6): it would only stand on the line.
    /// </summary>
    internal static List<MapMarker> Markers(ShellModel m, IReadOnlyList<MediaItem> photos)
    {
        var shown = photos.Where(p => p.Position is { } pos && !(pos.Provenance == Provenance.Inferred && pos.AccuracyMetres >= 1000)).ToList();
        var thumbnails = shown.Count <= 80;
        return [.. shown.Select(p => new MapMarker(new GeoPoint(p.Position!.Latitude, p.Position.Longitude), p.Position.Provenance != Provenance.Measured && p.Position.Provenance != Provenance.Manual, thumbnails ? m.MapThumbnail(p) : null))];
    }

    // ---- placing by hand ----

    /// <summary>
    /// Photos to place: drag one onto the map, or choose some (Space or a click) and place them at the map's crosshair with
    /// the button below, so the keyboard alone does it too.
    /// </summary>
    internal static Control Tray(MainWindow w, IReadOnlyList<MediaItem> photos, MapView map)
    {
        var m = w.Model;
        var s = m.Strings;
        var flow = Ui.Flow(6);
        foreach (var photo in photos.Take(60))
        {
            var id = photo.Id;
            var chosen = m.TrayChosen.Contains(id);
            var image = new Image { Source = m.Thumbnail(photo), Width = 64, Height = 48, Stretch = Stretch.UniformToFill };
            var button = new Avalonia.Controls.Primitives.ToggleButton { Content = image, Padding = new Thickness(2), IsChecked = chosen }.Classed("thumb");
            AutomationProperties.SetName(button, PhotosView.Describe(m, photo));
            AutomationProperties.SetAutomationId(button, "tray-" + id.Value);
            ToolTip.SetTip(button, photo.Name + (photo.Taken?.Instant is { } t ? " · " + t.InZone(m.ZoneOf(t.InUtc().Date)).ToString("HH:mm", s.Culture) : ""));
            button.IsCheckedChanged += (_, _) =>
            {
                if (button.IsChecked == true && !m.TrayChosen.Contains(id)) m.TrayChosen.Add(id);
                if (button.IsChecked != true) m.TrayChosen.Remove(id);
                map.Crosshair = m.TrayChosen.Count > 0;
            };
            Point? pressed = null;
            button.AddHandler(InputElement.PointerPressedEvent, (_, e) => pressed = e.GetPosition(map), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            button.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
            {
                var at = e.GetPosition(map);
                if (pressed is not { } from || Math.Abs(at.X - from.X) + Math.Abs(at.Y - from.Y) < 8) return;
                pressed = null;
                // Dropped on the map: this photo, or all chosen ones with it, go where it was dropped.
                if (at.X < 0 || at.Y < 0 || at.X > map.Bounds.Width || at.Y > map.Bounds.Height || map.GeoAt(at) is not { } geo) return;
                var media = m.TrayChosen.Contains(id) ? [.. m.TrayChosen] : new List<Id<MediaItem>> { id };
                m.PlaceMediaAt(media, geo);
                e.Handled = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            flow.Children.Add(button);
        }
        map.Crosshair = m.TrayChosen.Count > 0;
        var place = Ui.Button(s["PlaceAtCrosshair"], "crosshair", "compact");
        place.IsEnabled = !m.Workspace!.ReadOnly;
        place.Click += (_, _) =>
        {
            if (m.TrayChosen.Count == 0) m.Interaction.Toast(s["ChoosePhotosFirst"]);
            else if (map.Centre is { } centre) m.PlaceMediaAt([.. m.TrayChosen], centre);
        };
        return Ui.V(6, flow, place);
    }

    /// <summary>"Choose a place": the day's scheduled places and the night's stay.</summary>
    private static Control PlaceMenu(MainWindow w, IReadOnlyList<Id<MediaItem>> photos, TimelineDay day)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var places = d.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var candidates = day.Items.Select(i => i.Place).OfType<Guid>()
            .Concat(d.TripSnapshots.SelectMany(t => t.Stays).Where(st => st.Nights.Contains(day.Date) || st.Nights.Contains(day.Date.PlusDays(-1))).Select(st => st.Place))
            .Distinct().Where(places.ContainsKey).Select(id => places[id]).ToList();
        var button = Ui.Button(s["ChooseAPlace"], "map-pin", "compact");
        button.IsEnabled = candidates.Count > 0 && !m.Workspace.ReadOnly;
        var menu = new MenuFlyout();
        foreach (var place in candidates)
        {
            var target = place;
            menu.Items.Add(new MenuItem { Header = place.Name }.Also(x => x.Click += (_, _) => m.PlaceMediaAtPlace(m.TrayChosen.Count > 0 ? [.. m.TrayChosen] : photos, target)));
        }
        button.Flyout = menu;
        return button;
    }

    // ---- cameras ----

    private static Control Cameras(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var list = Ui.V(10);
        list.MaxWidth = 860;
        list.HorizontalAlignment = HorizontalAlignment.Left;
        var cameras = Fusion.Cameras(d);
        if (cameras.Count == 0) list.Children.Add(Ui.Text(s["NoCameras"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap));
        foreach (var camera in cameras)
        {
            var photos = d.Library.Where(p => p.Camera == camera.Camera && p.Taken?.Wall is not null).OrderBy(p => p.Taken!.Wall).ToList();
            var span = photos.Where(p => p.Taken!.Instant is not null).Select(p => p.Taken!.Instant!.Value).ToList();
            var facts = new List<string> { camera.Photos == 1 ? s["OnePhoto"] : s.Format("CameraPhotos", camera.Photos) };
            if (span.Count > 0) facts.Add(span.Min().InZone(m.HistoryZone()).ToString("d MMM", s.Culture) + "–" + span.Max().InZone(m.HistoryZone()).ToString("d MMM", s.Culture));
            facts.Add(camera.WithGps == 0 ? s["CameraNoGps"] : s.Format("CameraWithGps", camera.WithGps));
            var clock = camera.Clock;
            var explain = clock switch
            {
                null when camera.WithOffset == camera.Photos => s["ExplainOwnOffsets"],
                null => s["ExplainUnknown"],
                { Basis: ClockBasis.Assumed } => s.Format("ExplainAssumed", clock.Zone ?? "UTC"),
                { Basis: ClockBasis.Calibrated } => s["ExplainCalibrated"],
                _ => s["ExplainManual"],
            };
            var actions = Ui.Flow(6);
            var writable = !m.Workspace.ReadOnly;
            var set = Ui.Button(s["SetTheOffset"], "clock", "compact").Also(b => { b.IsEnabled = writable; b.Click += async (_, _) => await m.SetCameraOffsetAsync(camera.Camera); });
            actions.Children.Add(set);
            var anchor = Ui.Button(s["AnchorAPhoto"], "pin", "compact");
            anchor.IsEnabled = writable;
            var anchorMenu = new MenuFlyout();
            foreach (var photo in photos.Take(40))
            {
                var id = photo.Id;
                var when = photo.Taken!.Instant is { } t ? t.InZone(m.ZoneOf(t.InUtc().Date)).ToString("ddd d MMM HH:mm", s.Culture) : photo.Taken.Wall!.Value.ToString("ddd d MMM HH:mm", s.Culture);
                var item = new MenuItem { Header = photo.Name + " · " + when };
                item.Items.Add(new MenuItem { Header = s["AnchorAtTime"] }.Also(x => x.Click += async (_, _) => await m.AnchorPhotoAsync(id)));
                foreach (var visit in d.TripSnapshots.SelectMany(tr => tr.Items).Where(i => i.Start is not null && photo.Taken.Instant is { } pt && Math.Abs((i.Start.Value - pt).TotalHours) < 12).Take(12))
                {
                    var itemId = visit.Id;
                    item.Items.Add(new MenuItem { Header = s.Format("AnchorDuring", visit.Title) }.Also(x => x.Click += (_, _) => m.AnchorPhotoToItem(id, itemId)));
                }
                if (clock?.Anchors.Any(a => a.Media == id) == true) item.Items.Add(new MenuItem { Header = s["RemoveAnchor"] }.Also(x => x.Click += (_, _) => m.RemoveAnchor(id)));
                anchorMenu.Items.Add(item);
            }
            anchor.Flyout = anchorMenu;
            actions.Children.Add(anchor);
            if (clock?.Basis == ClockBasis.Manual)
            {
                actions.Children.Add(Ui.Button(s["BackToAutomatic"], "rotate-ccw", "ghost", "compact").Also(b => { b.IsEnabled = writable; b.Click += (_, _) => m.AutomaticClock(camera.Camera); }));
            }
            var offset = clock is null ? "—" : m.OffsetText(clock.Offset) + (clock.Zone is { } z ? " · " + z : "");
            // The basis is said in words and with an icon, never by colour alone.
            var (icon, tone) = clock?.Basis switch
            {
                ClockBasis.Calibrated => ("circle-check", "Success"),
                ClockBasis.Manual => ("pencil", "Info"),
                ClockBasis.Assumed => ("triangle-alert", "Warning"),
                _ => ("clock", "Text.Subtle"),
            };
            var body = Ui.V(4,
                Ui.Columns("*,Auto", Ui.Line(camera.Camera, "title"), Ui.Text(offset, "title")),
                Ui.Text(string.Join(" · ", facts), "muted"),
                Ui.H(6, Ui.Icon(icon, 14, tone), Ui.Text(m.ClockBasisText(camera), "caption")),
                Ui.Text(explain, "caption").Also(t => t.TextWrapping = TextWrapping.Wrap),
                actions.Margin(0, 6, 0, 0));
            var card = Ui.Card(Ui.Columns("Auto,*", Ui.Icon("camera", 20, "Accent"), body.Margin(12, 0, 0, 0)), 14);
            AutomationProperties.SetName(card, camera.Camera + ", " + offset + ", " + m.ClockBasisText(camera));
            list.Children.Add(card);
        }
        list.Children.Add(Ui.Text(s["ClocksSuggestion"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
        return list;
    }

    // ---- the whole trip ----

    /// <summary>The whole trip on one map: tracks and journeys by provenance, photos as markers.</summary>
    internal static MapView WholeMapView(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var lines = m.TripPath().Lines().Select(l => new MapLine(l.Points, l.Provenance switch
        {
            Provenance.Interpolated => MapLineKind.Interpolated,
            Provenance.Inferred => MapLineKind.Leg,
            Provenance.Manual => MapLineKind.Manual,
            _ => MapLineKind.Measured,
        })).ToList();
        var markers = Markers(m, d.Library);
        var all = lines.SelectMany(l => l.Points).Concat(markers.Select(x => x.At)).ToList();
        var map = new MapView { Language = s.Language, Lines = lines, Markers = markers, Content = Jourfin.Geo.GeoBounds.Of(all), StyleId = m.MapBackground, Tiles = m.EditorTiles };
        AutomationProperties.SetName(map, s["Map"]);
        AutomationProperties.SetHelpText(map, s["MapKeys"]);
        AutomationProperties.SetAutomationId(map, "whole-map");
        if (m.MapCamera is { } camera) map.Camera = camera;
        map.CameraChanged += (_, _) => m.MapCamera = map.Camera;
        return map;
    }

    private static Control WholeMap(MainWindow w)
    {
        var background = PageViews.BackgroundMenu(w).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(12); });
        return new Grid { Children = { WholeMapView(w), background } };
    }

    /// <summary>
    /// The Map page: the whole trip, the style switch, and below the photos without a position, to drag onto the map or
    /// place at the crosshair. Without anything to show it says so in one line and shows the world.
    /// </summary>
    public static Control MapPage(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var map = WholeMapView(w);
        var background = PageViews.BackgroundMenu(w).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(12); });
        var area = new Grid { Children = { map, background } };
        if (map.Content is null)
        {
            area.Children.Add(new Border
            {
                Child = Ui.EmptyState("map", s["MapEmptyTitle"], s["MapEmptyBody"]).Also(e => e.Margin = new Thickness(24, 16)),
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(24),
                MaxWidth = 520,
            }.Res(Border.BackgroundProperty, "Bg.Surface").Res(Border.BorderBrushProperty, "Line"));
        }
        var unplaced = d.Library.Where(x => x.Position is null && x.Kind != MediaKind.Audio).OrderBy(x => x.Taken?.Instant ?? Instant.MaxValue).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        if (unplaced.Count == 0) return area;
        var tray = new Border
        {
            Child = Ui.V(6, Ui.Columns("*,Auto", Ui.Text(s.Format("WithoutPosition", unplaced.Count), "label"), Ui.Text(s["WithoutPositionHint"], "caption")), Tray(w, unplaced, map)),
            Padding = new Thickness(20, 10, 20, 12),
            BorderThickness = new Thickness(0, 1, 0, 0),
        }.Res(Border.BorderBrushProperty, "Line");
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        grid.Children.Add(area);
        grid.Children.Add(new ScrollViewer { Content = tray, MaxHeight = 220 }.Also(x => Grid.SetRow(x, 1)));
        return grid;
    }
}
