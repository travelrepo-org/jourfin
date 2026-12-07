using System.Globalization;
using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Templates;

/// <summary>
/// The bindings a page sees (TEMPLATES.md §3): trip, chapter, page, production, statistics and, per slot, media. Built
/// from the project alone; distances and track statistics come from the caller, who has the tracks. Without a trip the
/// trip's fields are empty, never invented.
/// </summary>
public static class Bindings
{
    /// <summary>The scopes a binding may start with; any other name in an expression is a parameter.</summary>
    public static IReadOnlySet<string> Scopes { get; } = new HashSet<string>(StringComparer.Ordinal) { "trip", "chapter", "page", "media", "production", "stats", "track" };

    /// <summary>Whether a name is a binding rather than a parameter.</summary>
    /// <param name="name">Such as <c>chapter.title</c> or <c>gap</c>.</param>
    public static bool IsBinding(string name) => name.IndexOf('.') is var dot and > 0 && Scopes.Contains(name[..dot]);

    /// <summary>The bindings of a page.</summary>
    /// <param name="project">The project.</param>
    /// <param name="production">The production.</param>
    /// <param name="chapter">The page's chapter, if any.</param>
    /// <param name="pageNumber">The page's number, from 1.</param>
    /// <param name="pageCount">How many pages the production has.</param>
    /// <param name="month">The page's month, for calendars.</param>
    /// <param name="extra">More values, such as <c>chapter.distance_km</c> and <c>track.*</c> from the tracks.</param>
    /// <param name="week">The first day of the page's week, for calendars with week pages.</param>
    public static BindingScope For(Project project, Production production, Chapter? chapter, int pageNumber, int pageCount, YearMonth? month = null, IEnumerable<KeyValuePair<string, object?>>? extra = null, LocalDate? week = null)
    {
        // A calendar names its months in its own language.
        var culture = Culture(production.Calendar?.Locale ?? project.Language);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var trip = chapter?.Trip is { } link ? project.TripSnapshots.FirstOrDefault(t => t.Id == link) : project.TripSnapshots.FirstOrDefault();
        if (trip is not null)
        {
            values["trip.title"] = trip.Title;
            values["trip.start"] = trip.Start;
            values["trip.end"] = trip.End;
            values["trip.timezone"] = trip.Zone;
            values["trip.people"] = trip.People.Select(p => p.Name).ToList();
            values["trip.days_count"] = trip.Start is { } s && trip.End is { } e ? (double)(Period.Between(s, e, PeriodUnits.Days).Days + 1) : null;
        }
        values["trip.countries"] = new List<string>();
        if (chapter is not null)
        {
            values["chapter.title"] = chapter.Title.Value;
            var days = chapter.Span.Value.Days;
            if (days.Count > 0)
            {
                values["chapter.date"] = days[0];
                values["chapter.date_end"] = days[^1];
                if (trip?.Start is { } start) values["chapter.day_number"] = (double)(Period.Between(start, days[0], PeriodUnits.Days).Days + 1);
                var places = trip?.Places.ToDictionary(p => p.Id) ?? [];
                values["chapter.places"] = trip?.Days.Where(d => days.Contains(d.Date)).SelectMany(d => d.Items).Select(i => i.Place).OfType<Guid>()
                    .Distinct().Select(id => places.GetValueOrDefault(id)?.Name).OfType<string>().ToList() ?? [];
            }
            values["chapter.media_count"] = (double)chapter.Media.Value.Count;
        }
        values["page.number"] = (double)pageNumber;
        values["page.count"] = (double)pageCount;
        if (month is { } m) values["page.month"] = new LocalDate(m.Year, m.Month, 1);
        if (week is { } w)
        {
            values["page.week"] = w;
            values["page.week_end"] = w.PlusDays(6);
            values["page.week_number"] = (double)NodaTime.Calendars.WeekYearRules.Iso.GetWeekOfWeekYear(w.PlusDays(3));
        }
        if (production.Calendar is { } cal) values["production.year"] = (double)cal.Start.Year;
        values["production.title"] = production.Title;
        values["production.kind"] = production.Kind.Value;
        values["production.page_size"] = production.Unit == PageUnit.Pixels
            ? $"{production.PageSize.Width:0} × {production.PageSize.Height:0} px"
            : $"{production.PageSize.Width.ToString("0.#", culture)} × {production.PageSize.Height.ToString("0.#", culture)} mm";
        values["stats.photos"] = (double)project.Library.Count(x => x.Kind == MediaKind.Photo);
        values["stats.nights"] = (double)project.TripSnapshots.Sum(t => t.Stays.Sum(s => s.Nights.Count));
        values["stats.flights"] = (double)project.TripSnapshots.Sum(t => t.Legs.Count(l => l.Kind == "flight"));
        values["stats.countries_count"] = 0d;
        foreach (var (k, v) in extra ?? []) values[k] = v;
        return new BindingScope(values, culture);
    }

    /// <summary>The bindings of one media item, for texts that describe it (a caption next to a photo).</summary>
    /// <param name="project">The project.</param>
    /// <param name="item">The item.</param>
    public static IEnumerable<KeyValuePair<string, object?>> Media(Project project, MediaItem item)
    {
        yield return new("media.caption", item.Caption);
        yield return new("media.alt", item.Alt);
        yield return new("media.camera", item.Camera);
        yield return new("media.provenance", item.Position is { } p ? p.Provenance.ToString().ToLowerInvariant() : null);
        var place = item.Position?.From is { } from ? project.TripSnapshots.SelectMany(t => t.Places).FirstOrDefault(x => x.Id == from)?.Name : null;
        yield return new("media.place_name", place);
        // The time the camera showed, in the zone of the trip that day: never converted to this computer's zone.
        object? local = item.Taken switch
        {
            { Instant: { } at } when project.TripSnapshots.FirstOrDefault()?.Zone is { } zone && DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) is { } tz => at.InZone(tz),
            { Wall: { } wall } => wall.Date,
            _ => null,
        };
        yield return new("media.taken_local", local);
    }

    /// <summary>The culture for a project language: German and English, else the invariant culture.</summary>
    /// <param name="language">Such as <c>de</c>.</param>
    public static CultureInfo Culture(string language) => language switch
    {
        "de" => CultureInfo.GetCultureInfo("de-DE"),
        "en" => CultureInfo.GetCultureInfo("en-GB"),
        _ => CultureInfo.InvariantCulture,
    };

    /// <summary>A template's parameters with their defaults, overridden by the page's values.</summary>
    /// <param name="template">The template.</param>
    /// <param name="page">The page's values, as <see cref="Page.TemplateParams"/>.</param>
    public static IEnumerable<KeyValuePair<string, object?>> Parameters(PageTemplate template, IEnumerable<UnknownField> page)
    {
        var given = page.Where(f => f.Value is UnknownScalar).ToDictionary(f => f.Key, f => ((UnknownScalar)f.Value).Value, StringComparer.Ordinal);
        foreach (var (name, parameter) in template.Parameters)
        {
            var text = given.TryGetValue(name, out var v) ? v : parameter.Default;
            object? value = parameter.Type switch
            {
                "boolean" => text == "true",
                "number" when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
                _ => text,
            };
            yield return new(name, value);
        }
    }
}
