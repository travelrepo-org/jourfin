using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Tracks;
using Jourfin.Templates;
using NodaTime;
using Theme = Jourfin.Templates.Theme;

namespace Jourfin.Application.Templates;

/// <summary>
/// Templates in a project: which ones its productions use and so must travel with the file, bindings with what only the
/// tracks know (distances, track statistics), and building a page from a template as a command.
/// </summary>
public static class PageLayouts
{
    /// <summary>
    /// For <see cref="CommandBus.Follow"/>: copies the templates newly used into the project and drops the ones no longer
    /// used, keeping each copy's pinned version. Null when the set is as it should be.
    /// </summary>
    /// <param name="catalog">Where templates not yet in the project come from.</param>
    /// <param name="after">The project after a change.</param>
    public static DocumentCommand? Embedding(TemplateCatalog catalog, Project after)
    {
        var used = Used(after);
        var have = after.Templates.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var next = new List<EmbeddedTemplate>();
        foreach (var id in used.Order(StringComparer.Ordinal))
        {
            if (have.TryGetValue(id, out var pinned)) next.Add(pinned);
            else if (catalog.Available(id) is { } package) next.Add(package.ToEmbedded());
        }
        var target = next.ToValueList();
        return target == after.Templates.OrderBy(t => t.Id, StringComparer.Ordinal).ToValueList() ? null : new SetEmbeddedTemplates(target) { Origin = CommandOrigin.Rebuild };
    }

    /// <summary>The template ids a project's productions use: page templates, presets, themes and map styles.</summary>
    /// <param name="project">The project.</param>
    public static IReadOnlySet<string> Used(Project project)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var production in project.Productions)
        {
            if (production.Preset is { } preset) ids.Add(preset);
            if (production.Theme is { } theme && project.Themes.FirstOrDefault(t => t.Id == theme)?.Template is { } themeTemplate) ids.Add(themeTemplate);
            foreach (var page in production.Pages)
            {
                if (page.Template is { } template) ids.Add(template);
                foreach (var map in page.Elements.OfType<MapElement>()) ids.Add(map.Style);
            }
        }
        return ids;
    }

    /// <summary>"Update template": the project's copy of a template replaced by the version available now.</summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="project">The project.</param>
    /// <param name="id">The template.</param>
    public static DocumentCommand? Update(TemplateCatalog catalog, Project project, string id)
    {
        if (catalog.Available(id) is not { } package || project.Templates.FirstOrDefault(t => t.Id == id) is not { } pinned || pinned == package.ToEmbedded()) return null;
        return new SetEmbeddedTemplates([.. project.Templates.Select(t => t.Id == id ? package.ToEmbedded() : t)]);
    }

    /// <summary>The theme a production uses, else the default.</summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="project">The project.</param>
    /// <param name="production">The production.</param>
    public static Theme Theme(TemplateCatalog catalog, Project project, Production production) =>
        (production.Theme is { } id && project.Themes.FirstOrDefault(t => t.Id == id)?.Template is { } template ? catalog.Theme(template) : null)
        ?? catalog.Theme("jourfin.themes.calm")!;

    /// <summary>
    /// The bindings of a page with what the tracks add: <c>chapter.distance_km</c> on the chapter's days,
    /// <c>stats.distance_total_km</c> over every track, and <c>track.*</c> of the chapter's track.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="production">The production.</param>
    /// <param name="page">The page.</param>
    /// <param name="built">Built tracks by track id, from a cache when there is one.</param>
    public static BindingScope Scope(Project project, Production production, Page page, Func<Track, BuiltTrack>? built = null)
    {
        built ??= t => TrackBuilder.Instance.Build(t, project);
        var chapter = page.Chapter is { } c ? project.Storyboard.Chapters.FirstOrDefault(x => x.Id == c) : null;
        var extra = new Dictionary<string, object?>(StringComparer.Ordinal);
        var tracks = project.Tracks.Select(t => (Track: t, Built: built(t))).ToList();
        extra["stats.distance_total_km"] = tracks.Sum(t => t.Built.Total.DistanceMetres) / 1000;
        if (chapter is { Span.Value.Days.Count: > 0 })
        {
            var days = chapter.Span.Value.Days;
            var zone = Timeline.Fusion.ZoneAt(project.TripSnapshots, days[0]) is { } z && DateTimeZoneProviders.Tzdb.GetZoneOrNull(z) is { } tz ? tz : DateTimeZone.Utc;
            var from = days.Min().AtStartOfDayInZone(zone).ToInstant();
            var to = days.Max().PlusDays(1).AtStartOfDayInZone(zone).ToInstant();
            var km = 0.0;
            foreach (var section in tracks.SelectMany(t => t.Built.Sections))
            {
                var inside = section.Where(p => p.Time is { } time && time >= from && time < to && p.Provenance == Provenance.Measured).ToList();
                for (var i = 1; i < inside.Count; i++) km += Geodesy.DistanceKm(new GeoPoint(inside[i - 1].Latitude, inside[i - 1].Longitude), new GeoPoint(inside[i].Latitude, inside[i].Longitude));
            }
            extra["chapter.distance_km"] = km;
            var mine = tracks.FirstOrDefault(t => t.Track.Chapter == chapter.Id).Track is not null
                ? tracks.First(t => t.Track.Chapter == chapter.Id)
                : tracks.FirstOrDefault(t => t.Built.Points.Any(p => p.Time is { } time && time >= from && time < to));
            if (mine.Track is not null)
            {
                foreach (var (k, v) in mine.Built.Bindings(Bindings.Culture(project.Language))) extra[k] = v;
            }
        }
        var number = production.Pages.IndexOf(p => p.Id == page.Id) + 1;
        return Bindings.For(project, production, chapter, number > 0 ? number : production.Pages.Count + 1, production.Pages.Count, page.Month, extra);
    }

    /// <summary>The page's size and side: pages alternate right and left from the first, which is a right page, when the preset has spreads.</summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="production">The production.</param>
    /// <param name="page">The page.</param>
    public static PageGeometry Geometry(TemplateCatalog catalog, Production production, Page page)
    {
        var spreads = production.Preset is { } id && catalog.Preset(id) is { Spreads: true };
        var index = production.Pages.IndexOf(p => p.Id == page.Id);
        var side = !spreads ? PageSide.Single : (index < 0 ? production.Pages.Count : index) % 2 == 0 ? PageSide.Right : PageSide.Left;
        var bleed = LayoutResolver.Millimetres(production.BleedMm ?? 0, production.Unit);
        return new PageGeometry(production.PageSize, production.Unit, bleed, side);
    }

    /// <summary>
    /// A page laid out from a template: built by <see cref="PageBuilder"/> with the production's theme, its bindings and the
    /// candidates, keeping what the person did on it. The caller turns it into <see cref="AddPage"/> or <see cref="ReplacePage"/>.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="project">The project.</param>
    /// <param name="production">The production.</param>
    /// <param name="page">The page as it is, or a new one.</param>
    /// <param name="templateId">The template.</param>
    /// <param name="candidates">Media to fill photo slots from, best first.</param>
    /// <param name="built">Built tracks, from a cache when there is one.</param>
    public static BuiltPage? Build(TemplateCatalog catalog, Project project, Production production, Page page, string templateId, IReadOnlyList<MediaItem> candidates, Func<Track, BuiltTrack>? built = null)
    {
        var pages = catalog.For(project.Templates);
        if (pages.Page(templateId) is not { } template) return null;
        return PageBuilder.Build(template, project, page, Geometry(pages, production, page), Scope(project, production, page, built), Theme(pages, project, production), candidates);
    }
}
