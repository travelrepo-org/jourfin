using Jourfin.Application.Projects;
using Jourfin.Application.Recordings;
using Jourfin.Application.Trips;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Tests.Format;
using Jourfin.Tests.Trips;
using Jourfin.Trip;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>Suggested tracks (T06 §3): from join groups, trip items and single recordings; edits survive, deletions stay.</summary>
public sealed class TrackSuggestionTests
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    private static async Task<(TempFolder Temp, ProjectWorkspace Workspace)> Project()
    {
        var temp = new TempFolder();
        return (temp, (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, Clock)).Value!);
    }

    private static string Write(TempFolder temp, string name, byte[] bytes)
    {
        var path = Path.Combine(temp.Path, "drop", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task ConsecutiveFilesBecomeOneTrackUntilTheyAreKeptSeparate()
    {
        var (temp, workspace) = await Project();
        using var _ = temp;
        using var __ = workspace;
        var files = Enumerable.Range(0, 5).Select(i => Write(temp, $"log-{i}.gpx", RecordingSamples.Gpx(RecordingSamples.Walk(5, RecordingSamples.Start + Duration.FromMinutes(5 * i))))).Reverse().ToList();
        await new RecordingImport(workspace).ImportAsync(files, TestContext.Current.CancellationToken);
        var track = Assert.Single(workspace.Document.Tracks);
        Assert.Equal(("join", 5), (track.Source!.Kind, track.Parts.Count));
        var order = track.Parts.OfType<RecordingPart>().Select(p => workspace.Document.Recordings.First(r => r.Id == p.Recording).SourceName).ToList();
        Assert.Equal(Enumerable.Range(0, 5).Select(i => $"log-{i}.gpx"), order);

        var group = workspace.Document.Recordings[0].JoinGroup.Value!.Value;
        Assert.True(workspace.Execute(TrackSuggestions.With(workspace.Document, new KeepRecordingsSeparate(group))).Succeeded);
        Assert.Equal(5, workspace.Document.Tracks.Count);
        Assert.All(workspace.Document.Tracks, t => Assert.Equal("recording", t.Source!.Kind));
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Single(workspace.Document.Tracks);
    }

    [Fact]
    public async Task ATripItemsFileGivesATrackNamedAfterTheItemAndEditsAndDeletionsSurviveUpdates()
    {
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "Spring in Japan");
        var (git, ids) = await TripFixtures.SpringInJapanAsync(folder, TestContext.Current.CancellationToken);
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        using var _ = workspace;
        var links = new TripLinks(workspace, Clock, new TripReader(TripFixtures.Backend));
        await links.LinkAsync(folder, TestContext.Current.CancellationToken);
        var track = Assert.Single(workspace.Document.Tracks);
        Assert.Equal(("Kegon Falls", "walk", "trip", ids.KegonFalls), (track.Name, track.Kind, track.Source!.Kind, track.Source.Item!.Value));

        // An edit survives "Updated from trip".
        var part = track.Parts[0].Id;
        Assert.True(workspace.Execute(new SetPartRange(track.Id, part, new TimeRange(Instant.FromUtc(2027, 4, 5, 4, 35), Instant.FromUtc(2027, 4, 5, 5, 0)))).Succeeded);
        await TripFixtures.ChangeAsync(git, ids.KegonFalls, e => e.Data["title"] = "To Kegon Falls", "Rename", cancellation: TestContext.Current.CancellationToken);
        await links.UpdateAsync(workspace.Document.Trips[0].Id, cancellation: TestContext.Current.CancellationToken);
        track = Assert.Single(workspace.Document.Tracks);
        Assert.Equal("Kegon Falls", track.Name);
        Assert.NotNull(((RecordingPart)track.Parts[0]).Keep);

        // A deleted suggestion stays deleted.
        Assert.True(workspace.Execute(new RemoveTrack(track.Id)).Succeeded);
        await TripFixtures.ChangeAsync(git, ids.KegonFalls, e => e.Data["title"] = "Kegon Falls and Lake Chuzenji", "Rename", cancellation: TestContext.Current.CancellationToken);
        await links.UpdateAsync(workspace.Document.Trips[0].Id, cancellation: TestContext.Current.CancellationToken);
        Assert.Empty(workspace.Document.Tracks);
        Assert.Single(workspace.Document.DeclinedTracks);
    }

    [Fact]
    public async Task OfTwoRecordingsOfTheSameWayTheTrackUsesTheOneInUse()
    {
        var (temp, workspace) = await Project();
        using var _ = temp;
        using var __ = workspace;
        var dense = Enumerable.Range(0, 175).Select(i => new Jourfin.Geo.Recordings.GeoSample(RecordingSamples.Start + Duration.FromSeconds(i * 10), 34.6851 + 0.00013 * i / 6.0, 135.8430 - 0.00011 * i / 6.0, 100 + 0.4 * i / 6.0)).ToList();
        var import = new RecordingImport(workspace);
        await import.ImportAsync([Write(temp, "nara.gpx", RecordingSamples.Gpx(RecordingSamples.Walk()))], TestContext.Current.CancellationToken);
        await import.ImportAsync([Write(temp, "nara.fit", RecordingSamples.Fit(dense))], TestContext.Current.CancellationToken);
        var fit = workspace.Document.Recordings.Single(r => r.SourceFormat == "fit");
        var gpx = workspace.Document.Recordings.Single(r => r.SourceFormat == "gpx");
        Assert.Equal([fit.Id], Assert.Single(workspace.Document.Tracks).Recordings);

        Assert.True(workspace.Execute(TrackSuggestions.With(workspace.Document, new ResolveDuplicate(gpx.Id, fit.Id))).Succeeded);
        Assert.Equal([gpx.Id], Assert.Single(workspace.Document.Tracks).Recordings);
    }

    [Fact]
    public async Task RemovingARecordingTakesItsSuggestedTrackAlongButNotAnEditedOne()
    {
        var (temp, workspace) = await Project();
        using var _ = temp;
        using var __ = workspace;
        await new RecordingImport(workspace).ImportAsync([Write(temp, "nara.gpx", RecordingSamples.Gpx(RecordingSamples.Walk()))], TestContext.Current.CancellationToken);
        var recording = Assert.Single(workspace.Document.Recordings);
        var track = Assert.Single(workspace.Document.Tracks);
        Assert.False(workspace.Execute(new RemoveRecording(recording.Id)).Succeeded);

        Assert.True(workspace.Execute(RecordingEdits.Remove(workspace.Document, recording.Id)!).Succeeded);
        Assert.Empty(workspace.Document.Tracks);
        Assert.Empty(workspace.Document.DeclinedTracks);
        Assert.True(workspace.Bus.Undo().Succeeded);

        Assert.True(workspace.Execute(new RenameTrack(track.Id, "Deer park")).Succeeded);
        Assert.Null(RecordingEdits.Remove(workspace.Document, recording.Id));
    }
}
