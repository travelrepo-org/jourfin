using Jourfin.Application.Timeline;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Media;
using NodaTime;

namespace Jourfin.Application.Story;

/// <summary>How "Rebuild suggestions" picks (JOURFIN_UX §4).</summary>
/// <param name="PerChapter">Photos per chapter, 1 to 12.</param>
/// <param name="Variety">Prefer different places and times over the strongest photos in a row.</param>
/// <param name="PreferRated">Give rated photos more weight.</param>
public sealed record SuggestionOptions(int PerChapter = 5, bool Variety = true, bool PreferRated = true);

/// <summary>One reason a photo was picked, as a string key and its argument.</summary>
/// <param name="Key">Such as <c>Reason.Morning</c> or <c>Reason.Place</c>.</param>
/// <param name="Argument">The place's name or the stars, or null.</param>
public sealed record PhotoReason(string Key, string? Argument = null);

/// <summary>A photo of a chapter with its score, its reasons and whether it was picked.</summary>
/// <param name="Item">The photo.</param>
/// <param name="Score">Higher is better.</param>
/// <param name="Reasons">Why it scores as it does.</param>
/// <param name="Picked">Whether the suggestion picks it.</param>
public sealed record ScoredPhoto(MediaItem Item, double Score, IReadOnlyList<PhotoReason> Reasons, bool Picked);

/// <summary>
/// The photos a chapter suggests (MEDIA_SOURCES.md §5, T05): the chapter's photos by the day they were taken where the
/// trip was, scored by sharpness and rating, then picked one by one for coverage of the day and variety of places,
/// skipping near-duplicates and bursts. Explainable, no faces, no model. A suggestion only: what the person chose stays.
/// </summary>
public static class ChapterPhotos
{
    /// <summary>The reason shown for a chapter's suggested photos.</summary>
    public const string Reason = "Suggestion.ChapterPhotos";

    /// <summary>The day zones of a project: each trip day in the zone the trip was in, other days in the first trip's.</summary>
    /// <param name="project">The project.</param>
    public static DayZones Zones(Project project) =>
        new(project.TripSnapshots, project.TripSnapshots.FirstOrDefault()?.Zone is { } id && DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is { } zone ? zone : DateTimeZone.Utc);

    /// <summary>The photos of a chapter's days, by time; none for a chapter without days (free order).</summary>
    /// <param name="project">The project.</param>
    /// <param name="chapter">The chapter.</param>
    /// <param name="zones">The day zones.</param>
    public static IReadOnlyList<MediaItem> Members(Project project, Chapter chapter, DayZones zones)
    {
        var days = chapter.Span.Value.Days.ToHashSet();
        var (from, to) = (chapter.Span.Value.From, chapter.Span.Value.To);
        if (days.Count == 0 && from is null) return [];
        return [.. project.Library
            .Where(m => m.Taken?.Instant is { } at && (days.Contains(zones.DateOf(at)) || from is { } f && to is { } t && at >= f && at < t))
            .OrderBy(m => m.Taken!.Instant)];
    }

    /// <summary>Scores and picks a chapter's photos.</summary>
    /// <param name="project">The project.</param>
    /// <param name="chapter">The chapter.</param>
    /// <param name="zones">The day zones.</param>
    /// <param name="features">A photo's sharpness and hash from its thumbnail, or null when there is none.</param>
    /// <param name="options">The options.</param>
    public static IReadOnlyList<ScoredPhoto> Score(Project project, Chapter chapter, DayZones zones, Func<MediaItem, PhotoFeatures?> features, SuggestionOptions options)
    {
        var members = Members(project, chapter, zones);
        if (members.Count == 0) return [];
        var f = members.ToDictionary(m => m.Id, features);
        var sharpness = members.Select(m => f[m.Id]?.Sharpness ?? 0).Order().ToList();
        double Rank(double value) => sharpness.Count < 2 ? 0.5 : (double)sharpness.Count(s => s < value) / (sharpness.Count - 1);
        var places = project.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null && p.Longitude is not null).ToList();
        string? PlaceOf(MediaItem m) => m.Position is not { } p ? null : places
            .Select(x => (x.Name, Km: Geodesy.DistanceKm(new GeoPoint(p.Latitude, p.Longitude), new GeoPoint(x.Latitude!.Value, x.Longitude!.Value))))
            .Where(x => x.Km <= 1.5).OrderBy(x => x.Km).Select(x => x.Name).FirstOrDefault();

        var basis = members.ToDictionary(m => m.Id, m => 0.5 * Rank(f[m.Id]?.Sharpness ?? 0) + (options.PreferRated ? 0.15 : 0.05) * Math.Clamp(m.Rating, 0, 5) + (m.Caption is null ? 0 : 0.1));
        var count = Math.Min(Math.Clamp(options.PerChapter, 1, 12), members.Count);
        var picked = new List<MediaItem>();
        var start = members[0].Taken!.Instant!.Value;
        var span = Math.Max(1, (members[^1].Taken!.Instant!.Value - start).TotalMinutes);
        while (picked.Count < count)
        {
            MediaItem? best = null;
            var bestScore = double.MinValue;
            foreach (var m in members.Where(x => !picked.Contains(x)))
            {
                var at = m.Taken!.Instant!.Value;
                // A near-duplicate or a burst of a picked photo is skipped while others are left.
                var twin = picked.Any(p => f[m.Id] is { } a && f[p.Id] is { } b && a.LooksLike(b) || Math.Abs((p.Taken!.Instant!.Value - at).TotalSeconds) < 3);
                var score = basis[m.Id] - (twin ? 10 : 0);
                if (picked.Count > 0)
                {
                    var gap = picked.Min(p => Math.Abs((p.Taken!.Instant!.Value - at).TotalMinutes)) / span;
                    var far = m.Position is { } q ? picked.Where(p => p.Position is not null).Select(p => Geodesy.DistanceKm(new GeoPoint(q.Latitude, q.Longitude), new GeoPoint(p.Position!.Latitude, p.Position.Longitude))).DefaultIfEmpty(0).Min() : 0;
                    score += (options.Variety ? 0.8 : 0.3) * Math.Sqrt(gap) + (options.Variety ? 0.3 * Math.Min(1, far / 0.5) : 0);
                }
                if (score > bestScore)
                {
                    best = m;
                    bestScore = score;
                }
            }
            if (best is null || bestScore < -5) break;
            picked.Add(best);
        }

        var result = new List<ScoredPhoto>();
        var seen = new HashSet<string>();
        foreach (var m in members)
        {
            var reasons = new List<PhotoReason>();
            var local = zones.Local(m.Taken!.Instant!.Value);
            reasons.Add(new PhotoReason(local.Hour switch { < 5 => "Reason.Night", < 12 => "Reason.Morning", < 17 => "Reason.Afternoon", < 21 => "Reason.Evening", _ => "Reason.Night" }));
            if (PlaceOf(m) is { } place)
            {
                reasons.Add(new PhotoReason("Reason.Place", place));
                if (picked.Contains(m) && seen.Add(place) && seen.Count > 1) reasons.Add(new PhotoReason("Reason.NewPlace"));
            }
            if (f[m.Id] is { } own && Rank(own.Sharpness) >= 0.66) reasons.Add(new PhotoReason("Reason.Sharp"));
            if (m.Rating > 0) reasons.Add(new PhotoReason("Reason.Rated", m.Rating.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            if (m == members[0] && members.Count > 1) reasons.Add(new PhotoReason("Reason.DayStart"));
            if (m == members[^1] && members.Count > 1) reasons.Add(new PhotoReason("Reason.DayEnd"));
            if (!picked.Contains(m) && picked.Any(p => f[m.Id] is { } a && f[p.Id] is { } b && a.LooksLike(b) || Math.Abs((p.Taken!.Instant!.Value - m.Taken.Instant!.Value).TotalSeconds) < 3))
            {
                reasons.Add(new PhotoReason("Reason.LikeAnother"));
            }
            result.Add(new ScoredPhoto(m, basis[m.Id], reasons, picked.Contains(m)));
        }
        return result;
    }

    /// <summary>
    /// "Rebuild suggestions": new photo suggestions and candidates for every chapter with days. A chapter whose photos
    /// the person chose keeps them; only the suggestion kept as history and the candidates change.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="features">A photo's features from its thumbnail.</param>
    /// <param name="options">The options.</param>
    public static ValueList<DocumentCommand> Rebuild(Project project, Func<MediaItem, PhotoFeatures?> features, SuggestionOptions options)
    {
        var zones = Zones(project);
        var proposals = new List<ChapterProposal>();
        foreach (var chapter in project.Storyboard.Chapters)
        {
            var scored = Score(project, chapter, zones, features, options);
            if (scored.Count == 0) continue;
            var media = scored.Where(s => s.Picked).Select(s => s.Item.Id).ToValueList();
            var chosen = chapter.Media.Value.ToHashSet();
            var candidates = scored.Where(s => !s.Picked && !chosen.Contains(s.Item.Id)).OrderByDescending(s => s.Score).Select(s => s.Item.Id).ToValueList();
            var suggestion = new Suggestion<ValueList<Id<MediaItem>>>(media, SuggestionBasis.Content, 0.6, Reason);
            if (chapter.Media.Suggestion is { } old && old.Value.SequenceEqual(media) && chapter.Candidates.SequenceEqual(candidates)) continue;
            proposals.Add(new ChapterProposal(chapter.Id, Media: suggestion, Candidates: candidates));
        }
        return proposals.Count == 0 ? [] : [new ApplySuggestions(proposals.ToValueList()) { Origin = CommandOrigin.Rebuild }];
    }

    /// <summary>The library's photos in no chapter: the "Not sorted yet" column, by time where there is one, else by name.</summary>
    /// <param name="project">The project.</param>
    public static IReadOnlyList<MediaItem> Unsorted(Project project)
    {
        var used = project.Storyboard.Chapters.SelectMany(c => c.Media.Value).ToHashSet();
        return [.. project.Library.Where(m => !used.Contains(m.Id)).OrderBy(m => m.Taken?.Instant is null ? 1 : 0).ThenBy(m => m.Taken?.Instant).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The days that go with photos from a position on, for "Split here": the days of those photos that none of the
    /// photos before it has.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="chapter">The chapter.</param>
    /// <param name="at">The first photo of the new chapter.</param>
    public static ValueList<LocalDate> DaysFrom(Project project, Chapter chapter, int at)
    {
        var zones = Zones(project);
        var media = chapter.Media.Value.Select(id => project.Library.FirstOrDefault(m => m.Id == id)).ToList();
        LocalDate? Day(MediaItem? m) => m?.Taken?.Instant is { } i ? zones.DateOf(i) : null;
        var before = media.Take(at).Select(Day).OfType<LocalDate>().ToHashSet();
        var after = media.Skip(at).Select(Day).OfType<LocalDate>().Where(d => !before.Contains(d)).ToHashSet();
        return chapter.Span.Value.Days.Where(after.Contains).ToValueList();
    }
}
