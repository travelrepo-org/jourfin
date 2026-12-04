using Jourfin.Application.Projects;
using Jourfin.Application.Recordings;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using Jourfin.Tests.Format;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>
/// The fixture <c>tracks</c> (TRACKS.md §10): recordings, a joined track, a cut and a trimmed pause, a track drawn by
/// hand and a flight leg. <c>JOURFIN_UPDATE_FIXTURES=1</c> writes it again; otherwise this checks that it still builds
/// what a fresh project builds.
/// </summary>
public sealed class TracksFixture
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    [Fact]
    public async Task TheTracksFixtureBuildsWhatAFreshProjectBuilds()
    {
        using var temp = new TempFolder();
        var file = temp.File("tracks.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        using (workspace)
        {
            var drop = Path.Combine(temp.Path, "drop");
            Directory.CreateDirectory(drop);
            var files = Enumerable.Range(0, 3).Select(i =>
            {
                var path = Path.Combine(drop, $"nara-{i}.gpx");
                File.WriteAllBytes(path, RecordingSamples.Gpx(RecordingSamples.Walk(6, RecordingSamples.Start + Duration.FromMinutes(6 * i)).Select(p => p with { Latitude = p.Latitude + 0.0008 * i }).ToList(), "GPSLogger"));
                return path;
            }).ToList();
            var (kegon, _) = TrackBuilderTests.Kegon();
            var kegonFile = Path.Combine(drop, "kegon.gpx");
            File.WriteAllBytes(kegonFile, Jourfin.Geo.Recordings.GpxWriter.Write(new Jourfin.Geo.Recordings.RecordingData("gpx", "To Kegon Falls", "Forerunner 265",
                [kegon.Points.Select(p => new Jourfin.Geo.Recordings.GeoSample(p.Time, p.Latitude, p.Longitude, p.Elevation)).ToList()], [], []), "Forerunner 265"));
            await new RecordingImport(workspace).ImportAsync([.. files, kegonFile], TestContext.Current.CancellationToken);

            var hike = workspace.Document.Tracks.Single(t => t.Name == "To Kegon Falls");
            var part = hike.Parts[0].Id;
            Assert.True(workspace.Execute(new SetTrackKind(hike.Id, "hike")).Succeeded);
            Assert.True(workspace.Execute(new CutRange(hike.Id, part, new TimeRange(Instant.FromUtc(2027, 4, 5, 5, 10), Instant.FromUtc(2027, 4, 5, 6, 11)))).Succeeded);
            Assert.True(workspace.Execute(new DecidePause(hike.Id, Instant.FromUtc(2027, 4, 5, 3, 20), PauseAction.Trim)).Succeeded);
            Assert.True(workspace.Execute(new CreateTrack(new Track
            {
                Id = new Id<Track>(new Guid("0195f36c-4d2c-7000-8000-0000000a0001")),
                Name = "Todai-ji",
                Kind = "walk",
                Parts = [new DrawnPart { Id = new Guid("0195f36c-4d2c-7000-8000-0000000a0002"), Waypoints = [new Waypoint(new GeoPosition(34.6851, 135.8430)), new Waypoint(new GeoPosition(34.6890, 135.8398), Elevation: 110)] }],
            })).Succeeded);
            Assert.True(workspace.Execute(new CreateTrack(new Track
            {
                Id = new Id<Track>(new Guid("0195f36c-4d2c-7000-8000-0000000a0003")),
                Name = "Flight home",
                Kind = "flight",
                Parts = [new LegPart { Id = new Guid("0195f36c-4d2c-7000-8000-0000000a0004"), From = new LegEnd(Point: new GeoPosition(34.4320, 135.2304)), To = new LegEnd(Point: new GeoPosition(50.0379, 8.5622)),
                    Shape = LegShape.Arc, Start = Instant.FromUtc(2027, 4, 9, 2, 15), End = Instant.FromUtc(2027, 4, 9, 15, 5) }],
            })).Succeeded);
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
        }
        var folder = Path.Combine(FormatSupport.Root, "tests", "fixtures", "tracks");
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_FIXTURES") == "1")
        {
            Jourfin.Tests.Trips.TripProjectFixtures.Extract(file, folder, text => text);
            return;
        }
        Assert.True(File.Exists(Path.Combine(folder, "jourfin.yaml")), "Run with JOURFIN_UPDATE_FIXTURES=1 to write the fixture.");
        var fixture = temp.File("fixture.jourfin");
        FormatSupport.Pack(folder, fixture);
        var expected = (await Jourfin.Format.Container.ProjectFile.OpenAsync(fixture, TestContext.Current.CancellationToken)).Document;
        var fresh = (await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        object Shape(Project p) => string.Join("\n", p.Tracks.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t =>
        {
            var built = TrackBuilder.Instance.Build(t, p);
            return $"{t.Name} {t.Kind} {t.Source?.Kind} {t.Parts.Count} {built.Points.Count()} {Math.Round(built.Total.DistanceMetres)} {built.Total.MovingTime} {built.Pauses.Count}";
        }));
        Assert.Equal(Shape(expected), Shape(fresh));
    }
}
