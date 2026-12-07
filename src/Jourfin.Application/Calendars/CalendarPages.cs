using Jourfin.Application.Templates;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Templates;
using NodaTime;

namespace Jourfin.Application.Calendars;

/// <summary>
/// The pages of a calendar (OUTPUTS.md §4a, T11): a cover, then a page per month or per week from the calendar
/// templates. The person chooses the photos of each month; Jourfin keeps them with their month when the layout changes
/// and never guesses which photo suits which month. Nothing here needs a time or a place: photos without either are
/// placed where the person puts them.
/// </summary>
public static class CalendarPages
{
    /// <summary>The month template for a page shape.</summary>
    /// <param name="production">The calendar.</param>
    public static string MonthTemplate(Production production) => Wide(production) ? "jourfin.pages.calendar-month-wide" : "jourfin.pages.calendar-month";

    /// <summary>The week template for a page shape.</summary>
    /// <param name="production">The calendar.</param>
    public static string WeekTemplate(Production production) => Wide(production) ? "jourfin.pages.calendar-week-wide" : "jourfin.pages.calendar-week";

    private static bool Wide(Production production) => production.PageSize.Width > production.PageSize.Height * 1.05;

    /// <summary>
    /// The weeks a month's pages show: those whose first day lies in the month, and for the calendar's first month also
    /// the week that holds its first day, so no day of the calendar is missing.
    /// </summary>
    /// <param name="month">The month.</param>
    /// <param name="weekStart">The first day of a week.</param>
    /// <param name="first">Whether it is the calendar's first month.</param>
    public static IReadOnlyList<LocalDate> Weeks(YearMonth month, IsoDayOfWeek weekStart, bool first)
    {
        var day1 = month.OnDayOfMonth(1);
        var start = day1.PlusDays(-(((int)day1.DayOfWeek - (int)weekStart + 7) % 7));
        var weeks = new List<LocalDate>();
        for (var w = start; w.ToYearMonth() <= month; w = w.PlusDays(7))
        {
            if (w.ToYearMonth() == month || first) weeks.Add(w);
        }
        return weeks;
    }

    /// <summary>The photos of each month as the calendar has them now, in page order; the cover's under no month.</summary>
    /// <param name="production">The calendar.</param>
    public static Dictionary<YearMonth, List<Id<MediaItem>>> Photos(Production production)
    {
        var photos = new Dictionary<YearMonth, List<Id<MediaItem>>>();
        foreach (var page in production.Pages)
        {
            var month = page.Month ?? page.Week?.ToYearMonth();
            if (month is null || page.Template == "jourfin.pages.calendar-cover") continue;
            if (!photos.TryGetValue(month.Value, out var list)) photos[month.Value] = list = [];
            foreach (var media in page.Elements.OfType<MediaElement>().Select(e => e.Media).OfType<Id<MediaItem>>())
            {
                if (!list.Contains(media)) list.Add(media);
            }
        }
        return photos;
    }

    /// <summary>The cover's photo, if it has one.</summary>
    /// <param name="production">The calendar.</param>
    public static Id<MediaItem>? CoverPhoto(Production production) =>
        production.Pages.FirstOrDefault(p => p.Template == "jourfin.pages.calendar-cover")?.Elements.OfType<MediaElement>().Select(e => e.Media).FirstOrDefault(m => m is not null);

    /// <summary>
    /// "Spread the chosen photos over the months": in the order given, as evenly as they go, the first months getting one
    /// more when they do not divide.
    /// </summary>
    /// <param name="photos">The photos, in the person's order.</param>
    /// <param name="months">The months.</param>
    public static Dictionary<YearMonth, List<Id<MediaItem>>> Spread(IReadOnlyList<Id<MediaItem>> photos, IReadOnlyList<YearMonth> months)
    {
        var result = months.ToDictionary(m => m, _ => new List<Id<MediaItem>>());
        if (months.Count == 0) return result;
        var at = 0;
        for (var i = 0; i < months.Count; i++)
        {
            var take = photos.Count / months.Count + (i < photos.Count % months.Count ? 1 : 0);
            result[months[i]].AddRange(photos.Skip(at).Take(take));
            at += take;
        }
        return result;
    }

    /// <summary>
    /// All pages of a calendar for its settings: the cover, then each month's page (its photos, up to three) or each
    /// week's page (the month's photos taken in turn, one a week). Page ids are kept for pages that stay.
    /// </summary>
    /// <param name="catalog">The templates.</param>
    /// <param name="project">The project.</param>
    /// <param name="production">The calendar, with its settings.</param>
    /// <param name="photos">The photos of each month.</param>
    /// <param name="cover">The cover's photo.</param>
    public static ValueList<Page> Build(TemplateCatalog catalog, Project project, Production production, IReadOnlyDictionary<YearMonth, List<Id<MediaItem>>> photos, Id<MediaItem>? cover)
    {
        var settings = production.Calendar ?? throw new ArgumentException("Not a calendar.", nameof(production));
        var library = project.Library.ToDictionary(m => m.Id);
        IReadOnlyList<MediaItem> Items(IEnumerable<Id<MediaItem>> ids) => [.. ids.Select(id => library.GetValueOrDefault(id)).OfType<MediaItem>()];
        var old = production.Pages;
        Id<Page> Keep(Func<Page, bool> same) => old.FirstOrDefault(same)?.Id ?? Id<Page>.New();
        var months = settings.AllMonths.ToList();
        var pages = new List<Page>();
        var working = production with { Pages = [] };

        Page Add(Page page, string template, IReadOnlyList<MediaItem> candidates)
        {
            var built = PageLayouts.Build(catalog, project, working with { Pages = [.. pages, page] }, page, template, candidates)?.Page ?? page;
            pages.Add(built);
            return built;
        }

        Add(new Page { Id = Keep(p => p.Template == "jourfin.pages.calendar-cover"), Month = settings.Start }, "jourfin.pages.calendar-cover", Items(cover is { } c ? [c] : []));
        for (var i = 0; i < months.Count; i++)
        {
            var month = months[i];
            var mine = photos.TryGetValue(month, out var list) ? list : [];
            if (settings.Layout == CalendarLayout.Month)
            {
                Add(new Page { Id = Keep(p => p.Month == month && p.Week is null && p.Template != "jourfin.pages.calendar-cover"), Month = month }, MonthTemplate(production), Items(mine.Take(3)));
                continue;
            }
            var weeks = Weeks(month, settings.WeekStart, first: i == 0);
            for (var w = 0; w < weeks.Count; w++)
            {
                var week = weeks[w];
                // One photo a week, the month's photos in turn; a month with fewer photos than weeks repeats none.
                var photo = w < mine.Count ? new[] { mine[w] } : [];
                Add(new Page { Id = Keep(p => p.Week == week), Month = month, Week = week }, WeekTemplate(production), Items(photo));
            }
        }
        return [.. pages];
    }
}
