using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format.Container;
using NodaTime;

namespace Jourfin.Tests.Format;

/// <summary>Format 1.1 (T06 §5): tracks as recipes, the migration of 1.0 tracks, and the feature that keeps 0.1 away.</summary>
public sealed class TrackFormatTests
{
    private const string OldTrack = """
        id: 0195f36c-4d2c-7000-8000-0000000e0001
        type: track
        name: Nara Park
        device: Forerunner 265
        source_name: nara.gpx
        segments:
          - points:
              - ['2027-04-08T01:00:00Z', 34.6851, 135.843, 100.5]
              - ['2027-04-08T01:01:00Z', 34.68523, 135.84289]
        heart_rate_zone: 2
        """;

    [Fact]
    public async Task A10TrackBecomesARecordingAndATrackWithOnePart()
    {
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "old");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        File.WriteAllText(Path.Combine(folder, "jourfin.yaml"), File.ReadAllText(Path.Combine(folder, "jourfin.yaml")).Replace("jourfin/1.1", "jourfin/1.0", StringComparison.Ordinal));
        Directory.CreateDirectory(Path.Combine(folder, "document", "tracks"));
        File.WriteAllText(Path.Combine(folder, "document", "tracks", "0195f36c-4d2c-7000-8000-0000000e0001.yaml"), OldTrack + "\n");
        var path = temp.File("old.jourfin");
        FormatSupport.Pack(folder, path);

        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        var recording = Assert.Single(opened.Document.Recordings);
        Assert.Equal(("Nara Park", "Forerunner 265", "nara.gpx", "gpx"), (recording.Name, recording.Device, recording.SourceName, recording.SourceFormat));
        Assert.Equal(2, recording.Points.Count());
        Assert.Equal("heart_rate_zone", Assert.Single(recording.Extensions.Unknown).Key);
        var track = Assert.Single(opened.Document.Tracks);
        Assert.Equal(new Guid("0195f36c-4d2c-7000-8000-0000000e0001"), track.Id.Value);
        Assert.Equal(recording.Id, Assert.IsType<RecordingPart>(Assert.Single(track.Parts)).Recording);
        // The same file migrates to the same ids.
        Assert.Equal(recording.Id, Assert.Single((await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken)).Document.Recordings).Id);

        var saved = await ProjectFile.SaveAsync(opened.Document, temp.File("new.jourfin"), new SaveOptions { Origin = opened.Origin, Now = opened.Document.Manifest.Modified }, TestContext.Current.CancellationToken);
        Assert.Equal("jourfin/1.1", saved.Document.Manifest.Format);
        Assert.Equal(["tracks"], saved.Document.Manifest.Features);
        Assert.DoesNotContain(await ProjectFile.ValidateAsync(temp.File("new.jourfin"), TestContext.Current.CancellationToken), d => d.Severity == Severity.Error);
    }

    [Fact]
    public async Task AVersionThatDoesNotKnowTracksOpensTheFileReadOnlyAndSaysWhy()
    {
        using var temp = new TempFolder();
        var path = temp.File("tracks.jourfin");
        var project = new Jourfin.Core.Commands.CreateProject(new Id<Project>(new Guid("0195f36c-4d2c-7000-8000-0000000e0010")), "Nara", StorageMode.Portable, Instant.FromUtc(2027, 4, 20, 18, 0), "Jourfin 0.2.0",
            new Id<MediaSource>(new Guid("0195f36c-4d2c-7000-8000-0000000e0011"))).Apply(Jourfin.Core.Commands.CreateProject.Blank).Document;
        project = project with
        {
            Tracks = [new Track { Id = new Id<Track>(new Guid("0195f36c-4d2c-7000-8000-0000000e0012")), Name = "Flight home", Kind = "flight",
            Parts = [new LegPart { Id = new Guid("0195f36c-4d2c-7000-8000-0000000e0013"), From = new LegEnd(Point: new GeoPosition(34.432, 135.2304)), To = new LegEnd(Point: new GeoPosition(50.0379, 8.5622)) }] }]
        };
        await ProjectFile.SaveAsync(project, path, new SaveOptions { Now = project.Manifest.Created }, TestContext.Current.CancellationToken);
        Assert.Contains("features: [tracks]", FormatSupport.Entries(path).Text("jourfin.yaml"), StringComparison.Ordinal);

        // Jourfin 0.1 knows no features: it opens the file read-only with the warning that names the feature.
        var known = (HashSet<string>)ProjectFile.KnownFeatures;
        known.Remove(ProjectFile.Feature.Tracks);
        try
        {
            var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
            Assert.True(opened.ReadOnly);
            var warning = Assert.Single(opened.Diagnostics, d => d.Code == Jourfin.Format.FormatCodes.UnknownFeature);
            Assert.Equal(["tracks"], warning.Arguments);
        }
        finally
        {
            known.Add(ProjectFile.Feature.Tracks);
        }
        Assert.False((await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken)).ReadOnly);
    }
}
