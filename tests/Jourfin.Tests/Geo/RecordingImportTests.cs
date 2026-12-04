using System.IO.Compression;
using Jourfin.Application.Projects;
using Jourfin.Application.Recordings;
using Jourfin.Application.Trips;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Tests.Format;
using Jourfin.Tests.Trips;
using Jourfin.Trip;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>Bringing recordings into a project (T05 §§3–7 and its acceptance).</summary>
public sealed class RecordingImportTests
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    private static async Task<(TempFolder Temp, ProjectWorkspace Workspace, RecordingImport Import)> Project()
    {
        var temp = new TempFolder();
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        return (temp, workspace, new RecordingImport(workspace));
    }

    private static string Write(TempFolder temp, string name, byte[] bytes)
    {
        var path = Path.Combine(temp.Path, "drop", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task SixtyOneMinuteFilesGiveOneJoinSuggestionInTimeOrder()
    {
        var (temp, workspace, import) = await Project();
        using var _ = temp;
        using var __ = workspace;
        // A phone logger that starts a new file every minute, dropped in no particular order.
        var files = Enumerable.Range(0, 60)
            .Select(i => (i, Bytes: RecordingSamples.Gpx(RecordingSamples.Walk(6, RecordingSamples.Start + Duration.FromMinutes(i)).Select((p, k) => p with { Time = RecordingSamples.Start + Duration.FromMinutes(i) + Duration.FromSeconds(k * 10) }).ToList())))
            .OrderBy(f => (f.i * 37) % 60)
            .Select(f => Write(temp, $"log-{f.i:00}.gpx", f.Bytes))
            .ToList();
        var result = await import.ImportAsync(files, TestContext.Current.CancellationToken);
        Assert.Equal((60, 1), (result.Added, result.JoinGroups));
        var group = workspace.Document.Recordings.Select(r => r.JoinGroup.Value).Distinct().Single();
        Assert.NotNull(group);
        var ordered = workspace.Document.Recordings.OrderBy(r => r.Span!.From).Select(r => r.SourceName).ToList();
        Assert.Equal(Enumerable.Range(0, 60).Select(i => $"log-{i:00}.gpx"), ordered);

        // Keeping them separate is one step and survives.
        Assert.True(workspace.Execute(new Jourfin.Core.Commands.KeepRecordingsSeparate(group!.Value)).Succeeded);
        Assert.All(workspace.Document.Recordings, r => Assert.True(r.JoinGroup.IsOverridden && r.JoinGroup.Value is null));
        // The whole import is one undo step.
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Empty(workspace.Document.Recordings);
    }

    [Fact]
    public async Task TwoMonthsOfGoogleHistoryStoreOneDayAndNoCopyOfTheFile()
    {
        var (temp, workspace, import) = await Project();
        using var _ = temp;
        var walk = RecordingSamples.Walk();
        var source = RecordingSamples.GoogleRecords(walk);
        var path = Write(temp, "Records.json", source);
        var result = await import.ImportAsync([path], TestContext.Current.CancellationToken);
        Assert.Equal(0, result.Added);
        var history = Assert.Single(result.Histories);
        Assert.True(history.Span!.To - history.Span.From > Duration.FromDays(50));

        // The day of the walk in Nara.
        var day = new TimeRange(Instant.FromUtc(2027, 4, 7, 15, 0), Instant.FromUtc(2027, 4, 8, 15, 0));
        Assert.Equal(walk.Count, history.Preview(day).Count);
        Assert.Equal(1, import.ImportRange(history, day, "Nara Park").Added);
        var recording = Assert.Single(workspace.Document.Recordings);
        Assert.Equal(("google-history", day, "Records.json"), (recording.SourceFormat, recording.Range!, recording.SourceName));
        Assert.Equal(walk.Count, recording.Points.Count());
        Assert.True(recording.Points.All(p => p.Time >= day.From && p.Time < day.To));

        await workspace.SaveAsync(TestContext.Current.CancellationToken);
        var file = workspace.Path;
        workspace.Dispose();
        using var archive = ZipFile.OpenRead(file);
        var asset = Assert.Single(archive.Entries, e => e.FullName.StartsWith("assets/", StringComparison.Ordinal));
        using var stored = new StreamReader(asset.Open());
        var gpx = stored.ReadToEnd();
        Assert.StartsWith("<?xml", gpx, StringComparison.Ordinal);
        Assert.DoesNotContain("latitudeE7", gpx, StringComparison.Ordinal);
        Assert.True(archive.Entries.Sum(e => e.Length) < source.Length, "the project holds only the day");
    }

    [Fact]
    public async Task TheSameGpxByHandAndInTheTripIsOneRecordingWithTwoOrigins()
    {
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "Spring in Japan");
        var (git, ids) = await TripFixtures.SpringInJapanAsync(folder, TestContext.Current.CancellationToken);
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        using var _ = workspace;
        var links = new TripLinks(workspace, Clock, new TripReader(TripFixtures.Backend));
        Assert.True((await links.LinkAsync(folder, TestContext.Current.CancellationToken)).Applied);
        var fromTrip = Assert.Single(workspace.Document.Recordings);
        var origin = Assert.Single(fromTrip.Origins);
        Assert.Equal(("trip", ids.KegonFalls, "kegon-falls.gpx"), (origin.Kind, origin.Item!.Value, origin.Name));

        var byHand = Write(temp, "kegon-falls.gpx", TripFixtures.KegonGpx);
        var result = await new RecordingImport(workspace).ImportAsync([byHand], TestContext.Current.CancellationToken);
        Assert.Equal((0, 1), (result.Added, result.KnownAgain));
        var recording = Assert.Single(workspace.Document.Recordings);
        Assert.Equal(["trip", "import"], recording.Origins.Select(o => o.Kind));

        // An update that changes nothing in the trip changes nothing here; a file that leaves the trip is marked gone.
        Assert.False((await links.UpdateAsync(workspace.Document.Trips[0].Id, cancellation: TestContext.Current.CancellationToken)).Applied);
        await TripFixtures.ChangeAsync(git, ids.KegonFalls, e => e.Data.Remove("content"), "No GPX", cancellation: TestContext.Current.CancellationToken);
        Assert.True((await links.UpdateAsync(workspace.Document.Trips[0].Id, cancellation: TestContext.Current.CancellationToken)).Applied);
        recording = Assert.Single(workspace.Document.Recordings);
        Assert.True(recording.Origins.Single(o => o.Kind == "trip").Gone);
        Assert.False(recording.Origins.Single(o => o.Kind == "import").Gone);
    }

    [Fact]
    public async Task GpxAndFitOfTheSameWalkAreSuggestedAsDuplicatesWithTheFitKept()
    {
        var (temp, workspace, import) = await Project();
        using var _ = temp;
        using var __ = workspace;
        // The phone logged a point a minute, the watch one every ten seconds.
        var phone = RecordingSamples.Walk();
        var watch = Enumerable.Range(0, 175).Select(i => new Jourfin.Geo.Recordings.GeoSample(RecordingSamples.Start + Duration.FromSeconds(i * 10),
            34.6851 + 0.00013 * i / 6.0, 135.8430 - 0.00011 * i / 6.0, 100 + 0.4 * i / 6.0)).ToList();
        await import.ImportAsync([Write(temp, "nara.gpx", RecordingSamples.Gpx(phone))], TestContext.Current.CancellationToken);
        var result = await import.ImportAsync([Write(temp, "nara.fit", RecordingSamples.Fit(watch))], TestContext.Current.CancellationToken);
        Assert.Equal((1, 1), (result.Added, result.SameWay));
        var gpx = workspace.Document.Recordings.Single(r => r.SourceFormat == "gpx");
        var fit = workspace.Document.Recordings.Single(r => r.SourceFormat == "fit");
        Assert.Equal((false, true), (fit.ReferenceOnly.Value, gpx.ReferenceOnly.Value));
        Assert.Equal((gpx.Id, fit.Id), (fit.SameAs!.Value, gpx.SameAs!.Value));
        Assert.Equal(SuggestionBasis.Content, gpx.ReferenceOnly.Suggestion!.Basis);

        // Swapping is one step, and stays.
        Assert.True(workspace.Execute(new Jourfin.Core.Commands.ResolveDuplicate(gpx.Id, fit.Id)).Succeeded);
        Assert.False(workspace.Document.Recordings.Single(r => r.Id == gpx.Id).ReferenceOnly.Value);
        Assert.True(workspace.Document.Recordings.Single(r => r.Id == fit.Id).ReferenceOnly.IsOverridden);
    }

    [Fact]
    public async Task GoogleHistoryGivesWayToARealRecording()
    {
        var (temp, workspace, import) = await Project();
        using var _ = temp;
        using var __ = workspace;
        var walk = RecordingSamples.Walk();
        var history = Assert.Single((await import.ImportAsync([Write(temp, "Records.json", RecordingSamples.GoogleRecords(walk))], TestContext.Current.CancellationToken)).Histories);
        import.ImportRange(history, new TimeRange(Instant.FromUtc(2027, 4, 7, 15, 0), Instant.FromUtc(2027, 4, 8, 15, 0)));
        // The history has a better recorded accuracy than the GPX, but a real recording always wins.
        await import.ImportAsync([Write(temp, "nara.gpx", RecordingSamples.Gpx(walk))], TestContext.Current.CancellationToken);
        Assert.True(workspace.Document.Recordings.Single(r => r.SourceFormat == "google-history").ReferenceOnly.Value);
        Assert.False(workspace.Document.Recordings.Single(r => r.SourceFormat == "gpx").ReferenceOnly.Value);
    }

    [Fact]
    public async Task FilesThatAreNotRecordingsOrBrokenAreReportedAndNothingElseHappens()
    {
        var (temp, workspace, import) = await Project();
        using var _ = temp;
        using var __ = workspace;
        var result = await import.ImportAsync([Write(temp, "notes.txt", "Lunch at Nishiki Market"u8.ToArray()), Write(temp, "broken.gpx", "<gpx><trk>"u8.ToArray())], TestContext.Current.CancellationToken);
        Assert.Equal(["notes.txt"], result.NotRecordings);
        Assert.Equal("broken.gpx", Assert.Single(result.Failed).Name);
        Assert.Empty(workspace.Document.Recordings);
    }
}
