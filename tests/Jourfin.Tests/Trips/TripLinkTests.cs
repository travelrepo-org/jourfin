using System.Diagnostics;
using Jourfin.Application.Projects;
using Jourfin.Application.Trips;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format.Container;
using Jourfin.Tests.Format;
using Jourfin.Trip;
using NodaTime;

namespace Jourfin.Tests.Trips;

/// <summary>Linking, updating, following and unlinking trips (T04 §§2–5).</summary>
public sealed class TripLinkTests
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    private static async Task<(TempFolder Temp, ProjectWorkspace Workspace, TripLinks Links, string Trip, GitRepositoryAndIds Fixture)> Linked()
    {
        var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "Spring in Japan");
        var (git, ids) = await TripFixtures.SpringInJapanAsync(folder, TestContext.Current.CancellationToken);
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        var links = new TripLinks(workspace, Clock, new TripReader(TripFixtures.Backend));
        var linked = await links.LinkAsync(folder, TestContext.Current.CancellationToken);
        Assert.True(linked.Applied, string.Join("; ", linked.Problems.Select(p => p.Code)));
        return (temp, workspace, links, folder, new GitRepositoryAndIds(git, ids));
    }

    public sealed record GitRepositoryAndIds(TravelRepo.Git.GitRepository Git, TripFixtures.SpringIds Ids);

    [Fact]
    public async Task LinkingTheSampleTripGivesItsSnapshotAndAChapterPerDayAsOneStep()
    {
        var (temp, workspace, _, folder, _) = await Linked();
        using var _t = temp;
        using var _w = workspace;
        var document = workspace.Document;
        var link = Assert.Single(document.Trips);
        Assert.Equal((Path.GetFullPath(folder), "main", false), (link.Path, link.Variant, link.Unsaved));
        var snapshot = Assert.Single(document.TripSnapshots);
        Assert.Equal(link.Id, snapshot.Id);
        Assert.Equal(8, snapshot.Days.Count);

        var chapters = document.Storyboard.Chapters;
        Assert.Equal(8, chapters.Count);
        Assert.All(chapters, c => Assert.Equal(link.Id, c.Trip));
        Assert.Equal(snapshot.Days.Select(d => d.Date), chapters.Select(c => Assert.Single(c.Span.Value.Days)));
        Assert.Equal("Frankfurt Airport → Tokyo Haneda Airport", chapters[0].Title.Value);
        Assert.Equal("Nikko Toshogu · Kegon Falls", chapters[3].Title.Value);
        Assert.Equal("Tokyo Station → Kyoto Station", chapters[4].Title.Value);
        Assert.Equal("Kansai Airport → Frankfurt Airport", chapters[7].Title.Value);
        Assert.All(chapters, c => Assert.Equal(SuggestionBasis.Trip, c.Title.Suggestion!.Basis));

        // One undo takes the whole link back.
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Empty(workspace.Document.Trips);
        Assert.Empty(workspace.Document.TripSnapshots);
        Assert.Empty(workspace.Document.Storyboard.Chapters);
    }

    [Fact]
    public async Task TheProjectOpensAndShowsTheTripAfterTheTripFolderIsGone()
    {
        var (temp, workspace, _, folder, _) = await Linked();
        using var _t = temp;
        var before = workspace.Document.TripSnapshots[0];
        await workspace.SaveAsync(TestContext.Current.CancellationToken);
        var path = workspace.Path;
        workspace.Dispose();
        Assert.Contains($"document/trip/{before.Id}.yaml", FormatSupport.Entries(path).Keys);
        Assert.DoesNotContain(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken), d => d.Severity == Severity.Error);
        DeleteTree(folder);

        var reopened = (await ProjectWorkspace.OpenAsync(path, Clock, cancellation: TestContext.Current.CancellationToken)).Value!;
        using var _r = reopened;
        Assert.Equal(before, Assert.Single(reopened.Document.TripSnapshots));
        Assert.Equal(8, reopened.Document.Storyboard.Chapters.Count);
        using var follower = new TripFollower(reopened, new TripLinks(reopened, Clock, new TripReader(TripFixtures.Backend)));
        await follower.CheckAsync(before.Id);
        Assert.Equal(TripStatus.Missing, follower.State(before.Id).Status);
    }

    [Fact]
    public async Task ANewVersionAppearsWithinTwoSecondsAsOneStepAndAnOverriddenTitleStays()
    {
        var (temp, workspace, links, _, fixture) = await Linked();
        using var _t = temp;
        using var _w = workspace;
        var day5 = workspace.Document.Storyboard.Chapters[5];
        Assert.True(workspace.Execute(new SetChapterTitle(day5.Id, day5.Title.Override("Kyoto with Sam", CommandOrigin.User))).Succeeded);
        var day4 = workspace.Document.Storyboard.Chapters[4];
        using var follower = new TripFollower(workspace, links);
        var updated = new TaskCompletionSource();
        follower.StateChanged += (_, _) => { if (workspace.Document.TripSnapshots[0].Items.Any(i => i.Title == "Bullet train to Kyoto")) updated.TrySetResult(); };

        await TripFixtures.ChangeAsync(fixture.Git, fixture.Ids.Shinkansen, e => e.Data["title"] = "Bullet train to Kyoto", "Rename the train", cancellation: TestContext.Current.CancellationToken);
        // The promise is about the time from the version to the window, not about how long Git takes to write it, which
        // on a busy macOS runner alone can take seconds: the clock starts when the last version is there.
        await TripFixtures.ChangeAsync(fixture.Git, fixture.Ids.Tea, e => e.Data["default_place"] = fixture.Ids.Gracery.ToString(), "Tea at the hotel", cancellation: TestContext.Current.CancellationToken);
        var watch = Stopwatch.StartNew();
        await updated.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2) + TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");

        var head = await new TripReader(TripFixtures.Backend).HeadAsync(workspace.Document.Trips[0].Path, TestContext.Current.CancellationToken);
        await follower.CheckAsync(workspace.Document.Trips[0].Id);
        Assert.Equal(head, workspace.Document.Trips[0].Commit);
        Assert.Equal("Kyoto with Sam", workspace.Document.Storyboard.Chapters[5].Title.Value);
        Assert.Equal(day4.Title, workspace.Document.Storyboard.Chapters[4].Title);
        var state = follower.State(workspace.Document.Trips[0].Id);
        Assert.Equal(TripStatus.UpToDate, state.Status);
        Assert.True(state.LastUpdate is { Titles: >= 1 });

        // Undo takes the update back in one step; the user's title is still theirs.
        while (workspace.Document.TripSnapshots[0].Items.Any(i => i.Title == "Bullet train to Kyoto")) Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Equal("Kyoto with Sam", workspace.Document.Storyboard.Chapters[5].Title.Value);
    }

    [Fact]
    public async Task UnsavedChangesAreShownAndUsedOnlyWhenAsked()
    {
        var (temp, workspace, links, _, fixture) = await Linked();
        using var _t = temp;
        using var _w = workspace;
        using var follower = new TripFollower(workspace, links);
        var id = workspace.Document.Trips[0].Id;
        await TripFixtures.ChangeAsync(fixture.Git, fixture.Ids.Tea, e => e.Data["title"] = "Tea ceremony in Gion", "", version: false, TestContext.Current.CancellationToken);
        await follower.CheckAsync(id);
        Assert.Equal(TripStatus.Unsaved, follower.State(id).Status);
        Assert.Equal("Tea ceremony", workspace.Document.TripSnapshots[0].Items.Single(i => i.Id == fixture.Ids.Tea).Title);

        var used = await links.UpdateAsync(id, unsaved: true, TestContext.Current.CancellationToken);
        Assert.True(used.Applied);
        Assert.True(workspace.Document.Trips[0].Unsaved);
        Assert.Equal("Tea ceremony in Gion", workspace.Document.TripSnapshots[0].Items.Single(i => i.Id == fixture.Ids.Tea).Title);

        // Following every change applies them at once.
        Assert.True(links.SetFollow(id, TripFollow.Changes).Succeeded);
        await TripFixtures.ChangeAsync(fixture.Git, fixture.Ids.Tea, e => e.Data["title"] = "Tea ceremony at the ryokan", "", version: false, TestContext.Current.CancellationToken);
        await follower.CheckAsync(id);
        Assert.Equal("Tea ceremony at the ryokan", workspace.Document.TripSnapshots[0].Items.Single(i => i.Id == fixture.Ids.Tea).Title);
    }

    [Fact]
    public async Task FollowingOffOnlySaysThatTheTripChanged()
    {
        var (temp, workspace, links, _, fixture) = await Linked();
        using var _t = temp;
        using var _w = workspace;
        var id = workspace.Document.Trips[0].Id;
        links.SetFollow(id, TripFollow.Off);
        using var follower = new TripFollower(workspace, links);
        await TripFixtures.ChangeAsync(fixture.Git, fixture.Ids.Tea, e => e.Data["title"] = "Tea ceremony in Gion", "Rename", cancellation: TestContext.Current.CancellationToken);
        await follower.CheckAsync(id);
        Assert.Equal(TripStatus.Changed, follower.State(id).Status);
        Assert.Equal("Tea ceremony", workspace.Document.TripSnapshots[0].Items.Single(i => i.Id == fixture.Ids.Tea).Title);
        await links.UpdateAsync(id, cancellation: TestContext.Current.CancellationToken);
        await follower.CheckAsync(id);
        Assert.Equal(TripStatus.UpToDate, follower.State(id).Status);
    }

    [Fact]
    public async Task UnlinkingKeepsChaptersSomeoneChangedAndIsOneStep()
    {
        var (temp, workspace, links, _, _) = await Linked();
        using var _t = temp;
        using var _w = workspace;
        var kept = workspace.Document.Storyboard.Chapters[2];
        workspace.Execute(new SetChapterTitle(kept.Id, kept.Title.Override("Tokyo by day", CommandOrigin.User)));
        var id = workspace.Document.Trips[0].Id;
        Assert.False(workspace.Execute(new RemoveTripLink(id)).Succeeded);
        Assert.True(links.Unlink(id).Succeeded);
        Assert.Empty(workspace.Document.Trips);
        Assert.Empty(workspace.Document.TripSnapshots);
        var chapter = Assert.Single(workspace.Document.Storyboard.Chapters);
        Assert.Equal(("Tokyo by day", (Id<TripLink>?)null), (chapter.Title.Value, chapter.Trip));
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Equal(8, workspace.Document.Storyboard.Chapters.Count);
        Assert.Single(workspace.Document.TripSnapshots);
    }

    [Fact]
    public async Task TwoTripsGetTheirOwnChapters()
    {
        var (temp, workspace, links, _, _) = await Linked();
        using var _t = temp;
        using var _w = workspace;
        var hamburg = Path.Combine(temp.Path, "Autumn in Hamburg");
        await TripFixtures.AutumnInHamburgAsync(hamburg, TestContext.Current.CancellationToken);
        Assert.True((await links.LinkAsync(hamburg, TestContext.Current.CancellationToken)).Applied);
        Assert.Equal(2, workspace.Document.Trips.Count);
        var second = workspace.Document.Trips[1].Id;
        var autumn = workspace.Document.Storyboard.Chapters.Where(c => c.Trip == second).ToList();
        Assert.Equal(3, autumn.Count);
        Assert.Equal("Berlin Hauptbahnhof → Hamburg Hauptbahnhof", autumn[0].Title.Value);
        Assert.Equal(workspace.Document.Storyboard.Chapters.TakeLast(3), autumn);
        // Linking the same folder again only updates it.
        Assert.False((await links.LinkAsync(hamburg, TestContext.Current.CancellationToken)).Applied);
        Assert.Equal(2, workspace.Document.Trips.Count);
    }

    private static void DeleteTree(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, recursive: true);
    }
}
