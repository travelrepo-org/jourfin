using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Rendering.Maps;
using Jourfin.Tests.Geo;
using Jourfin.Tests.Media;
using Jourfin.UI;
using NodaTime;

namespace Jourfin.Tests.Desktop;

/// <summary>The track editor in the window (T08), driven by the keyboard: cut and trim, retrace, join, a long track.</summary>
public sealed class TrackEditorTests
{
    private static string Write(TestWindow t, string name, byte[] bytes)
    {
        var path = t.File(Path.Combine("Downloads", name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Gpx(IEnumerable<RecordedPoint> points, string name) => Jourfin.Geo.Recordings.GpxWriter.Write(new Jourfin.Geo.Recordings.RecordingData("gpx", name, "Forerunner 265",
        [points.Select(p => new Jourfin.Geo.Recordings.GeoSample(p.Time, p.Latitude, p.Longitude, p.Elevation)).ToList()], [], []));

    private static void Key(TestWindow t, Key key, RawInputModifiers modifiers = RawInputModifiers.None, int times = 1)
    {
        for (var i = 0; i < times; i++) t.Window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Probe.Layout();
    }

    private static async Task<TestWindow> Editing(IEnumerable<RecordedPoint> points, string name)
    {
        var t = new TestWindow();
        await t.CreateAsync();
        await t.Model.ImportRecordingsAsync([Write(t, name + ".gpx", Gpx(points, name))]);
        t.Model.Navigate("Tracks");
        Probe.Layout();
        Probe.Click(t.Window, Probe.All<Button>(t.Window).Select(Probe.Name).First(n => n?.StartsWith(name, StringComparison.Ordinal) == true && n.EndsWith("Open in the track editor", StringComparison.Ordinal))!);
        Probe.Layout();
        Assert.Equal("TrackEditor", t.Model.Page);
        return t;
    }

    [AvaloniaFact]
    public async Task WithTheKeyboardTheBusRideIsCutAndTheLunchTrimmed()
    {
        var (recording, _) = RecordingSamples.Kegon();
        using var t = await Editing(recording, "To Kegon Falls");
        var before = t.Model.EditorBuilt()!.Value.Built.Total;
        var profile = Probe.All<ProfileView>(t.Window).Single();
        profile.Focus();

        // The bus is the last three quarters of the distance: End takes the whole track, Ctrl+→ moves the start into the bus.
        Key(t, Avalonia.Input.Key.End);
        Key(t, Avalonia.Input.Key.Right, RawInputModifiers.Control, 26);
        Assert.Contains("from ", Avalonia.Automation.AutomationProperties.GetHelpText(Probe.All<ProfileView>(t.Window).Single()) ?? "", StringComparison.Ordinal);
        Key(t, Avalonia.Input.Key.C);
        var cut = t.Model.EditorBuilt()!.Value.Built.Total;
        Assert.True(cut.DistanceMetres < before.DistanceMetres * 0.5, $"{cut.DistanceMetres} of {before.DistanceMetres}");
        Assert.Single(((RecordingPart)t.Model.OpenTrack!.Parts[0]).Cuts);

        // The lunch: select around it and press P.
        profile = Probe.All<ProfileView>(t.Window).Single();
        profile.Focus();
        var points = t.Model.EditorBuilt()!.Value.Points;
        var lunch = Jourfin.Application.Recordings.TrackEditing.MetresAt(points, Instant.FromUtc(2027, 4, 5, 3, 20))!.Value / points[^1].Along;
        Key(t, Avalonia.Input.Key.End);
        Key(t, Avalonia.Input.Key.Right, RawInputModifiers.Control, (int)(lunch * 100) - 2);
        Key(t, Avalonia.Input.Key.Left, RawInputModifiers.None, 100 - (int)(lunch * 100) - 3);
        Assert.Contains("Trim only the pause", Probe.All<Button>(t.Window).Select(Probe.Name));
        Key(t, Avalonia.Input.Key.P);
        var built = t.Model.EditorBuilt()!.Value.Built;
        Assert.Equal(PauseAction.Trim, Assert.Single(built.Pauses).Action);
        Assert.Contains(Probe.Texts(t.Window), x => x.Contains("1 trimmed", StringComparison.Ordinal));

        // Both are one step each to undo.
        t.Model.Undo();
        t.Model.Undo();
        Assert.Equal(before, t.Model.EditorBuilt()!.Value.Built.Total);
    }

    [AvaloniaFact]
    public async Task WithTheKeyboardTheLateStartIsRetracedAlongTwoPhotos()
    {
        var start = Instant.FromUtc(2027, 4, 6, 6, 30);
        var points = Enumerable.Range(0, 30).Select(i => new RecordedPoint(start + Duration.FromSeconds(20 * i), 34.9690 + 0.0001 * i, 135.7745 + 0.00005 * i, 60 + i)).ToList();
        var t = new TestWindow();
        using var _ = t;
        await t.CreateAsync();
        var station = Write(t, "station.jpg", SyntheticPhoto.Jpeg(64, 48, SkiaSharp.SKColors.OrangeRed, new SyntheticPhoto.Exif(new DateTime(2027, 4, 6, 15, 10, 0), "+09:00", Latitude: 34.9671, Longitude: 135.7727)));
        var gate = Write(t, "gate.jpg", SyntheticPhoto.Jpeg(64, 48, SkiaSharp.SKColors.DarkOrange, new SyntheticPhoto.Exif(new DateTime(2027, 4, 6, 15, 20, 0), "+09:00", Latitude: 34.9680, Longitude: 135.7736)));
        t.Answers.PickedMedia.Enqueue([station, gate]);
        await t.Model.AddPhotosAsync();
        await t.Model.ImportRecordingsAsync([Write(t, "inari.gpx", Gpx(points, "Fushimi Inari Taisha"))]);
        t.Model.OpenTrackEditor(t.Model.Workspace!.Document.Tracks[0].Id);
        Probe.Layout();

        Key(t, Avalonia.Input.Key.D);
        Assert.Equal(Jourfin.Desktop.TrackTool.Draw, t.Model.EditorTool);
        var map = Probe.All<MapView>(t.Window).Single();
        Assert.True(map.Crosshair);
        foreach (var (lat, lon) in new[] { (34.96712, 135.77272), (34.96802, 135.77361) })
        {
            map = Probe.All<MapView>(t.Window).Single();
            map.Camera = new MapCamera(new Jourfin.Geo.GeoPoint(lat, lon), 17);
            map.Focus();
            Key(t, Avalonia.Input.Key.Space);
        }
        Assert.Equal(2, t.Model.DrawnPoints.Count(p => p.Media is not null));
        Key(t, Avalonia.Input.Key.Enter);
        var track = t.Model.OpenTrack!;
        Assert.IsType<DrawnPart>(track.Parts[0]);
        var built = t.Model.EditorBuilt()!.Value.Built;
        Assert.Equal(Instant.FromUtc(2027, 4, 6, 6, 10), built.Points.First().Time);
        Assert.Equal(Provenance.Manual, built.Points.First().Provenance);
        Assert.Equal(Jourfin.Desktop.TrackTool.Select, t.Model.EditorTool);
    }

    [AvaloniaFact]
    public async Task JoinedFilesOpenAsOneTrackWithTheirPartsListed()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var files = Enumerable.Range(0, 3).Select(i => Write(t, $"log-{i}.gpx", RecordingSamples.Gpx(RecordingSamples.Walk(5, RecordingSamples.Start + Duration.FromMinutes(5 * i))))).ToList();
        await t.Model.ImportRecordingsAsync(files);
        t.Model.OpenTrackEditor(Assert.Single(t.Model.Workspace!.Document.Tracks).Id);
        Probe.Layout();
        var parts = Probe.All<Button>(t.Window).Where(b => b.Classes.Contains("row") && b.Tag is Guid).ToList();
        Assert.Equal(3, parts.Count);
        Assert.Contains("PARTS", Probe.Texts(t.Window));
        var order = t.Model.OpenTrack!.Parts.Select(p => p.Id).ToList();

        // Alt+↓ on the first part moves it down, keeping the focus on it.
        Assert.True(parts[0].Focus(), "focus");
        Assert.Same(parts[0], t.Window.FocusManager!.GetFocusedElement());
        Key(t, Avalonia.Input.Key.Down, RawInputModifiers.Alt);
        Assert.Equal([order[1], order[0], order[2]], t.Model.OpenTrack!.Parts.Select(p => p.Id));
        Assert.Equal("part-" + order[0], Avalonia.Automation.AutomationProperties.GetAutomationId((Control)t.Window.FocusManager!.GetFocusedElement()!));

        // Dragging the last part onto the first puts it first.
        Control Row(Guid id) => Probe.All<Button>(t.Window).Single(b => b.Tag is Guid g && g == id);
        var from = Avalonia.VisualExtensions.TranslatePoint(Row(order[2]), new Avalonia.Point(40, 10), t.Window)!.Value;
        var to = Avalonia.VisualExtensions.TranslatePoint(Row(order[1]), new Avalonia.Point(40, 10), t.Window)!.Value;
        t.Window.MouseDown(from, MouseButton.Left);
        t.Window.MouseMove(to);
        t.Window.MouseUp(to, MouseButton.Left);
        Probe.Layout();
        Assert.Equal([order[2], order[1], order[0]], t.Model.OpenTrack!.Parts.Select(p => p.Id));
        t.Model.Undo();
        t.Model.Undo();
        Assert.Equal(order, t.Model.OpenTrack!.Parts.Select(p => p.Id));
        Key(t, Avalonia.Input.Key.Escape);
        Probe.Click(t.Window, "Back to the tracks");
        Assert.Equal("Tracks", t.Model.Page);
    }

    [AvaloniaFact]
    public async Task ATrackWithTwentyThousandPointsStaysResponsiveWhileARangeMoves()
    {
        var start = Instant.FromUtc(2027, 4, 5, 0, 0);
        var points = Enumerable.Range(0, 20_000).Select(i => new RecordedPoint(start + Duration.FromSeconds(i), 36.70 + 0.00001 * i, 139.45 + 0.000005 * Math.Sin(i / 50.0), 1200 + 50 * Math.Sin(i / 900.0)));
        using var t = await Editing(points, "Long day near Nikko");
        var profile = Probe.All<ProfileView>(t.Window).Single();
        profile.Focus();
        Key(t, Avalonia.Input.Key.End);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
        {
            Key(t, Avalonia.Input.Key.Left);
            using (t.Window.CaptureRenderedFrame()) { }
        }
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"ten steps took {watch.Elapsed}");
    }

    [AvaloniaFact]
    public async Task InGermanTheEditorFitsLongNames()
    {
        var walk = Enumerable.Range(0, 40).Select(i => new RecordedPoint(Instant.FromUtc(2027, 4, 7, 0, 0) + Duration.FromSeconds(30 * i), 35.0170 + 0.0001 * i, 135.6713, 70 + i * 0.2)).ToList();
        var t = new TestWindow();
        t.Model.SetSetting("language", "de");
        using var _ = t;
        await t.CreateAsync();
        await t.Model.ImportRecordingsAsync([Write(t, "bamboo.gpx", Gpx(walk, "Arashiyama Bamboo Grove"))]);
        t.Model.OpenTrackEditor(t.Model.Workspace!.Document.Tracks[0].Id);
        Probe.Layout();
        var texts = Probe.Texts(t.Window).ToList();
        foreach (var text in new[] { "TEILE", "FILTER", "PROFIL", "Arashiyama Bamboo Grove", "Teil hinzufügen" }) Assert.Contains(texts, x => x.Contains(text, StringComparison.Ordinal));
        Assert.Contains("Zeichnen", Probe.All<Control>(t.Window).Select(c => c is Button b ? Probe.Name(b) ?? "" : "").Concat(texts));
    }

    [AvaloniaFact]
    public async Task APhotoLeadsToTheTrackAroundItAndATripItemToItsTrack()
    {
        var start = Instant.FromUtc(2027, 4, 6, 6, 30);
        var points = Enumerable.Range(0, 60).Select(i => new RecordedPoint(start + Duration.FromSeconds(20 * i), 34.9690 + 0.0001 * i, 135.7745 + 0.00005 * i, 60 + i)).ToList();
        using var t = new TestWindow();
        await t.CreateAsync();
        var photo = Write(t, "torii.jpg", SyntheticPhoto.Jpeg(64, 48, SkiaSharp.SKColors.OrangeRed, new SyntheticPhoto.Exif(new DateTime(2027, 4, 6, 15, 40, 0), "+09:00", Latitude: 34.9720, Longitude: 135.7760)));
        t.Answers.PickedMedia.Enqueue([photo]);
        await t.Model.AddPhotosAsync();
        await t.Model.ImportRecordingsAsync([Write(t, "inari.gpx", Gpx(points, "Fushimi Inari Taisha"))]);
        var media = Assert.Single(t.Model.Workspace!.Document.Library);
        t.Model.Select(new Jourfin.Desktop.Selection("media", media.Id.Value));
        Probe.Layout();
        Probe.Click(t.Window, "Show on the track “Fushimi Inari Taisha”");
        Probe.Layout();
        Assert.Equal("TrackEditor", t.Model.Page);
        var range = t.Model.EditorRange!.Value;
        Assert.InRange(range.Length, 300, 401);
        Assert.Contains("SELECTED RANGE", Probe.Texts(t.Window));

        // A track made for a schedule item opens from it.
        var item = Guid.CreateVersion7();
        var track = new Track { Id = Id<Track>.New(), Name = "Hike to Kegon Falls", Kind = "hike", Source = new TrackSource("trip-item", Item: item) };
        Assert.True(t.Model.Run(new Jourfin.Core.Commands.CreateTrack(track)));
        t.Model.OpenTrackOfItem(item);
        Assert.Equal(track.Id, t.Model.EditorTrack);
    }

    [AvaloniaFact]
    public async Task InANarrowWindowTheEditorShowsTheSidebarAsIconsWithNames()
    {
        var walk = Enumerable.Range(0, 40).Select(i => new RecordedPoint(Instant.FromUtc(2027, 4, 7, 0, 0) + Duration.FromSeconds(30 * i), 35.0170 + 0.0001 * i, 135.6713, 70)).ToList();
        using var t = new TestWindow();
        t.Window.Width = 1200;
        await t.CreateAsync();
        await t.Model.ImportRecordingsAsync([Write(t, "bamboo.gpx", Gpx(walk, "Arashiyama Bamboo Grove"))]);
        t.Model.Navigate("Tracks");
        Probe.Layout();
        t.Model.OpenTrackEditor(t.Model.Workspace!.Document.Tracks[0].Id);
        Probe.Layout();
        Assert.True(t.Window.CompactSidebar);
        var names = Probe.All<Button>(t.Window).Select(Probe.Name).ToList();
        foreach (var page in new[] { "Trips", "Photos", "Tracks", "Storyboard", "Settings" }) Assert.Contains(page, names);
        Assert.Equal(60, ((Border)t.Window.FindControl<Border>("Sidebar")!).Width);
        t.Window.Width = 1700;
        Probe.Layout();
        Assert.False(t.Window.CompactSidebar);
    }

    [AvaloniaFact]
    public async Task TwoClicksOnTheMapSelectAStretchAndThePhotosShownBecomeAPart()
    {
        var start = Instant.FromUtc(2027, 4, 6, 6, 30);
        var points = Enumerable.Range(0, 60).Select(i => new RecordedPoint(start + Duration.FromSeconds(20 * i), 34.9690 + 0.0001 * i, 135.7745 + 0.00005 * i, 60 + i)).ToList();
        using var t = new TestWindow();
        await t.CreateAsync();
        var photos = new[] { (15, 0, 34.9671, 135.7727), (15, 10, 34.9680, 135.7736) }
            .Select((p, i) => Write(t, $"gate-{i}.jpg", SyntheticPhoto.Jpeg(64, 48, SkiaSharp.SKColors.OrangeRed, new SyntheticPhoto.Exif(new DateTime(2027, 4, 6, p.Item1, p.Item2, 0), "+09:00", Model: "X100V", Latitude: p.Item3, Longitude: p.Item4)))).ToList();
        t.Answers.PickedMedia.Enqueue(photos);
        await t.Model.AddPhotosAsync();
        await t.Model.ImportRecordingsAsync([Write(t, "inari.gpx", Gpx(points, "Fushimi Inari Taisha"))]);
        t.Model.OpenTrackEditor(t.Model.Workspace!.Document.Tracks[0].Id);
        Probe.Layout();

        var mpp = Jourfin.Application.Recordings.TrackEditing.MetresPerPixel(17, 34.97);
        t.Model.MapClicked(new MapClick(new Jourfin.Geo.GeoPoint(points[10].Latitude, points[10].Longitude), mpp, false));
        t.Model.MapClicked(new MapClick(new Jourfin.Geo.GeoPoint(points[40].Latitude, points[40].Longitude), mpp, false));
        Probe.Layout();
        var range = t.Model.EditorRange!.Value;
        Assert.InRange(range.Length, 300, 450);
        Assert.Contains("SELECTED RANGE", Probe.Texts(t.Window));

        // The photos of one camera, as the map shows them, become a way along them.
        t.Model.EditorPhotos = "camera:X100V";
        t.Model.AddPhotosPart();
        var part = Assert.IsType<PhotosPart>(t.Model.OpenTrack!.Parts[^1]);
        Assert.Equal("X100V", part.Select.Camera);
    }
}
