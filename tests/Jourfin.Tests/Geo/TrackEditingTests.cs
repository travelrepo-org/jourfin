using Jourfin.Application;
using Jourfin.Application.Recordings;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>The track editor's tools as commands (T08), through the three cases of TRACKS.md §10.</summary>
public sealed class TrackEditingTests
{
    private static readonly Strings En = Strings.For("en");

    private static Project Empty() => new CreateProject(new Id<Project>(Guid.CreateVersion7()), "Spring in Japan", StorageMode.Portable, Instant.FromUtc(2027, 4, 20, 18, 0), "Jourfin 0.2.0",
        new Id<MediaSource>(new Guid("0195f36c-4d2c-7000-8000-0000000c1000"))).Apply(CreateProject.Blank).Document;

    private static Project Run(Project project, IEnumerable<DocumentCommand> commands)
    {
        foreach (var command in commands)
        {
            Assert.DoesNotContain(command.Validate(project), d => d.Severity == Severity.Error);
            project = command.Apply(project).Document;
        }
        return project;
    }

    [Fact]
    public void KegonFallsTheLunchIsTrimmedAndTheBusRideCutByTheEditorsTools()
    {
        var (recording, _) = TrackBuilderTests.Kegon();
        var track = new Track { Id = new Id<Track>(Guid.CreateVersion7()), Name = "To Kegon Falls", Kind = "hike", Parts = [new RecordingPart { Id = Guid.CreateVersion7(), Recording = recording.Id }] };
        var project = Empty() with { Recordings = [recording], Tracks = [track] };
        var built = TrackBuilder.Instance.Build(track, project);
        var points = TrackEditing.Along(built);

        // The person selects the stretch around the restaurant in the profile: the pause inside is offered.
        var lunch = new TrackRange(TrackEditing.MetresAt(points, Instant.FromUtc(2027, 4, 5, 2, 40))!.Value, TrackEditing.MetresAt(points, Instant.FromUtc(2027, 4, 5, 4, 0))!.Value);
        var pause = TrackEditing.PauseIn(built, points, lunch)!;
        Assert.InRange(pause.Length.TotalMinutes, 53, 58);
        Assert.StartsWith("from ", TrackEditing.Describe(points, lunch, En), StringComparison.Ordinal);
        project = Run(project, [new DecidePause(track.Id, pause.From + Duration.FromMinutes(1), PauseAction.Trim)]);

        // Then the bus ride to the end, cut out.
        built = TrackBuilder.Instance.Build(project.Tracks[0], project);
        points = TrackEditing.Along(built);
        var bus = new TrackRange(TrackEditing.MetresAt(points, Instant.FromUtc(2027, 4, 5, 5, 10))!.Value - 1, points[^1].Along + 1);
        var cut = TrackEditing.Cut(project, project.Tracks[0], points, bus.Clamp(points[^1].Along));
        Assert.Single(cut);
        project = Run(project, cut);
        var final = TrackBuilder.Instance.Build(project.Tracks[0], project);
        var cutPart = (RecordingPart)project.Tracks[0].Parts[0];
        Assert.True(final.Total.MovingTime!.Value.TotalMinutes is >= 205 and <= 217, $"moving {final.Total.MovingTime} cuts {string.Join(",", cutPart.Cuts)} last {final.Points.Last().Time} pauses {string.Join(",", final.Pauses.Select(x => x.From + "-" + x.To))}");
        Assert.Equal(PauseAction.Trim, Assert.Single(final.Pauses).Action);
    }

    [Fact]
    public void KeepOnlyAndSplitWorkOnTheSelectedRange()
    {
        var (recording, _) = TrackBuilderTests.Kegon();
        var track = new Track { Id = new Id<Track>(Guid.CreateVersion7()), Name = "To Kegon Falls", Parts = [new RecordingPart { Id = Guid.CreateVersion7(), Recording = recording.Id }] };
        var project = Empty() with { Recordings = [recording], Tracks = [track] };
        var points = TrackEditing.Along(TrackBuilder.Instance.Build(track, project));
        var morning = new TrackRange(0, TrackEditing.MetresAt(points, Instant.FromUtc(2027, 4, 5, 2, 0))!.Value);
        var kept = Run(project, TrackEditing.KeepOnly(project, track, points, morning));
        var part = Assert.IsType<RecordingPart>(Assert.Single(kept.Tracks[0].Parts));
        Assert.Equal(Instant.FromUtc(2027, 4, 5, 0, 40), part.Keep!.From);

        var split = Run(project, [TrackEditing.Split(track, points, morning with { From = morning.To })!]);
        Assert.Equal(2, split.Tracks.Count);
    }

    [Fact]
    public void AtFushimiInariTheStartIsRetracedBySnappingToTwoPhotos()
    {
        var start = Instant.FromUtc(2027, 4, 6, 6, 30);
        var recording = new Recording
        {
            Id = new Id<Recording>(Guid.CreateVersion7()),
            Name = "inari.gpx",
            SourceFormat = "gpx",
            Original = new ContentHash("sha256", new string('e', 64)),
            Segments = [new RecordingSegment(Enumerable.Range(0, 30).Select(i => new RecordedPoint(start + Duration.FromSeconds(20 * i), 34.9690 + 0.0001 * i, 135.7745 + 0.00005 * i, 60 + i)).ToValueList())],
        };
        MediaItem Photo(double lat, double lon, Instant at) => new()
        {
            Id = new Id<MediaItem>(Guid.CreateVersion7()),
            Kind = MediaKind.Photo,
            Hash = new ContentHash("sha256", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()))),
            Name = "DSC.JPG",
            MediaType = "image/jpeg",
            Source = new Id<MediaSource>(new Guid("0195f36c-4d2c-7000-8000-0000000c1000")),
            Taken = new CaptureTime(null, null, at, TimeConfidence.Exact, TimeBasis.Zoned),
            Position = new TimelinePosition(lat, lon, null, Provenance.Measured, 5),
        };
        var gate = Photo(34.9680, 135.7736, start - Duration.FromMinutes(10));
        var station = Photo(34.9671, 135.7727, start - Duration.FromMinutes(20));
        var part = new RecordingPart { Id = Guid.CreateVersion7(), Recording = recording.Id };
        var track = new Track { Id = new Id<Track>(Guid.CreateVersion7()), Name = "Fushimi Inari Taisha", Parts = [part] };
        var project = Empty() with { Library = [station, gate], Recordings = [recording], Tracks = [track] };

        // Clicks a few metres off the photos snap to them; one far away stays as clicked.
        var radius = 24 * TrackEditing.MetresPerPixel(17, 34.97);
        var first = TrackEditing.Snap(project, new GeoPosition(34.96712, 135.77272), radius);
        var second = TrackEditing.Snap(project, new GeoPosition(34.96798, 135.77358), radius);
        var free = TrackEditing.Snap(project, new GeoPosition(34.9500, 135.7500), radius);
        Assert.Equal((station.Id, gate.Id, (Id<MediaItem>?)null), (first.Media!.Value, second.Media!.Value, free.Media));
        Assert.Equal(station.Taken!.Instant, first.Time);

        var drawn = new DrawnPart { Id = Guid.CreateVersion7(), Waypoints = [first, second] };
        project = Run(project, [new AddPart(track.Id, drawn, part.Id)]);
        var built = TrackBuilder.Instance.Build(project.Tracks[0], project);
        Assert.Equal(station.Taken.Instant, built.Points.First().Time);
        Assert.Equal(Provenance.Manual, built.Points.First().Provenance);
    }

    [Fact]
    public void ALegComesFromATripJourneyWithItsPlacesAndTimes()
    {
        var from = Guid.CreateVersion7();
        var to = Guid.CreateVersion7();
        var leg = TrackEditing.LegFromTrip(new TripLeg(Guid.CreateVersion7(), "flight", from, to, Instant.FromUtc(2027, 4, 2, 11, 20), Instant.FromUtc(2027, 4, 2, 23, 35)));
        Assert.Equal(("flight", LegShape.GreatCircle, from, to), (leg.Kind, leg.Shape, leg.From.Place!.Value, leg.To.Place!.Value));
        Assert.Equal(TrackJoin.Gap, leg.Join);
    }

    [Fact]
    public void TheNearestRecordedPointIsFoundForMoveAndRemove()
    {
        var walk = RecordingSamples.Walk();
        var recording = new Recording
        {
            Id = new Id<Recording>(Guid.CreateVersion7()),
            Name = "nara",
            SourceFormat = "gpx",
            Original = new ContentHash("sha256", new string('f', 64)),
            Segments = [new RecordingSegment(walk.Select(p => new RecordedPoint(p.Time, p.Latitude, p.Longitude, p.Elevation)).ToValueList())]
        };
        var part = new RecordingPart { Id = Guid.CreateVersion7(), Recording = recording.Id };
        var track = new Track { Id = new Id<Track>(Guid.CreateVersion7()), Name = "Nara Park", Parts = [part], Filters = TrackFilters.Default with { Smooth = SmoothStrength.Off } };
        var project = Empty() with { Recordings = [recording], Tracks = [track] };
        var points = TrackEditing.Along(TrackBuilder.Instance.Build(track, project));
        var near = TrackEditing.NearestRecorded(track, points, new GeoPosition(walk[10].Latitude + 0.00001, walk[10].Longitude), 20)!.Value;
        Assert.Equal((part.Id, walk[10].Time!.Value), (near.Part, near.Time));
        project = Run(project, [new RemovePoint(track.Id, near.Part, near.Time, null)]);
        Assert.Equal(walk.Count - 1, TrackBuilder.Instance.Build(project.Tracks[0], project).Points.Count());
        Assert.Null(TrackEditing.NearestRecorded(track, points, new GeoPosition(35.0, 135.0), 20));
    }

    [Fact]
    public void ALegByClicksTakesTripPlacesThenPhotosThenThePointClicked()
    {
        var airport = new TripPlace(Guid.CreateVersion7(), "Frankfurt Airport", null, 50.0379, 8.5622, "Europe/Berlin");
        var haneda = new TripPlace(Guid.CreateVersion7(), "Haneda Airport", "羽田空港", 35.5494, 139.7798, "Asia/Tokyo");
        var project = Empty() with
        {
            TripSnapshots = [new TripSnapshot { Id = new Id<TripLink>(Guid.CreateVersion7()), Title = "Spring in Japan", Places = [airport, haneda] }],
        };
        // Clicked about 300 m from the terminal at zoom 12, where 24 pixels cover about 900 m: the place.
        var radius = 24 * TrackEditing.MetresPerPixel(12, 50.04);
        Assert.Equal(airport.Id, TrackEditing.LegEndAt(project, new GeoPosition(50.0400, 8.5650), radius).Place);
        Assert.Equal(haneda.Id, TrackEditing.LegEndAt(project, new GeoPosition(35.5480, 139.7810), radius).Place);
        // Far from any place: the point as clicked, with no place.
        var open = TrackEditing.LegEndAt(project, new GeoPosition(30.0, 150.0), radius);
        Assert.Null(open.Place);
        Assert.Equal(30.0, open.Point!.Value.Latitude);
    }
}
