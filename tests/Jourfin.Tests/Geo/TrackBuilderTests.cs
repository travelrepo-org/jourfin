using CsCheck;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Tracks;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>Building tracks (T06 §2 and its acceptance; TRACKS.md §10).</summary>
public sealed class TrackBuilderTests
{
    private static readonly Id<MediaSource> Added = new(new Guid("0195f36c-4d2c-7000-8000-0000000f0000"));
    private static int next = 1;

    private static Guid NewId() => new($"0195f36c-4d2c-7000-8000-{Interlocked.Increment(ref next):x12}");

    private static Project Empty() => new CreateProject(new Id<Project>(NewId()), "Spring in Japan", StorageMode.Portable, Instant.FromUtc(2027, 4, 20, 18, 0), "Jourfin 0.2.0", Added)
        .Apply(CreateProject.Blank).Document;

    private static Recording Recording(IEnumerable<RecordedPoint> points, string name = "walk.gpx") => new()
    {
        Id = new Id<Recording>(NewId()),
        Name = name,
        SourceName = name,
        SourceFormat = "gpx",
        Original = new ContentHash("sha256", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(NewId().ToByteArray()))),
        Segments = [new RecordingSegment(points.ToValueList())],
    };

    private static double Metres(double lat1, double lon1, double lat2, double lon2) => Geodesy.DistanceKm(new GeoPoint(lat1, lon1), new GeoPoint(lat2, lon2)) * 1000;

    /// <summary>
    /// The hike to Kegon Falls near Nikko (TRACKS.md §3.1): from 09:40 in Nikko time the walk, lunch at a restaurant
    /// from 11:55 to 12:50, the walk on to 14:10, then the bus back until 15:10. All made up.
    /// </summary>
    internal static (Recording Recording, List<RecordedPoint> Walking) Kegon()
    {
        var start = Instant.FromUtc(2027, 4, 5, 0, 40);
        var points = new List<RecordedPoint>();
        var walking = new List<RecordedPoint>();
        var (lat, lon) = (36.7450, 139.4930);
        for (var t = start; t < start + Duration.FromMinutes(135); t += Duration.FromSeconds(30))
        {
            lat -= 0.00012; lon += 0.00004;           // about 4 km/h
            points.Add(new RecordedPoint(t, lat, lon, 1270 + 0.05 * points.Count));
        }
        walking.AddRange(points);
        var (restaurantLat, restaurantLon) = (lat, lon);
        for (var t = start + Duration.FromMinutes(135); t < start + Duration.FromMinutes(190); t += Duration.FromSeconds(30))
        {
            points.Add(new RecordedPoint(t, restaurantLat + 0.00002 * (points.Count % 3 - 1), restaurantLon + 0.00002 * (points.Count % 2), 1280));
        }
        var afterLunch = points.Count;
        for (var t = start + Duration.FromMinutes(190); t < start + Duration.FromMinutes(270); t += Duration.FromSeconds(30))
        {
            lat -= 0.00012; lon += 0.00004;
            points.Add(new RecordedPoint(t, lat, lon, 1280 - 0.05 * (points.Count - afterLunch)));
        }
        walking.AddRange(points.Skip(afterLunch));
        for (var t = start + Duration.FromMinutes(270); t <= start + Duration.FromMinutes(330); t += Duration.FromSeconds(30))
        {
            lat -= 0.0012; lon -= 0.0006;              // the bus, about 40 km/h
            points.Add(new RecordedPoint(t, lat, lon, 1000));
        }
        return (Recording(points, "2027-04-05-kegon.gpx"), walking);
    }

    [Fact]
    public void TheKegonFallsHikeWithoutLunchAndBusByCommands()
    {
        var (recording, walking) = Kegon();
        var part = NewId();
        var track = new Track { Id = new Id<Track>(NewId()), Name = "To Kegon Falls", Kind = "hike", Parts = [new RecordingPart { Id = part, Recording = recording.Id }] };
        var project = new CreateTrack(track).Apply(Empty() with { Recordings = [recording] }).Document;
        var bus = new TimeRange(Instant.FromUtc(2027, 4, 5, 5, 10), Instant.FromUtc(2027, 4, 5, 6, 11));

        var before = TrackBuilder.Instance.Build(project.Tracks[0], project);
        var lunch = Assert.Single(before.Pauses);
        // The pause starts with the last steps that already lie within 25 m of the restaurant.
        Assert.InRange(lunch.From, Instant.FromUtc(2027, 4, 5, 2, 53), Instant.FromUtc(2027, 4, 5, 2, 55));
        Assert.Equal((PauseAction.Keep, false), (lunch.Action, lunch.Decided));

        var bus1 = new CutRange(track.Id, part, bus);
        var trim = new DecidePause(track.Id, Instant.FromUtc(2027, 4, 5, 3, 20), PauseAction.Trim);
        var cut = bus1.Apply(project);
        var trimmed = trim.Apply(cut.Document);
        var built = TrackBuilder.Instance.Build(trimmed.Document.Tracks[0], trimmed.Document);

        double expected = 0;
        for (var i = 1; i < walking.Count; i++) expected += Metres(walking[i - 1].Latitude, walking[i - 1].Longitude, walking[i].Latitude, walking[i].Longitude);
        Assert.InRange(built.Total.DistanceMetres, expected * 0.97, expected * 1.05);
        // Walking 09:40–11:55 and 12:50–14:10: 3 h 35 min, lunch and bus out.
        Assert.InRange(built.Total.MovingTime!.Value.TotalMinutes, 213, 217);
        // The total time still counts the trimmed lunch; the time axis of views skips it.
        Assert.InRange(built.Total.TotalTime!.Value.TotalMinutes, 268, 272);
        var last = built.Points.Last().Time!.Value;
        Assert.InRange(built.Axis(last).TotalMinutes, 213, 218);
        Assert.Equal(PauseAction.Trim, Assert.Single(built.Pauses).Action);
        Assert.True(built.Points.All(p => p.Time < bus.From), "the bus ride is cut");
        Assert.Equal("To Kegon Falls", trimmed.Document.Tracks[0].Name);
        var bindings = built.Bindings(System.Globalization.CultureInfo.GetCultureInfo("en"));
        Assert.Matches("^3:3[3-6]$", bindings["track.moving_time"]);
        Assert.EndsWith(" km", bindings["track.distance"], StringComparison.Ordinal);

        // Undoing both gives back the first build exactly.
        var undone = cut.Inverse.Apply(trimmed.Inverse.Apply(trimmed.Document).Document).Document;
        Assert.Equal(before, TrackBuilder.Instance.Build(undone.Tracks[0], undone));
    }

    [Fact]
    public void AtFushimiInariADrawnPartSnappedToTwoPhotosJoinsTheLateRecording()
    {
        // The recording starts at the third gate; two photos were taken on the way from Inari station.
        var start = Instant.FromUtc(2027, 4, 6, 6, 30);
        var recording = Recording(Enumerable.Range(0, 30).Select(i => new RecordedPoint(start + Duration.FromSeconds(20 * i), 34.9690 + 0.0001 * i, 135.7745 + 0.00005 * i, 60 + i)), "inari.gpx");
        MediaItem Photo(double lat, double lon, Instant at) => new()
        {
            Id = new Id<MediaItem>(NewId()),
            Kind = MediaKind.Photo,
            Hash = new ContentHash("sha256", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(NewId().ToByteArray()))),
            Name = "DSC0480.JPG",
            MediaType = "image/jpeg",
            Source = Added,
            Taken = new CaptureTime(null, null, at, TimeConfidence.Exact, TimeBasis.Zoned),
            Position = new TimelinePosition(lat, lon, null, Provenance.Measured, 5),
        };
        var station = Photo(34.9671, 135.7727, start - Duration.FromMinutes(20));
        var gate = Photo(34.9680, 135.7736, start - Duration.FromMinutes(10));
        var drawn = new DrawnPart { Id = NewId(), Waypoints = [new Waypoint(new GeoPosition(0, 0), Media: station.Id), new Waypoint(new GeoPosition(0, 0), Media: gate.Id)] };
        var track = new Track { Id = new Id<Track>(NewId()), Name = "Fushimi Inari Taisha", Parts = [drawn, new RecordingPart { Id = NewId(), Recording = recording.Id }] };
        var project = Empty() with { Library = [station, gate], Recordings = [recording], Tracks = [track] };
        var built = TrackBuilder.Instance.Build(track, project);
        var section = Assert.Single(built.Sections);
        Assert.Equal((34.9671, 135.7727, station.Taken!.Instant), (section[0].Latitude, section[0].Longitude, section[0].Time));
        Assert.Equal((Provenance.Manual, Provenance.Manual), (section[0].Provenance, section[1].Provenance));
        Assert.All(section.Skip(2), p => Assert.Equal(Provenance.Measured, p.Provenance));
        // Ten minutes from the gate photo to the first recorded point: drawn as interpolated, never as measured.
        Assert.Equal(Provenance.Interpolated, section[2].Lead);
        Assert.Equal(start - Duration.FromMinutes(20), built.Points.Min(p => p.Time));
    }

    [Fact]
    public void LegsCrossTheDateLineTakeTheFerryAndKeepTheirTimes()
    {
        var project = Empty();
        Track Leg(LegEnd from, LegEnd to, LegShape shape, Instant? start, Instant? end, string kind) =>
            new() { Id = new Id<Track>(NewId()), Name = kind, Kind = kind, Parts = [new LegPart { Id = NewId(), From = from, To = to, Shape = shape, Start = start, End = end }] };

        var pacific = TrackBuilder.Instance.Build(Leg(new LegEnd(Point: new GeoPosition(35.5494, 139.7798)), new LegEnd(Point: new GeoPosition(49.1967, -123.1815)), LegShape.GreatCircle, null, null, "flight"), project);
        var points = Assert.Single(pacific.Sections);
        Assert.All(points.Zip(points.Skip(1)), p => Assert.True(Math.Abs(p.Second.Longitude - p.First.Longitude) < 10, "no wrap-around across the map"));
        Assert.True(points.Max(p => p.Longitude) > 180, "it goes east across the date line");
        Assert.InRange(pacific.Total.DistanceMetres / 1000, 7400, 7700);
        Assert.All(points, p => Assert.Equal(Provenance.Inferred, p.Provenance));
        Assert.Null(pacific.Total.MovingTime);

        var ferry = TrackBuilder.Instance.Build(Leg(new LegEnd(Point: new GeoPosition(-41.2906, 174.0010)), new LegEnd(Point: new GeoPosition(-41.2730, 174.7840)), LegShape.Straight,
            Instant.FromUtc(2028, 1, 17, 20, 0), Instant.FromUtc(2028, 1, 17, 23, 30), "ferry"), project);
        Assert.Equal(2, ferry.Points.Count());
        Assert.Equal(Duration.FromMinutes(210), ferry.Total.TotalTime);

        // Frankfurt to Tokyo in the night the clocks in Germany move forward: instants, so the hour that does not exist does not matter.
        var departure = Instant.FromUtc(2027, 3, 27, 23, 30);
        var flight = TrackBuilder.Instance.Build(Leg(new LegEnd(Point: new GeoPosition(50.0379, 8.5622)), new LegEnd(Point: new GeoPosition(35.5494, 139.7798)), LegShape.Arc,
            departure, departure + Duration.FromHours(13), "flight"), project);
        var times = flight.Points.Select(p => p.Time!.Value).ToList();
        Assert.True(times.Zip(times.Skip(1)).All(t => t.Second >= t.First));
        Assert.Equal(Duration.FromHours(13), times[^1] - times[0]);
        Assert.Equal(TrackTiming.Timed, flight.Timing);
    }

    [Fact]
    public void SixtyOneMinuteFilesJoinWithoutSeamsAndAMissingOneShowsAsADottedConnector()
    {
        var start = Instant.FromUtc(2027, 4, 8, 1, 0);
        var files = Enumerable.Range(0, 60).Select(i => Recording(Enumerable.Range(0, 7).Select(k =>
        {
            var n = i * 6 + k;   // the last point of a file is the first of the next one
            return new RecordedPoint(start + Duration.FromSeconds(10 * n), 34.6851 + 0.00002 * n, 135.8430 - 0.00002 * n, 100);
        }), $"log-{i:00}.gpx")).ToList();
        Track Joined(IEnumerable<Recording> recordings) => new() { Id = new Id<Track>(NewId()), Name = "Nara Park", Parts = recordings.Select(r => (TrackPart)new RecordingPart { Id = NewId(), Recording = r.Id }).ToValueList() };

        var all = Joined(files);
        var built = TrackBuilder.Instance.Build(all, Empty() with { Recordings = files.ToValueList() });
        var section = Assert.Single(built.Sections);
        Assert.Equal(60 * 6 + 1, section.Count);       // shared seam points once
        Assert.All(section, p => Assert.Equal(Provenance.Measured, p.Lead));
        Assert.Equal(Duration.FromMinutes(60), built.Total.TotalTime);

        var gap = Joined(files.Where((_, i) => i != 30));
        var withGap = TrackBuilder.Instance.Build(gap, Empty() with { Recordings = files.ToValueList() });
        Assert.Single(withGap.Sections);
        Assert.Equal(1, withGap.Points.Count(p => p.Lead == Provenance.Interpolated));
    }

    [Fact]
    public void AnUntimedTrackHasDistanceButNoTimesAndNoInventedHeights()
    {
        var recording = Recording(Enumerable.Range(0, 20).Select(i => new RecordedPoint(null, 35.0170 + 0.0002 * i, 135.6713, null)), "drawn-route.geojson");
        var track = new Track { Id = new Id<Track>(NewId()), Name = "Arashiyama Bamboo Grove", Parts = [new RecordingPart { Id = NewId(), Recording = recording.Id }] };
        var built = TrackBuilder.Instance.Build(track, Empty() with { Recordings = [recording], Tracks = [track] });
        Assert.Equal(TrackTiming.Untimed, built.Timing);
        Assert.InRange(built.Total.DistanceMetres, 400, 430);
        Assert.Null(built.Total.MovingTime);
        Assert.Null(built.Total.Ascent);
        Assert.All(built.Points, p => Assert.Null(p.Elevation));
        Assert.False(built.Bindings(System.Globalization.CultureInfo.InvariantCulture).ContainsKey("track.moving_time"));
        Assert.Empty(built.Pauses);
    }

    // ---- properties ----

    private static readonly Gen<(Project Project, Track Track)> Tracks =
        Gen.Select(Gen.Int[5, 80], Gen.Double[0.00001, 0.0005], Gen.Int[1, 30], Gen.Bool, Gen.Bool, Gen.Enum<SmoothStrength>(), Gen.Int[0, 3]).Select(x =>
        {
            var (count, step, seconds, drawn, leg, smooth, joinIndex) = x;
            var start = Instant.FromUtc(2027, 4, 3, 0, 0);
            var recording = Recording(Enumerable.Range(0, count).Select(i => new RecordedPoint(start + Duration.FromSeconds(seconds * i),
                35.0116 + step * i + 0.00003 * Math.Sin(i), 135.7681 + step * 0.7 * i, i % 5 == 0 ? null : 50 + Math.Sin(i / 3.0) * 10)));
            var parts = new List<TrackPart> { new RecordingPart { Id = NewId(), Recording = recording.Id, Cuts = count > 20 ? [new TimeRange(start + Duration.FromSeconds(seconds * 5), start + Duration.FromSeconds(seconds * 9))] : [] } };
            if (drawn) parts.Add(new DrawnPart { Id = NewId(), Join = (TrackJoin)(joinIndex % 3), Waypoints = [new Waypoint(new GeoPosition(35.02, 135.78)), new Waypoint(new GeoPosition(35.021, 135.781))] });
            if (leg) parts.Add(new LegPart { Id = NewId(), Join = TrackJoin.Gap, From = new LegEnd(Point: new GeoPosition(35.0116, 135.7681)), To = new LegEnd(Point: new GeoPosition(34.4320, 135.2304)) });
            var track = new Track { Id = new Id<Track>(NewId()), Name = "Kyoto", Parts = parts.ToValueList(), Filters = TrackFilters.Default with { Smooth = smooth, Simplify = joinIndex == 2 } };
            return (Empty() with { Recordings = [recording], Tracks = [track] }, track);
        });

    [Fact]
    public void BuildingIsDeterministic() =>
        Tracks.Sample(x => TrackBuilder.Instance.Build(x.Track, x.Project) == TrackBuilder.Instance.Build(x.Track, x.Project), iter: 200);

    [Fact]
    public void SmoothingAndSimplifyingKeepEndsAndDrawnPoints() => Tracks.Sample(x =>
    {
        var raw = TrackBuilder.Instance.Build(x.Track with { Filters = TrackFilters.Default with { Smooth = SmoothStrength.Off, Spikes = false, Simplify = false, Pauses = false } }, x.Project);
        var filtered = TrackBuilder.Instance.Build(x.Track with { Filters = x.Track.Filters with { Spikes = false, Pauses = false } }, x.Project);
        foreach (var part in x.Track.Parts)
        {
            var a = raw.Points.Where(p => p.Part == part.Id).ToList();
            var b = filtered.Points.Where(p => p.Part == part.Id).ToList();
            if (a.Count == 0) continue;
            if ((a[0].Latitude, a[0].Longitude) != (b[0].Latitude, b[0].Longitude) || (a[^1].Latitude, a[^1].Longitude) != (b[^1].Latitude, b[^1].Longitude)) return false;
            if (part is DrawnPart && !a.Select(p => (p.Latitude, p.Longitude)).SequenceEqual(b.Select(p => (p.Latitude, p.Longitude)))) return false;
        }
        return true;
    }, iter: 200);

    [Fact]
    public void ProvenanceNeverBecomesMoreCertainThanItsInput() => Tracks.Sample(x =>
    {
        var built = TrackBuilder.Instance.Build(x.Track, x.Project);
        var input = x.Track.Parts.ToDictionary(p => p.Id, p => p switch { RecordingPart => Provenance.Measured, DrawnPart => Provenance.Manual, _ => Provenance.Inferred });
        return built.Points.All(p => TrackBuilder.Certainty(p.Provenance) <= TrackBuilder.Certainty(input[p.Part]) && TrackBuilder.Certainty(p.Lead) <= TrackBuilder.Certainty(p.Provenance));
    }, iter: 200);

    [Fact]
    public void ACutAndItsUndoGiveTheSameBuiltTrack() => Tracks.Sample(x =>
    {
        var part = x.Track.Parts.OfType<RecordingPart>().First();
        var span = x.Project.Recordings[0].Span!;
        var cut = new CutRange(x.Track.Id, part.Id, new TimeRange(span.From, span.From + (span.To - span.From) / 2)).Apply(x.Project);
        var undone = cut.Inverse.Apply(cut.Document).Document;
        return TrackBuilder.Instance.Build(undone.Tracks[0], undone) == TrackBuilder.Instance.Build(x.Track, x.Project);
    }, iter: 100);
}
