using Jourfin.Application.Story;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format.Container;
using Jourfin.Media;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using NodaTime;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Story;

/// <summary>Suggested chapter photos, the storyboard's commands and the first draft (T05).</summary>
public sealed class StoryboardTests
{
    private static readonly (string Name, double Lat, double Lon)[] Spots =
    [
        ("Senso-ji", 35.7148, 139.7967), ("Tokyo Tower", 35.6586, 139.7454), ("Nikko Toshogu", 36.7581, 139.5989), ("Kegon Falls", 36.7383, 139.5014),
        ("Fushimi Inari Taisha", 34.9671, 135.7727), ("Arashiyama Bamboo Grove", 35.0170, 135.6713), ("Nara Park", 34.6851, 135.8430), ("Dotonbori", 34.6687, 135.5013),
    ];

    /// <summary>
    /// The sample trip's days from Tokyo to Osaka with six photos each at different hours and places, and a burst of three
    /// near-identical photos on the Kyoto day. Features stand in for thumbnails: sharpness varies, the burst shares a hash.
    /// </summary>
    private static (Project Project, Func<MediaItem, PhotoFeatures?> Features) Trip()
    {
        var project = Japan() with { Library = [], Storyboard = Storyboard.Empty, Productions = [] };
        var places = Spots.Select((s, i) => new TripPlace(IdOf<TripLink>(0x5100 + i).Value, s.Name, null, s.Lat, s.Lon, "Asia/Tokyo")).ToValueList();
        var days = Enumerable.Range(0, 6).Select(d => new TripDay(new LocalDate(2027, 4, 3 + d), [])).ToValueList();
        var snapshot = new TripSnapshot
        {
            Id = IdOf<TripLink>(4),
            Title = "Spring in Japan",
            Start = new LocalDate(2027, 4, 3),
            End = new LocalDate(2027, 4, 8),
            Zone = "Asia/Tokyo",
            Places = places,
            Days = days,
        };
        var media = new List<MediaItem>();
        var features = new Dictionary<Id<MediaItem>, PhotoFeatures>();
        var n = 0x5200;
        for (var d = 0; d < 6; d++)
        {
            for (var k = 0; k < 6; k++)
            {
                var spot = Spots[(d + k / 3) % Spots.Length];
                var at = new LocalDateTime(2027, 4, 3 + d, 8 + k * 2, 10).InZoneLeniently(DateTimeZoneProviders.Tzdb["Asia/Tokyo"]).ToInstant();
                var item = Photo(n, project.Sources[0].Id, $"DSC0{n:X}.JPG", null) with
                {
                    Taken = new CaptureTime(null, null, at, TimeConfidence.Exact, TimeBasis.Utc),
                    Position = new TimelinePosition(spot.Lat + k * 0.001, spot.Lon, null, Provenance.Measured, 10),
                    Rating = k == 4 ? 4 : 0,
                };
                media.Add(item);
                features[item.Id] = new PhotoFeatures(100 + 37 * ((n * 7) % 11), (ulong)n * 0x9E3779B97F4A7C15UL);
                n++;
            }
        }
        // The burst on the Kyoto day: three photos a second apart that look the same, the sharpest of the day.
        var burstAt = new LocalDateTime(2027, 4, 5, 13, 0).InZoneLeniently(DateTimeZoneProviders.Tzdb["Asia/Tokyo"]).ToInstant();
        for (var b = 0; b < 3; b++)
        {
            var item = Photo(0x5300 + b, project.Sources[0].Id, $"BURST{b}.JPG", null) with
            {
                Taken = new CaptureTime(null, null, burstAt + Duration.FromSeconds(b), TimeConfidence.Exact, TimeBasis.Utc),
                Position = new TimelinePosition(34.9671, 135.7727, null, Provenance.Measured, 10),
            };
            media.Add(item);
            features[item.Id] = new PhotoFeatures(5000 + b, 0xF0F0F0F0F0F0F0F0UL ^ (ulong)b);
        }
        project = project with { Library = [.. media], TripSnapshots = [snapshot] };
        foreach (var command in TripChapters.Follow(project, snapshot, () => Id<Chapter>.New())) project = command.Apply(project).Document;
        return (project, m => features.TryGetValue(m.Id, out var f) ? f : null);
    }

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
    public void EachDayGetsThreeToSixSuggestedPhotosWithTheirReasonsAndOnlyOneOfABurst()
    {
        var (project, features) = Trip();
        Assert.Equal(6, project.Storyboard.Chapters.Count);
        project = Run(project, ChapterPhotos.Rebuild(project, features, new SuggestionOptions()));
        var zones = ChapterPhotos.Zones(project);
        foreach (var chapter in project.Storyboard.Chapters)
        {
            Assert.InRange(chapter.Media.Value.Count, 3, 6);
            Assert.False(chapter.Media.IsOverridden);
            Assert.Equal(ChapterPhotos.Reason, chapter.Media.Suggestion!.ReasonKey);
            var scored = ChapterPhotos.Score(project, chapter, zones, features, new SuggestionOptions());
            Assert.All(scored.Where(s => s.Picked), s => Assert.Contains(s.Reasons, r => r.Key is "Reason.Place" or "Reason.Sharp" or "Reason.Rated"));
            Assert.All(scored.Where(s => s.Picked), s => Assert.Contains(s.Reasons, r => r.Key.StartsWith("Reason.Morning", StringComparison.Ordinal) || r.Key is "Reason.Afternoon" or "Reason.Evening" or "Reason.Night"));
            // The rest are candidates, none of them chosen twice.
            Assert.Empty(chapter.Candidates.Intersect(chapter.Media.Value));
        }
        var kyoto = project.Storyboard.Chapters[2];
        Assert.Single(kyoto.Media.Value, m => project.Library.First(x => x.Id == m).Name.StartsWith("BURST", StringComparison.Ordinal));
        var burst = ChapterPhotos.Score(project, kyoto, zones, features, new SuggestionOptions()).Where(s => s.Item.Name.StartsWith("BURST", StringComparison.Ordinal) && !s.Picked);
        Assert.All(burst, s => Assert.Contains(s.Reasons, r => r.Key == "Reason.LikeAnother"));
        // A rated photo carries its stars as a reason.
        Assert.Contains(ChapterPhotos.Score(project, project.Storyboard.Chapters[0], zones, features, new SuggestionOptions()), s => s.Reasons.Contains(new PhotoReason("Reason.Rated", "4")));
    }

    [Fact]
    public void WhatThePersonRemovedRenamedOrMovedSurvivesRebuildingTheSuggestions()
    {
        var (project, features) = Trip();
        project = Run(project, ChapterPhotos.Rebuild(project, features, new SuggestionOptions()));
        var first = project.Storyboard.Chapters[0];
        var second = project.Storyboard.Chapters[1];
        var removed = first.Media.Value[0];
        var moved = first.Media.Value[1];
        project = Run(project,
        [
            new SetChapterMedia(first.Id, first.Media.Value.Where(m => m != removed).ToValueList()),
            new RenameChapter(second.Id, "Day trip to Nikko"),
            new MoveMediaToChapter(moved, first.Id, second.Id, second.Media.Value[0]),
        ]);
        project = Run(project, ChapterPhotos.Rebuild(project, features, new SuggestionOptions(PerChapter: 6, Variety: false)));
        first = project.Storyboard.Chapters[0];
        second = project.Storyboard.Chapters[1];
        Assert.DoesNotContain(removed, first.Media.Value);
        Assert.DoesNotContain(moved, first.Media.Value);
        Assert.Equal(moved, second.Media.Value[0]);
        Assert.Equal("Day trip to Nikko", second.Title.Value);
        Assert.True(first.Media.IsOverridden);
        // The rebuild's own proposal is kept as history, so "use the suggestion" can bring it back.
        Assert.Equal(6, first.Media.Suggestion!.Value.Count);
        // A rebuild cannot set a chapter's photos itself.
        Assert.NotEmpty(new SetChapterMedia(first.Id, []) { Origin = CommandOrigin.Rebuild }.Validate(project));
        Assert.Contains(moved, ChapterPhotos.Unsorted(project).Select(m => m.Id).Concat(second.Media.Value));
    }

    [Fact]
    public void ChaptersMergeAndSplitAndBothUndo()
    {
        var (project, features) = Trip();
        project = Run(project, ChapterPhotos.Rebuild(project, features, new SuggestionOptions()));
        var (a, b) = (project.Storyboard.Chapters[3], project.Storyboard.Chapters[4]);
        var merge = new MergeChapters(a.Id, b.Id);
        var applied = merge.Apply(project);
        var merged = applied.Document.Storyboard.Chapters.Single(c => c.Id == a.Id);
        Assert.Equal(5, applied.Document.Storyboard.Chapters.Count);
        Assert.Equal([.. a.Media.Value, .. b.Media.Value], merged.Media.Value);
        Assert.Equal([.. a.Span.Value.Days, .. b.Span.Value.Days], merged.Span.Value.Days);
        var undone = applied.Inverse.Apply(applied.Document).Document;
        Assert.Equal(project.Storyboard.Chapters, undone.Storyboard.Chapters);

        // Split the merged chapter where the second day's photos begin: the days follow the photos.
        var at = a.Media.Value.Count;
        var days = ChapterPhotos.DaysFrom(applied.Document, merged, at);
        Assert.Equal(b.Span.Value.Days, days);
        var split = new SplitChapter(a.Id, at, IdOf<Chapter>(0x5400), "Nara", days);
        Assert.Empty(split.Validate(applied.Document));
        var again = split.Apply(applied.Document);
        var parts = again.Document.Storyboard.Chapters.Where(c => c.Id == a.Id || c.Id == IdOf<Chapter>(0x5400)).ToList();
        Assert.Equal([a.Id, IdOf<Chapter>(0x5400)], parts.Select(c => c.Id));
        Assert.Equal(b.Media.Value, parts[1].Media.Value);
        Assert.Equal(a.Span.Value.Days, parts[0].Span.Value.Days);
        Assert.Equal(applied.Document.Storyboard.Chapters, again.Inverse.Apply(again.Document).Document.Storyboard.Chapters);

        // Confirming takes the suggestions as the person's: they stay, and rebuilding changes nothing but the history.
        var confirmed = new ConfirmChapter(a.Id).Apply(project).Document.Storyboard.Chapters.Single(c => c.Id == a.Id);
        Assert.True(confirmed.Title.IsOverridden && confirmed.Media.IsOverridden && confirmed.Span.IsOverridden);
    }

    [Fact]
    public void TheFirstDraftLaysOutTheBookAndASecondRunKeepsEditedPages()
    {
        var (project, features) = Trip();
        project = Run(project, ChapterPhotos.Rebuild(project, features, new SuggestionOptions()));
        var (commands, book) = FirstDraft.Build(TemplateCatalog.BuiltIn, project, null, "Spring in Japan");
        project = Run(project, commands);
        var pages = project.Productions.Single(p => p.Id == book).Pages;
        Assert.Equal("jourfin.pages.cover", pages[0].Template);
        Assert.Equal("jourfin.pages.trip-summary", pages[^1].Template);
        Assert.Equal(6, pages.Count(p => p.Template == "jourfin.pages.chapter-opener"));
        // Every chosen photo is on a page, in the storyboard's order, and no page has more than four.
        var shown = pages.Where(p => p.Chapter is not null).SelectMany(p => p.Elements.OfType<PhotoElement>().Select(e => e.Media!.Value)).ToList();
        Assert.Equal(project.Storyboard.Chapters.SelectMany(c => c.Media.Value), shown);
        Assert.All(pages, p => Assert.InRange(p.Elements.OfType<PhotoElement>().Count(), 0, 4));
        Assert.All(pages.Where(p => p.Template == "jourfin.pages.chapter-opener"), p => Assert.Contains(p.Elements.OfType<TextElement>(), t => t.ResolvedText?.Length > 0 || t.Text.Length > 0));

        // Someone moves a photo on the second page; a later draft keeps that page and rebuilds the rest the same.
        var edited = pages[1];
        var photo = edited.Elements.OfType<PhotoElement>().First();
        project = Run(project, [new ReplaceElement(photo with { Frame = photo.Frame with { X = photo.Frame.X + 5 } })]);
        Assert.True(project.Productions[0].Pages[1].Edited);
        var (again, same) = FirstDraft.Build(TemplateCatalog.BuiltIn, project, book, "Spring in Japan");
        Assert.Equal(book, same);
        Assert.Empty(again);

        // The storyboard changes: a chapter loses photos; its pages shrink, the edited page stays as it is.
        var last = project.Storyboard.Chapters[^1];
        project = Run(project, [new SetChapterMedia(last.Id, last.Media.Value.Take(1).ToValueList())]);
        (again, _) = FirstDraft.Build(TemplateCatalog.BuiltIn, project, book, "Spring in Japan");
        project = Run(project, again);
        var after = project.Productions[0].Pages;
        Assert.Equal(pages.Count(p => p.Chapter == last.Id && p.Template == "jourfin.pages.photos"), pages.Count - after.Count);
        Assert.DoesNotContain(after, p => p.Chapter == last.Id && p.Template == "jourfin.pages.photos");
        Assert.Equal(project.Productions[0].Pages[1], after.Single(p => p.Id == edited.Id));
    }

    [Fact]
    public async Task ThePileWithoutTimesBuildsADraftInThePersonsOrder()
    {
        using var temp = new TempFolder();
        var file = temp.File("no-times.jourfin");
        FormatSupport.Pack(Path.Combine(Conformance.ConformanceSuite.Fixtures, "no-times"), file);
        var project = (await ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document!;
        var book = project.Productions.Single();
        var (commands, id) = FirstDraft.Build(TemplateCatalog.BuiltIn, project, book.Id, book.Title);
        Assert.Equal(book.Id, id);
        project = Run(project, commands);
        var pages = project.Productions.Single().Pages;
        // The hand-made page stays first; then the draft: cover, each chapter in the person's order, the rest.
        Assert.Equal(book.Pages[0], pages[0]);
        Assert.DoesNotContain(pages, p => p.Template == "jourfin.pages.trip-summary");
        var order = pages.Where(p => p.Template == "jourfin.pages.chapter-opener").Select(p => p.Chapter).ToList();
        Assert.Equal(project.Storyboard.Chapters.Select(c => (Id<Chapter>?)c.Id), order);
        var chosen = project.Storyboard.Chapters.SelectMany(c => c.Media.Value).ToList();
        var drafted = pages.Skip(1).Where(p => p.Template != "jourfin.pages.cover").SelectMany(p => p.Elements.OfType<PhotoElement>().Select(e => e.Media!.Value)).ToList();
        Assert.Equal(chosen, drafted.Take(chosen.Count));
        Assert.Equal(project.Library.Count, drafted.Distinct().Count());
        Assert.All(pages.SelectMany(p => p.Elements.OfType<TextElement>()), t => Assert.DoesNotContain("{{", t.ResolvedText ?? "", StringComparison.Ordinal));
    }
}
