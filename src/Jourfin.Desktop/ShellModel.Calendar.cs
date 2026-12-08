using Jourfin.Application.Calendars;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>
/// Calendars (T11): settings that rebuild the pages and keep each month's photos, photos given to months by hand, and
/// "spread these photos over the months". Nothing guesses which photo suits which month.
/// </summary>
public sealed partial class ShellModel
{
    /// <summary>The open production, when it is a calendar.</summary>
    public Production? OpenCalendar => OpenProduction is { Kind.Value: "calendar", Calendar: not null } p ? p : null;

    /// <summary>The trip the month strip shows the library of; null for all photos.</summary>
    public Guid? CalendarTrip { get; set; }

    /// <summary>Rebuilds a calendar's pages for its settings, keeping the photos of each month and the cover's photo.</summary>
    /// <param name="calendar">The calendar as it is to be.</param>
    /// <param name="photos">The photos per month; null keeps those it has.</param>
    /// <param name="label">The undo step's label.</param>
    private bool Rebuild(Production calendar, Dictionary<YearMonth, List<Id<MediaItem>>>? photos, string label)
    {
        if (Workspace is not { ReadOnly: false } w) return false;
        var before = w.Document.Productions.First(p => p.Id == calendar.Id);
        var pages = CalendarPages.Build(Templates, w.Document, calendar, photos ?? CalendarPages.Photos(before), CalendarPages.CoverPhoto(before));
        var commands = new List<DocumentCommand>();
        if (calendar with { Pages = before.Pages } != before) commands.Add(new UpdateProduction(calendar));
        commands.Add(new SetProductionPages(calendar.Id, pages));
        var ok = Run(new CommandGroup(label, [.. commands]));
        if (ok && OpenPage is { } open && !pages.Any(p => p.Id == open.Id)) OpenPageInEditor(pages.Skip(1).FirstOrDefault()?.Id.Value ?? pages[0].Id.Value);
        Refresh();
        return ok;
    }

    /// <summary>Changes the open calendar's settings (year, layout, week start, week numbers, language) and rebuilds its pages.</summary>
    /// <param name="change">The change.</param>
    public bool SetCalendar(Func<CalendarSettings, CalendarSettings> change) =>
        OpenCalendar is { } c && Rebuild(c with { Calendar = change(c.Calendar!) }, null, "Command.CalendarSettings");

    /// <summary>The photos of each month of the open calendar.</summary>
    public IReadOnlyDictionary<YearMonth, List<Id<MediaItem>>> CalendarPhotos() => OpenCalendar is { } c ? CalendarPages.Photos(c) : new Dictionary<YearMonth, List<Id<MediaItem>>>();

    /// <summary>Gives a photo to a month (taking it from another month that had it); a month shows up to three.</summary>
    /// <param name="media">The photo.</param>
    /// <param name="month">The month.</param>
    public bool AssignToMonth(Guid media, YearMonth month)
    {
        if (OpenCalendar is not { } c) return false;
        var photos = CalendarPages.Photos(c);
        var id = new Id<MediaItem>(media);
        foreach (var list in photos.Values) list.Remove(id);
        if (!photos.TryGetValue(month, out var mine)) photos[month] = mine = [];
        mine.Add(id);
        if (mine.Count > 3) mine.RemoveAt(0);
        return Rebuild(c, photos, "Command.AssignToMonth");
    }

    /// <summary>Takes a photo off a month; it stays in the library.</summary>
    /// <param name="media">The photo.</param>
    /// <param name="month">The month.</param>
    public bool RemoveFromMonth(Guid media, YearMonth month)
    {
        if (OpenCalendar is not { } c) return false;
        var photos = CalendarPages.Photos(c);
        if (!photos.TryGetValue(month, out var mine) || !mine.Remove(new Id<MediaItem>(media))) return false;
        return Rebuild(c, photos, "Command.AssignToMonth");
    }

    /// <summary>
    /// The photos the month strip offers: the library, or one trip's photos (those in its chapters), in time order where
    /// they have a time, else in the library's order.
    /// </summary>
    public IReadOnlyList<MediaItem> CalendarCandidates()
    {
        if (Workspace?.Document is not { } d) return [];
        IEnumerable<MediaItem> items = d.Library.Where(m => m.Kind == MediaKind.Photo);
        if (CalendarTrip is { } trip)
        {
            var chapters = d.Storyboard.Chapters.Where(c => c.Trip?.Value == trip).SelectMany(c => c.Media.Value).ToHashSet();
            items = items.Where(m => chapters.Contains(m.Id));
        }
        var list = items.ToList();
        return [.. list.Select((m, i) => (m, i)).OrderBy(x => x.m.Taken?.Instant is null ? 1 : 0).ThenBy(x => x.m.Taken?.Instant).ThenBy(x => x.i).Select(x => x.m)];
    }

    /// <summary>"Spread these photos over the months": the photos in their order, as evenly as they go, up to three a month.</summary>
    /// <param name="media">The photos; null takes the month strip's photos.</param>
    public bool SpreadOverMonths(IReadOnlyList<Guid>? media = null)
    {
        if (OpenCalendar is not { } c) return false;
        var ids = (media ?? [.. CalendarCandidates().Select(m => m.Id.Value)]).Select(x => new Id<MediaItem>(x)).ToList();
        var months = c.Calendar!.AllMonths.ToList();
        // Up to three a month: more would not show on a month page.
        if (ids.Count > months.Count * 3)
        {
            var step = (double)ids.Count / (months.Count * 3);
            ids = [.. Enumerable.Range(0, months.Count * 3).Select(i => ids[(int)Math.Floor(i * step)])];
        }
        return Rebuild(c, CalendarPages.Spread(ids, months), "Command.SpreadOverMonths");
    }
}
