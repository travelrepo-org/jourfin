using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Rendering.Maps;
using Jourfin.Tests.Media;
using Jourfin.UI;
using NodaTime;

namespace Jourfin.Tests.Desktop;

/// <summary>The Timeline and the Map page in the window (T09).</summary>
public sealed class TimelineTests
{
    private static readonly Guid Kiyomizu = new("0195f36c-4d2c-7000-8000-000000009001");

    private static async Task<TestWindow> WithTrip(params (int Day, int Hour, double? Lat, double? Lon)[] photos)
    {
        var t = new TestWindow();
        await t.CreateAsync();
        var link = new TripLink { Id = Id<TripLink>.New(), Path = "/trips/Spring in Japan" };
        var place = new TripPlace(Kiyomizu, "Kiyomizu-dera", "清水寺", 34.9949, 135.7850, "Asia/Tokyo");
        var visit = new TripItem(Guid.CreateVersion7(), "Kiyomizu-dera", "sight", "sight", "exact", Instant.FromUtc(2027, 4, 4, 1, 0), Instant.FromUtc(2027, 4, 4, 3, 0),
            "Asia/Tokyo", new LocalDate(2027, 4, 4), Kiyomizu, [], [], null);
        Assert.True(t.Model.Run(new AddTripLink(link)));
        Assert.True(t.Model.Run(new SetTripSnapshot(link.Id, new TripSnapshot
        {
            Id = link.Id,
            Title = "Spring in Japan",
            Start = new LocalDate(2027, 4, 2),
            End = new LocalDate(2027, 4, 6),
            Zone = "Asia/Tokyo",
            Places = [place],
            Days = [new TripDay(new LocalDate(2027, 4, 4), [visit])],
        })));
        var files = photos.Select((p, i) =>
        {
            var path = t.File(Path.Combine("Camera", $"DSC0{i + 1:000}.JPG"));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, SyntheticPhoto.Jpeg(64, 48, SkiaSharp.SKColors.SteelBlue, new SyntheticPhoto.Exif(new DateTime(2027, 4, p.Day, p.Hour, 0, 0), Make: "SONY", Model: "ILCE-7M4", Latitude: p.Lat, Longitude: p.Lon)));
            return path;
        }).ToList();
        t.Answers.PickedMedia.Enqueue(files);
        await t.Model.AddPhotosAsync();
        return t;
    }

    [AvaloniaFact]
    public async Task TheDaysShowThePlanAndPhotosAndACameraOnHomeTimeIsSetByHand()
    {
        using var t = await WithTrip((4, 11, null, null), (4, 12, null, null), (5, 9, 35.0116, 135.7681));
        t.Model.Navigate("Timeline");
        Probe.Layout();
        var names = Probe.All<Button>(t.Window).Select(Probe.Name).OfType<string>().ToList();
        // Five days of the trip, each said in words for screen readers.
        Assert.Equal(5, names.Count(n => n.Contains(" planned, ", StringComparison.Ordinal)));
        Probe.Click(t.Window, names.First(n => n.Contains(" planned, ", StringComparison.Ordinal) && n.Contains("4", StringComparison.Ordinal) && n.Contains("April", StringComparison.Ordinal) && n.Contains("2027:", StringComparison.Ordinal) && n.Contains(" 1 planned", StringComparison.Ordinal)));
        Probe.Layout();
        var texts = Probe.Texts(t.Window).ToList();
        Assert.Contains("Sun 4 Apr · Kiyomizu-dera", texts);
        Assert.Contains(texts, x => x.StartsWith("2 photos · 2 placed", StringComparison.Ordinal));
        // Without GPS and tracks the camera is assumed on Tokyo time, and both photos stand at the scheduled temple.
        Assert.Contains("Assumed Asia/Tokyo · not calibrated", texts);
        var photos = t.Model.Workspace!.Document.Library.Where(m => m.Taken!.Wall!.Value.Day == 4).ToList();
        Assert.All(photos, p => Assert.Equal(Kiyomizu, p.Position!.From));

        // The camera stayed on German summer time: seven hours to add. The photos move to the evening.
        t.Model.TimelineMode = "Cameras";
        t.Model.Refresh();
        Probe.Layout();
        t.Answers.Answers.Enqueue("+7:00");
        Probe.Click(t.Window, "Set the offset…");
        Probe.Layout();
        Assert.Contains(Probe.Texts(t.Window), x => x.StartsWith("+7 h", StringComparison.Ordinal));
        Assert.Equal(Instant.FromUtc(2027, 4, 4, 9, 0), t.Model.Workspace.Document.Library.First(m => m.Taken!.Wall!.Value.Hour == 11).Taken!.Instant);
        Probe.Click(t.Window, "Back to automatic");
        Assert.Equal(ClockBasis.Assumed, Assert.Single(t.Model.Workspace.Document.Clocks).Basis);
    }

    [AvaloniaFact]
    public async Task OnTheMapPhotosWithoutAPositionArePlacedAtTheCrosshairWithTheKeyboard()
    {
        // The 2nd of April has no plan and no tracks: the photo has nowhere to go.
        using var t = await WithTrip((2, 15, null, null), (5, 9, 35.0116, 135.7681));
        t.Model.Navigate("Map");
        Probe.Layout();
        Assert.Contains("WITHOUT A POSITION (1)", Probe.Texts(t.Window));
        var map = Probe.All<MapView>(t.Window).Single();
        map.Camera = new MapCamera(new Jourfin.Geo.GeoPoint(35.0050, 135.7710), 15);
        var tray = Probe.All<Avalonia.Controls.Primitives.ToggleButton>(t.Window).Single(b => b.Classes.Contains("thumb"));
        tray.Focus();
        t.Window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        t.Window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Probe.Layout();
        Assert.Single(t.Model.TrayChosen);
        Assert.True(Probe.All<MapView>(t.Window).Single().Crosshair);
        Probe.Click(t.Window, "Place at the crosshair");
        Probe.Layout();
        var placed = t.Model.Workspace!.Document.Library.Single(m => m.Taken!.Wall!.Value.Day == 2).Position!;
        Assert.Equal(Provenance.Manual, placed.Provenance);
        Assert.True(Math.Abs(placed.Latitude - 35.005) < 0.001, placed.ToString());
        Assert.DoesNotContain("WITHOUT A POSITION (1)", Probe.Texts(t.Window));
        t.Model.Undo();
        Assert.Null(t.Model.Workspace.Document.Library.Single(m => m.Taken!.Wall!.Value.Day == 2).Position);
    }

    [AvaloniaFact]
    public async Task APhotoDraggedOntoTheMapIsPlacedThere()
    {
        using var t = await WithTrip((2, 15, null, null));
        t.Model.Navigate("Map");
        Probe.Layout();
        var map = Probe.All<MapView>(t.Window).Single();
        map.Camera = new MapCamera(new Jourfin.Geo.GeoPoint(34.9858, 135.7588), 14);
        Probe.Layout();
        var tray = Probe.All<Avalonia.Controls.Primitives.ToggleButton>(t.Window).Single(b => b.Classes.Contains("thumb"));
        var from = Avalonia.VisualExtensions.TranslatePoint(tray, new Avalonia.Point(20, 20), t.Window)!.Value;
        var to = Avalonia.VisualExtensions.TranslatePoint(map, new Avalonia.Point(map.Bounds.Width / 2, map.Bounds.Height / 2), t.Window)!.Value;
        t.Window.MouseDown(from, MouseButton.Left);
        t.Window.MouseMove(to);
        t.Window.MouseUp(to, MouseButton.Left);
        Probe.Layout();
        var placed = Assert.Single(t.Model.Workspace!.Document.Library).Position!;
        Assert.Equal(Provenance.Manual, placed.Provenance);
        Assert.True(Math.Abs(placed.Latitude - 34.9858) < 0.01, placed.ToString());
    }

    [AvaloniaFact]
    public async Task WithoutTimesTheTimelineIsCalmAndAsksForNothing()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var file = t.File(Path.Combine("Scans", "scan.jpg"));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, SyntheticPhoto.Jpeg(64, 48, SkiaSharp.SKColors.Teal));
        t.Answers.PickedMedia.Enqueue([file]);
        await t.Model.AddPhotosAsync();
        t.Model.Navigate("Timeline");
        Probe.Layout();
        var texts = Probe.Texts(t.Window).ToList();
        Assert.Contains("Nothing to line up yet", texts);
        Assert.Contains("Nothing with a time yet", texts);
        var names = Probe.All<Button>(t.Window).Select(Probe.Name).ToList();
        foreach (var way in new[] { "Link a trip", "Add recordings", "Give a chapter dates" }) Assert.Contains(way, names);
        Assert.Empty(t.Model.Workspace!.Document.Clocks);
        Assert.Null(Assert.Single(t.Model.Workspace.Document.Library).Position);
    }

    [AvaloniaFact]
    public async Task InGermanTheTimelineFitsItsLabels()
    {
        var t = await WithTrip((4, 11, null, null));
        using var _ = t;
        t.Model.SetSetting("language", "de");
        t.Model.Navigate("Timeline");
        t.Model.TimelineDate = new LocalDate(2027, 4, 4);
        t.Model.Refresh();
        Probe.Layout();
        var texts = Probe.Texts(t.Window).ToList();
        foreach (var text in new[] { "KAMERAS UND UHREN", "Plan", "Fotos", "Tracks", "So 4 Apr. · Kiyomizu-dera" }) Assert.True(texts.Any(x => x.Contains(text, StringComparison.Ordinal)), text + ": " + string.Join(" | ", texts));
    }
}
