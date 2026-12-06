using CsCheck;
using Jourfin.Application.Timeline;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Timeline;
using Jourfin.Geo.Tracks;
using Jourfin.Tests.Format;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>Fusion (GEO.md §§3–6, T09): clocks found and corrected, photos placed by the path, the trip or by hand.</summary>
public sealed class FusionTests
{
    private static int next = 1;

    private static Guid NewId() => new($"0195f36c-4d2c-7000-8000-{Interlocked.Increment(ref next):x12}");

    private static Project Empty() => new CreateProject(new Id<Project>(Guid.CreateVersion7()), "Spring in Japan", StorageMode.Portable, Instant.FromUtc(2027, 4, 20, 18, 0), "Jourfin 0.2.0",
        new Id<MediaSource>(new Guid("0195f36c-4d2c-7000-8000-0000000c1000"))).Apply(CreateProject.Blank).Document;

    private static Recording Recording(IEnumerable<RecordedPoint> points) => new()
    {
        Id = new Id<Recording>(NewId()),
        Name = "walk",
        SourceName = "walk.gpx",
        SourceFormat = "gpx",
        Original = new ContentHash("sha256", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(NewId().ToByteArray()))),
        Segments = [new RecordingSegment(points.ToValueList())],
    };

    private static Track TrackOf(Recording recording, TrackFilters? filters = null) => new()
    {
        Id = new Id<Track>(NewId()),
        Name = "Walk",
        Kind = "walk",
        Parts = [new RecordingPart { Id = NewId(), Recording = recording.Id }],
        Filters = filters ?? TrackFilters.Default,
    };

    private static MediaItem Photo(string camera, LocalDateTime wall, (double Lat, double Lon)? gps = null, Offset? recorded = null) => new()
    {
        Id = new Id<MediaItem>(NewId()),
        Kind = MediaKind.Photo,
        Hash = ContentHash.Sha256(NewId().ToString("N").PadLeft(64, '0')),
        Name = "DSC.JPG",
        MediaType = "image/jpeg",
        Source = new Id<MediaSource>(new Guid("0195f36c-4d2c-7000-8000-0000000c1000")),
        Camera = camera,
        Taken = recorded is { } o
            ? new CaptureTime(wall, null, wall.WithOffset(o).ToInstant(), TimeConfidence.Exact, TimeBasis.Zoned, o)
            : new CaptureTime(wall, null, null, TimeConfidence.Hour, TimeBasis.LocalUncalibrated),
        Position = gps is { } g ? new TimelinePosition(g.Lat, g.Lon, null, Provenance.Measured, 10) : null,
    };

    /// <summary>A walk up to Fushimi Inari Taisha on 3 April 2027, a point every ten seconds from 00:30 UTC (09:30 in Kyoto).</summary>
    private static List<RecordedPoint> Inari(int minutes = 90) =>
        [.. Enumerable.Range(0, minutes * 6).Select(i => new RecordedPoint(Instant.FromUtc(2027, 4, 3, 0, 30) + Duration.FromSeconds(10 * i), 34.9650 + 0.00004 * i, 135.7700 + 0.00003 * i, 40 + i * 0.1))];

    private static (double, double) On(List<RecordedPoint> walk, Instant at)
    {
        var p = walk.MinBy(x => Math.Abs((x.Time!.Value - at).TotalSeconds))!;
        return (p.Latitude, p.Longitude);
    }

    private static TripPlace Place(string name, double lat, double lon, string zone = "Asia/Tokyo") => new(NewId(), name, null, lat, lon, zone);

    private static TripSnapshot Japan(params TripPlace[] places) => new()
    {
        Id = new Id<TripLink>(NewId()),
        Title = "Spring in Japan",
        Start = new LocalDate(2027, 4, 1),
        End = new LocalDate(2027, 4, 9),
        Zone = "Asia/Tokyo",
        Places = [.. places],
    };

    private static Project Fuse(Project project)
    {
        var update = new Fusion().Run(project);
        return update is null ? project : update.Apply(project).Document;
    }

    private static MediaItem Item(Project project, MediaItem photo) => project.Library.First(m => m.Id == photo.Id);

    [Fact]
    public void ACameraOnGermanTimeInJapanIsFoundAndCorrected()
    {
        var walk = Inari();
        var recording = Recording(walk);
        // The camera stayed on Europe/Berlin (summer time, UTC+2): 09:40 in Kyoto shows as 02:40.
        var truth = new[] { 10, 35, 70 }.Select(m => Instant.FromUtc(2027, 4, 3, 0, 30) + Duration.FromMinutes(m) + Duration.FromSeconds(20)).ToList();
        var photos = truth.Select(t => Photo("SONY ILCE-7M4", t.InZone(DateTimeZoneProviders.Tzdb["Europe/Berlin"]).LocalDateTime, On(walk, t))).ToList();
        var project = Empty() with { Recordings = [recording], Tracks = [TrackOf(recording)], Library = [.. photos], TripSnapshots = [Japan()] };

        var fused = Fuse(project);
        var clock = Assert.Single(fused.Clocks);
        Assert.Equal(ClockBasis.Calibrated, clock.Basis);
        Assert.Equal("Asia/Tokyo", clock.Zone);
        Assert.Equal(Duration.FromHours(7), clock.Offset);
        Assert.True(clock.Residual <= Duration.FromSeconds(10), clock.Residual.ToString());
        foreach (var (photo, t) in photos.Zip(truth))
        {
            var taken = Item(fused, photo).Taken!;
            Assert.Equal(TimeBasis.LocalCalibrated, taken.Basis);
            Assert.Equal(clock.Id, taken.Clock);
            Assert.InRange((taken.Instant!.Value - t).TotalSeconds, -1, 1);
            // Its own fix fits the track: it stays measured, from nothing else.
            Assert.Equal(Provenance.Measured, Item(fused, photo).Position!.Provenance);
            Assert.Null(Item(fused, photo).Position!.From);
        }
        // Run again, nothing changes.
        Assert.Null(new Fusion().Run(fused));
    }

    [Fact]
    public void ACameraThatStayedOnSummerTimeIsCorrectedOnBothSidesOfTheChange()
    {
        // Hamburg, 31 October 2027: summer time ends at 03:00. The camera stays on UTC+2 for both walks.
        var saturday = Enumerable.Range(0, 360).Select(i => new RecordedPoint(Instant.FromUtc(2027, 10, 30, 9, 0) + Duration.FromSeconds(10 * i), 53.5413 + 0.00003 * i, 9.9840 + 0.00004 * i, 5)).ToList();
        var monday = Enumerable.Range(0, 360).Select(i => new RecordedPoint(Instant.FromUtc(2027, 11, 1, 9, 0) + Duration.FromSeconds(10 * i), 53.5511 + 0.00003 * i, 9.9937 - 0.00004 * i, 5)).ToList();
        var a = Recording(saturday);
        var b = Recording(monday);
        var truth = new[] { Instant.FromUtc(2027, 10, 30, 9, 20), Instant.FromUtc(2027, 10, 30, 9, 45), Instant.FromUtc(2027, 11, 1, 9, 15), Instant.FromUtc(2027, 11, 1, 9, 50) };
        var photos = truth.Select(t => Photo("FUJIFILM X100V", t.WithOffset(Offset.FromHours(2)).LocalDateTime, On(t.InUtc().Day == 30 ? saturday : monday, t))).ToList();
        var hamburg = new TripSnapshot { Id = new Id<TripLink>(NewId()), Title = "Weekend in Hamburg", Start = new LocalDate(2027, 10, 29), End = new LocalDate(2027, 11, 2), Zone = "Europe/Berlin" };
        var project = Empty() with { Recordings = [a, b], Tracks = [TrackOf(a), TrackOf(b)], Library = [.. photos], TripSnapshots = [hamburg] };

        var fused = Fuse(project);
        Assert.Equal(ClockBasis.Calibrated, Assert.Single(fused.Clocks).Basis);
        foreach (var (photo, t) in photos.Zip(truth)) Assert.InRange((Item(fused, photo).Taken!.Instant!.Value - t).TotalSeconds, -1, 1);
    }

    [Fact]
    public void APhoneWithOffsetsKeepsThemBesideACameraWithout()
    {
        var walk = Inari();
        var recording = Recording(walk);
        var t = Instant.FromUtc(2027, 4, 3, 0, 50);
        var phone = Photo("Pixel 9", t.WithOffset(Offset.FromHours(9)).LocalDateTime, On(walk, t), Offset.FromHours(9));
        var camera = Photo("SONY ILCE-7M4", t.WithOffset(Offset.FromHours(2)).LocalDateTime, On(walk, t));
        var cameraLater = Photo("SONY ILCE-7M4", (t + Duration.FromMinutes(30)).WithOffset(Offset.FromHours(2)).LocalDateTime, On(walk, t + Duration.FromMinutes(30)));
        var project = Empty() with { Recordings = [recording], Tracks = [TrackOf(recording)], Library = [phone, camera, cameraLater], TripSnapshots = [Japan()] };

        var fused = Fuse(project);
        Assert.Equal(TimeBasis.Zoned, Item(fused, phone).Taken!.Basis);
        Assert.Equal(t, Item(fused, phone).Taken!.Instant);
        Assert.Equal("SONY ILCE-7M4", Assert.Single(fused.Clocks).Camera);
        Assert.InRange((Item(fused, camera).Taken!.Instant!.Value - t).TotalSeconds, -1, 1);
    }

    [Fact]
    public void WithoutTracksACameraTakesTheTripsZoneAndIsMarkedAssumed()
    {
        var photo = Photo("iPhone 15", new LocalDateTime(2027, 4, 4, 14, 0));
        var fused = Fuse(Empty() with { Library = [photo], TripSnapshots = [Japan()] });
        var clock = Assert.Single(fused.Clocks);
        Assert.Equal(ClockBasis.Assumed, clock.Basis);
        var taken = Item(fused, photo).Taken!;
        Assert.Equal(Instant.FromUtc(2027, 4, 4, 5, 0), taken.Instant);
        Assert.Equal(TimeConfidence.Hour, taken.Confidence);
        Assert.Equal(TimeBasis.LocalUncalibrated, taken.Basis);
    }

    [Fact]
    public void APhotoWithoutGpsDuringAFlightLandsOnTheArcAsInferred()
    {
        var frankfurt = Place("Frankfurt Airport", 50.0379, 8.5622, "Europe/Berlin");
        var haneda = Place("Haneda Airport", 35.5494, 139.7798);
        var departure = Instant.FromUtc(2027, 4, 1, 11, 30);
        var arrival = Instant.FromUtc(2027, 4, 2, 1, 30);
        var trip = Japan(frankfurt, haneda) with { Legs = [new TripLeg(NewId(), "flight", frankfurt.Id, haneda.Id, departure, arrival)] };
        var midway = departure + (arrival - departure) / 2;
        var photo = Photo("Pixel 9", midway.WithOffset(Offset.FromHours(2)).LocalDateTime, recorded: Offset.FromHours(2));
        var fused = Fuse(Empty() with { Library = [photo], TripSnapshots = [trip] });

        var position = Item(fused, photo).Position!;
        Assert.Equal(Provenance.Inferred, position.Provenance);
        var at = new GeoPoint(position.Latitude, position.Longitude);
        var (fromFrankfurt, toHaneda) = (Geodesy.DistanceKm(new GeoPoint(50.0379, 8.5622), at), Geodesy.DistanceKm(at, new GeoPoint(35.5494, 139.7798)));
        Assert.InRange(fromFrankfurt / (fromFrankfurt + toHaneda), 0.45, 0.55);
        // On the great circle, which runs far north of the straight line on the map: over Siberia, not Iran.
        Assert.True(position.Latitude > 55, position.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void APhotoWithoutGpsAndWithoutATrackLandsAtTheScheduledPlace()
    {
        var kiyomizu = Place("Kiyomizu-dera", 34.9949, 135.7850);
        var visit = new TripItem(NewId(), "Kiyomizu-dera", "sight", "sight", "exact", Instant.FromUtc(2027, 4, 4, 1, 0), Instant.FromUtc(2027, 4, 4, 3, 0),
            "Asia/Tokyo", new LocalDate(2027, 4, 4), kiyomizu.Id, [], [], null);
        var trip = Japan(kiyomizu) with { Days = [new TripDay(new LocalDate(2027, 4, 4), [visit])] };
        var photo = Photo("SONY ILCE-7M4", new LocalDateTime(2027, 4, 4, 11, 0));
        var fused = Fuse(Empty() with { Library = [photo], TripSnapshots = [trip] });

        var position = Item(fused, photo).Position!;
        Assert.Equal(Provenance.Inferred, position.Provenance);
        Assert.Equal((34.9949, 135.785), (position.Latitude, position.Longitude));
        Assert.Equal(kiyomizu.Id, position.From);
        Assert.Equal(300, position.AccuracyMetres);
    }

    [Fact]
    public void APhotoInATrimmedPauseIsAtThePausesPlaceAndOneInACutRangeIsNotMeasured()
    {
        var (points, _) = RecordingSamples.Kegon();
        var recording = Recording(points);
        var track = TrackOf(recording, TrackFilters.Default with { Decisions = [new PauseDecision(Instant.FromUtc(2027, 4, 5, 3, 20), PauseAction.Trim)] });
        track = track with { Parts = [((RecordingPart)track.Parts[0]) with { Cuts = [new TimeRange(Instant.FromUtc(2027, 4, 5, 4, 30), Instant.FromUtc(2027, 4, 5, 5, 30))] }] };
        var lunch = Photo("Pixel 9", new LocalDateTime(2027, 4, 5, 12, 20), recorded: Offset.FromHours(9));
        var bus = Photo("Pixel 9", new LocalDateTime(2027, 4, 5, 13, 55), recorded: Offset.FromHours(9));
        var project = Empty() with { Recordings = [recording], Tracks = [track], Library = [lunch, bus] };
        var fused = Fuse(project);

        var pause = Assert.Single(TrackBuilder.Instance.Build(track, project).Pauses);
        var atLunch = Item(fused, lunch).Position!;
        Assert.True(Geodesy.DistanceKm(new GeoPoint(atLunch.Latitude, atLunch.Longitude), new GeoPoint(pause.At.Latitude, pause.At.Longitude)) * 1000 < 20);
        Assert.Equal(Provenance.Measured, atLunch.Provenance);
        // Inside the cut nothing was recorded: the place is interpolated across the gap, never a recorded point of it.
        var atBus = Item(fused, bus).Position!;
        Assert.Equal(Provenance.Interpolated, atBus.Provenance);
        Assert.DoesNotContain(points, p => Math.Abs(p.Latitude - atBus.Latitude) < 1e-6 && Math.Abs(p.Longitude - atBus.Longitude) < 1e-6);
    }

    [Fact]
    public void AStaleFixIsReplacedByThePathAndKeptAside()
    {
        var walk = Inari();
        var recording = Recording(walk);
        var t = Instant.FromUtc(2027, 4, 3, 1, 0);
        // The phone kept its last fix from the station, 3 km away, while the track went on up the hill.
        var stale = Photo("Pixel 9", t.WithOffset(Offset.FromHours(9)).LocalDateTime, (34.9858, 135.7588), Offset.FromHours(9));
        var fused = Fuse(Empty() with { Recordings = [recording], Tracks = [TrackOf(recording)], Library = [stale] });
        var item = Item(fused, stale);
        Assert.Equal(Provenance.Measured, item.Position!.Provenance);
        Assert.NotNull(item.Position.From);
        Assert.Equal((34.9858, 135.7588), (item.Gps!.Latitude, item.Gps.Longitude));
    }

    [Fact]
    public void PlacedByHandStaysThroughFusionAndClearingGoesBackToThePath()
    {
        var kiyomizu = Place("Kiyomizu-dera", 34.9949, 135.7850);
        var visit = new TripItem(NewId(), "Kiyomizu-dera", "sight", "sight", "exact", Instant.FromUtc(2027, 4, 4, 1, 0), Instant.FromUtc(2027, 4, 4, 3, 0),
            "Asia/Tokyo", new LocalDate(2027, 4, 4), kiyomizu.Id, [], [], null);
        var trip = Japan(kiyomizu) with { Days = [new TripDay(new LocalDate(2027, 4, 4), [visit])] };
        var photo = Photo("SONY ILCE-7M4", new LocalDateTime(2027, 4, 4, 11, 0));
        var bus = new CommandBus(Empty() with { Library = [photo], Trips = [new TripLink { Id = trip.Id, Path = "/trips/Spring in Japan" }], TripSnapshots = [trip] }) { Follow = new Fusion().Follow };

        // Pontocho, by hand: it stays when the trip changes.
        Assert.True(bus.Execute(new PlaceMedia([photo.Id], new GeoPosition(35.0050, 135.7710))).Succeeded);
        Assert.Equal(Provenance.Manual, Item(bus.Document, photo).Position!.Provenance);
        Assert.True(bus.Execute(new SetTripSnapshot(trip.Id, trip with { Title = "Spring in Japan 2027" })).Succeeded);
        Assert.Equal((35.005, 135.771), (Item(bus.Document, photo).Position!.Latitude, Item(bus.Document, photo).Position!.Longitude));

        // Cleared, fusion puts it back at the scheduled place in the same step.
        Assert.True(bus.Execute(new ClearPlacement([photo.Id])).Succeeded);
        Assert.Equal(kiyomizu.Id, Item(bus.Document, photo).Position!.From);
        bus.Undo();
        Assert.Equal(Provenance.Manual, Item(bus.Document, photo).Position!.Provenance);
    }

    [Fact]
    public void AnchoringOnePhotoSetsTheClockAndTwoGiveItsDrift()
    {
        var first = Photo("Olympus TG-6", new LocalDateTime(2027, 4, 2, 10, 0));
        var second = Photo("Olympus TG-6", new LocalDateTime(2027, 4, 8, 10, 0));
        var bus = new CommandBus(Empty() with { Library = [first, second], TripSnapshots = [Japan()] }) { Follow = new Fusion().Follow };
        var clock = new Id<ClockOffset>(NewId());

        // The first was taken at 09:55 in Tokyo: the camera is five minutes fast.
        Assert.True(bus.Execute(new AnchorPhoto(first.Id, clock, Instant.FromUtc(2027, 4, 2, 0, 55))).Succeeded);
        var manual = Assert.Single(bus.Document.Clocks);
        Assert.Equal(ClockBasis.Manual, manual.Basis);
        Assert.Equal(Duration.FromMinutes(-5), manual.Offset);
        Assert.Equal(Instant.FromUtc(2027, 4, 8, 0, 55), Item(bus.Document, second).Taken!.Instant);

        // Six days later it is seven minutes fast: it gains 20 seconds a day.
        Assert.True(bus.Execute(new AnchorPhoto(second.Id, clock, Instant.FromUtc(2027, 4, 8, 0, 53))).Succeeded);
        manual = Assert.Single(bus.Document.Clocks);
        Assert.Equal(Duration.FromSeconds(-20), manual.Drift);
        Assert.Equal(Instant.FromUtc(2027, 4, 2, 0, 55), Item(bus.Document, first).Taken!.Instant);
        Assert.Equal(Instant.FromUtc(2027, 4, 8, 0, 53), Item(bus.Document, second).Taken!.Instant);

        // Given back to calibration, the camera is assumed on Tokyo time again.
        Assert.True(bus.Execute(new SetCameraOffset("Olympus TG-6", clock, null, null)).Succeeded);
        Assert.Equal(ClockBasis.Assumed, Assert.Single(bus.Document.Clocks).Basis);
        Assert.Equal(Instant.FromUtc(2027, 4, 2, 1, 0), Item(bus.Document, first).Taken!.Instant);
    }

    [Fact]
    public void ACameraSetByHandAppliesToEveryPhotoAndUndoTakesFusionBack()
    {
        var photo = Photo("iPhone 15", new LocalDateTime(2027, 4, 4, 7, 0));
        var bus = new CommandBus(Empty() with { Library = [photo], TripSnapshots = [Japan()] }) { Follow = new Fusion().Follow };
        bus.Execute(new SetProjectTitle("Spring in Japan"));
        var assumed = Item(bus.Document, photo).Taken!.Instant;
        // The phone stayed on Europe/Berlin: add seven hours for Tokyo.
        Assert.True(bus.Execute(new SetCameraOffset("iPhone 15", new Id<ClockOffset>(NewId()), Duration.FromHours(7), "Asia/Tokyo")).Succeeded);
        Assert.Equal(Instant.FromUtc(2027, 4, 4, 5, 0), Item(bus.Document, photo).Taken!.Instant);
        bus.Undo();
        Assert.Equal(assumed, Item(bus.Document, photo).Taken!.Instant);
    }

    [Fact]
    public async Task TheNoTimesFixtureHasNothingToFuse()
    {
        using var temp = new TempFolder();
        var file = temp.File("no-times.jourfin");
        FormatSupport.Pack(Path.Combine(Conformance.ConformanceSuite.Fixtures, "no-times"), file);
        var project = (await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        var fusion = new Fusion();
        Assert.Null(fusion.Run(project));
        Assert.True(fusion.Path(project).IsEmpty);
        Assert.Empty(Fusion.Cameras(project));
    }

    // ---- properties (GEO.md §13) ----

    [Fact]
    public void CalibrationRecoversAnInjectedOffsetWithinOneSecond()
    {
        var walk = Inari(120);
        var recording = Recording(walk);
        var path = new TripPath([new PathTrack(Guid.Empty, TrackBuilder.Instance.Build(TrackOf(recording) with { Filters = TrackFilters.Default with { Smooth = SmoothStrength.Off, Spikes = false } }, Empty() with { Recordings = [recording] }))], [], []);
        Gen.Select(Gen.Int[-12 * 3600, 12 * 3600], Gen.Int[5, 100]).Sample((seconds, minute) =>
        {
            var u = Duration.FromSeconds(seconds);
            var moments = new[] { minute, minute + 7, minute + 15 }.Select(m => Instant.FromUtc(2027, 4, 3, 0, 30) + Duration.FromMinutes(m)).ToList();
            var photos = moments.Select(t => Photo("Test", (t + u).InUtc().LocalDateTime, On(walk, t))).ToList();
            var estimate = ClockCalibrator.FromTracks(photos, path);
            return estimate is not null && Math.Abs((estimate.ClockUtcOffset - u).TotalSeconds) <= 1;
        }, iter: 25);
    }

    [Fact]
    public void PlacementNeverTurnsAnInferredPositionIntoAMeasuredOne()
    {
        var kyoto = Place("Kyoto Station", 34.9858, 135.7588);
        var trip = Japan(kyoto) with
        {
            Days = [new TripDay(new LocalDate(2027, 4, 4), [new TripItem(NewId(), "Kyoto Station", "transport", null, "exact", Instant.FromUtc(2027, 4, 4, 0, 0), Instant.FromUtc(2027, 4, 4, 12, 0), "Asia/Tokyo", new LocalDate(2027, 4, 4), kyoto.Id, [], [], null)])],
        };
        var path = new TripPath([], [trip], []);
        Gen.Int[0, 12 * 60].Sample(minutes =>
        {
            var at = Instant.FromUtc(2027, 4, 4, 0, 0) + Duration.FromMinutes(minutes);
            var photo = Photo("Test", at.InUtc().LocalDateTime) with { Taken = new CaptureTime(null, null, at, TimeConfidence.Exact, TimeBasis.Utc), Position = new TimelinePosition(34.98, 135.75, null, Provenance.Inferred, 300) };
            return MediaPlacer.Place([photo], path)[0].Position?.Provenance != Provenance.Measured;
        }, iter: 50);
    }

    [Fact]
    public void WithoutTracksTripsOrAnchorsThePathIsEmpty()
    {
        var path = new TripPath([], [], []);
        Assert.True(path.IsEmpty);
        Gen.Int[0, 1_000_000].Sample(s => path.At(Instant.FromUtc(2027, 4, 1, 0, 0) + Duration.FromSeconds(s)) is null, iter: 50);
    }

    [Fact]
    public void InterpolationAcrossAGapStaysOnTheGeodesic()
    {
        var before = new RecordedPoint(Instant.FromUtc(2027, 4, 6, 1, 0), 34.6687, 135.5013, 5);
        var after = new RecordedPoint(Instant.FromUtc(2027, 4, 6, 2, 0), 34.6851, 135.8430, 100);
        var a = Recording([before, before with { Time = before.Time!.Value + Duration.FromSeconds(10), Longitude = 135.50131 }]);
        var b = Recording([after, after with { Time = after.Time!.Value + Duration.FromSeconds(10), Longitude = 135.84301 }]);
        var project = Empty() with { Recordings = [a, b] };
        var path = new TripPath([new PathTrack(NewId(), TrackBuilder.Instance.Build(TrackOf(a), project)), new PathTrack(NewId(), TrackBuilder.Instance.Build(TrackOf(b), project))], [], []);
        var arc = Geodesy.GreatCircle(new GeoPoint(before.Latitude, before.Longitude), new GeoPoint(after.Latitude, after.Longitude), 200);
        Gen.Int[60, 3540].Sample(s =>
        {
            var sample = path.At(Instant.FromUtc(2027, 4, 6, 1, 0) + Duration.FromSeconds(10 + s));
            return sample is { Provenance: Provenance.Interpolated } && arc.Min(p => Geodesy.DistanceKm(p, sample.At)) < 0.2;
        }, iter: 50);
    }
}
