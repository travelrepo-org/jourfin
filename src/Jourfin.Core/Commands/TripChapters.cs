using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Core.Commands;

/// <summary>
/// Chapters per trip day (GEO.md §7): one chapter per day of a linked trip, in the trip's zone, titled from the
/// day's places. Everything here is a suggestion. A chapter the user merged, split, renamed or filled keeps what
/// they did; only values nobody overrode follow the trip.
/// </summary>
public static class TripChapters
{
    /// <summary>The reason shown for a chapter's suggested title and days.</summary>
    public const string Reason = "Suggestion.ChapterFromTripDay";

    /// <summary>
    /// The commands that make the storyboard follow a snapshot: new chapters for days no chapter of the trip
    /// covers, new title and day suggestions for the trip's chapters, and the removal of chapters nobody touched
    /// whose days are no longer in the trip. Empty when the storyboard already follows.
    /// </summary>
    /// <param name="document">The project, with the snapshot already set or not.</param>
    /// <param name="snapshot">The trip's snapshot.</param>
    /// <param name="newId">Makes ids for new chapters.</param>
    public static ValueList<DocumentCommand> Follow(Project document, TripSnapshot snapshot, Func<Id<Chapter>>? newId = null)
    {
        newId ??= Id<Chapter>.New;
        var commands = new List<DocumentCommand>();
        var mine = document.Storyboard.Chapters.Where(c => c.Trip == snapshot.Id).ToList();
        var days = snapshot.Days.Select(d => d.Date).ToHashSet();

        // Chapters nobody touched whose days all left the trip go; any other chapter stays.
        foreach (var chapter in mine.Where(c => c.Span.Value.Days.Count > 0 && c.Span.Value.Days.All(d => !days.Contains(d)) && Untouched(c)).ToList())
        {
            commands.Add(new RemoveChapter(chapter.Id));
            mine.Remove(chapter);
        }

        // New suggestions for the rest: the title from the days it covers.
        var proposals = new List<ChapterProposal>();
        foreach (var chapter in mine)
        {
            var covered = chapter.Span.Value.Days.Where(days.Contains).ToList();
            if (covered.Count == 0) continue;
            var title = Title(snapshot, covered);
            if (chapter.Title.Suggestion?.Value == title) continue;
            proposals.Add(new ChapterProposal(chapter.Id, Title: new Suggestion<string>(title, SuggestionBasis.Trip, 0.8, Reason)));
        }
        if (proposals.Count > 0) commands.Add(new ApplySuggestions(proposals.ToValueList()));

        // One new chapter for each day no chapter of the trip covers, in day order among the trip's chapters.
        var taken = mine.SelectMany(c => c.Span.Value.Days).ToHashSet();
        var order = mine.Select(c => (First: c.Span.Value.Days.Count > 0 ? c.Span.Value.Days.Min() : LocalDate.MaxIsoValue, c.Id)).ToList();
        var afterTrip = NextAfter(document, mine);
        foreach (var day in snapshot.Days.Where(d => !taken.Contains(d.Date)))
        {
            var title = Title(snapshot, [day.Date]);
            var chapter = new Chapter
            {
                Id = newId(),
                Title = Suggested<string>.Of(new Suggestion<string>(title, SuggestionBasis.Trip, 0.8, Reason)),
                Span = Suggested<ChapterSpan>.Of(new Suggestion<ChapterSpan>(new ChapterSpan([day.Date]), SuggestionBasis.Trip, 0.9, Reason)),
                Trip = snapshot.Id,
            };
            var before = order.Where(o => o.First > day.Date).OrderBy(o => o.First).Select(o => (Id<Chapter>?)o.Id).FirstOrDefault() ?? afterTrip;
            commands.Add(new AddChapter(chapter, before));
            order.Add((day.Date, chapter.Id));
        }
        return commands.ToValueList();
    }

    /// <summary>The chapter after the trip's last one, so new days go at the end of the trip's chapters; null for the end.</summary>
    private static Id<Chapter>? NextAfter(Project document, List<Chapter> mine)
    {
        if (mine.Count == 0) return null;
        var chapters = document.Storyboard.Chapters;
        var last = chapters.Select((c, i) => (c, i)).Last(x => mine.Contains(x.c)).i;
        return last + 1 < chapters.Count ? chapters[last + 1].Id : null;
    }

    private static bool Untouched(Chapter c) =>
        !c.Title.IsOverridden && !c.Span.IsOverridden && !c.Media.IsOverridden && !c.Region.IsOverridden && c.Media.Value.Count == 0 && c.Notes.Length == 0 && c.Extensions.IsEmpty;

    /// <summary>
    /// A title for days of a trip, from their places: where the journey goes (first departure to last arrival) when
    /// the days travel somewhere else, otherwise the first two places visited, otherwise where the night is spent,
    /// otherwise the trip's title.
    /// </summary>
    /// <param name="snapshot">The trip.</param>
    /// <param name="days">The days, in any order.</param>
    public static string Title(TripSnapshot snapshot, IReadOnlyCollection<LocalDate> days)
    {
        var places = snapshot.Places.ToDictionary(p => p.Id, p => p.Name);
        var items = snapshot.Days.Where(d => days.Contains(d.Date)).OrderBy(d => d.Date).SelectMany(d => d.Items).ToList();
        var ids = items.Select(i => i.Id).ToHashSet();
        var legs = snapshot.Legs.Where(l => ids.Contains(l.Id)).OrderBy(l => l.Start ?? Instant.MaxValue).ToList();
        if (legs.Count > 0 && legs[0].From != legs[^1].To && places.TryGetValue(legs[0].From, out var from) && places.TryGetValue(legs[^1].To, out var to))
        {
            return $"{from} → {to}";
        }
        var stays = snapshot.Stays.Select(s => s.Id).ToHashSet();
        var visited = items.Where(i => !stays.Contains(i.Id) && legs.All(l => l.Id != i.Id) && i.Place is not null)
            .Select(i => places.GetValueOrDefault(i.Place!.Value)).OfType<string>().Distinct().Take(2).ToList();
        if (visited.Count > 0) return string.Join(" · ", visited);
        var night = days.Min();
        if (snapshot.Stays.FirstOrDefault(s => s.Nights.Contains(night)) is { } stay && places.TryGetValue(stay.Place, out var bed)) return bed;
        return snapshot.Title;
    }
}
