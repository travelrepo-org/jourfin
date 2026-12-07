using System.Collections.Concurrent;
using Jourfin.Application.Story;
using Jourfin.Application.Timeline;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Media;
using NodaTime;

namespace Jourfin.Application.Media;

/// <summary>An item a source has, with what its metadata says; kept in the local cache, never in the project.</summary>
/// <param name="Source">The source's id.</param>
/// <param name="Ref">Where the source keeps it.</param>
/// <param name="Name">The file name.</param>
/// <param name="MediaType">The media type.</param>
/// <param name="Length">Its size in bytes.</param>
/// <param name="Modified">When it last changed, in ticks; a change means reading it again.</param>
/// <param name="Taken">When it was taken, where the file says so with its offset.</param>
/// <param name="Wall">The camera's wall-clock time.</param>
/// <param name="Latitude">GPS latitude.</param>
/// <param name="Longitude">GPS longitude.</param>
/// <param name="Camera">Make and model.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Panorama">Whether it is a 360° panorama.</param>
/// <param name="Place">The server's place name, if it has one.</param>
/// <param name="Linked">A linked item's reference, such as a Live Photo's video on a server.</param>
/// <param name="Rating">Stars from 0 to 5 (XMP or the server's); null when not read yet.</param>
/// <param name="Favorite">A server's favourite mark.</param>
public sealed record CatalogItem(Guid Source, string Ref, string Name, string MediaType, long Length, long Modified, Instant? Taken, LocalDateTime? Wall,
    double? Latitude, double? Longitude, string? Camera, int Width, int Height, bool Panorama, string? Place = null, string? Linked = null, int? Rating = null, bool Favorite = false)
{
    /// <summary>Whether it is a video.</summary>
    public bool IsVideo => MediaType.StartsWith("video/", StringComparison.Ordinal);
}

/// <summary>The source catalogue in the local cache (MEDIA_SOURCES.md §5); <c>MediaCache</c> implements it.</summary>
public interface ICatalogStore
{
    /// <summary>What is known of a source.</summary>
    /// <param name="source">The source's id.</param>
    IReadOnlyList<CatalogItem> Catalog(Guid source);

    /// <summary>Stores items, replacing those with the same reference.</summary>
    /// <param name="items">The items.</param>
    void PutCatalog(IReadOnlyCollection<CatalogItem> items);

    /// <summary>Forgets items a source no longer has.</summary>
    /// <param name="source">The source's id.</param>
    /// <param name="refs">Their references.</param>
    void DropCatalog(Guid source, IReadOnlyCollection<string> refs);
}

/// <summary>How the import browser narrows a catalogue (T07).</summary>
/// <param name="From">The first day, where the trip was that day.</param>
/// <param name="To">The last day.</param>
/// <param name="Places">Points with a radius in kilometres; an item with a position must be within one. Items without one pass.</param>
/// <param name="Camera">Only this camera.</param>
/// <param name="Source">Only this source.</param>
/// <param name="Videos">Only videos (true), only photos (false), or both.</param>
/// <param name="MinRating">Only items with at least this many stars; a favourite counts as five.</param>
/// <param name="Favorites">Only the server's favourites.</param>
/// <param name="HideImported">Leave out what the library already has.</param>
public sealed record CatalogFilter(LocalDate? From = null, LocalDate? To = null, IReadOnlyList<(GeoPoint At, double Km)>? Places = null, string? Camera = null,
    Guid? Source = null, bool? Videos = null, bool HideImported = false, int? MinRating = null, bool Favorites = false)
{
    /// <summary>"Suggested for the trip": the trips' days, and near their places (25 km) where an item knows its position.</summary>
    /// <param name="project">The project.</param>
    public static CatalogFilter ForTrips(Project project)
    {
        var days = project.TripSnapshots.SelectMany(t => t.Days.Select(d => d.Date).Concat(new[] { t.Start, t.End }.OfType<LocalDate>())).ToList();
        var places = project.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null && p.Longitude is not null)
            .Select(p => (new GeoPoint(p.Latitude!.Value, p.Longitude!.Value), 25.0)).ToList();
        return new CatalogFilter(days.Count == 0 ? null : days.Min(), days.Count == 0 ? null : days.Max(), places.Count == 0 ? null : places, HideImported: true);
    }
}

/// <summary>Scanning sources into the catalogue and filtering it; browsing never changes the project.</summary>
public static class SourceCatalog
{
    /// <summary>
    /// Scans a source: lists it, reads the metadata of what is new or changed (in parallel), keeps the rest as known,
    /// forgets what is gone. Cancelling keeps what was read so far.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="reader">What reads it.</param>
    /// <param name="store">The catalogue.</param>
    /// <param name="progress">Items read of how many.</param>
    /// <param name="cancellation">Stops it.</param>
    /// <param name="query">For a server: the albums and time to ask for. Items outside it stay in the catalogue.</param>
    public static async Task<IReadOnlyList<CatalogItem>> ScanAsync(MediaSource source, IMediaSource reader, ICatalogStore store, IProgress<ImportProgress>? progress = null, CancellationToken cancellation = default, SourceQuery? query = null)
    {
        var id = source.Id.Value;
        var known = store.Catalog(id).ToDictionary(i => i.Ref, StringComparer.Ordinal);
        var entries = new List<SourceEntry>();
        var server = reader as IServerSource;
        await foreach (var entry in server is not null ? server.ListAsync(source, query ?? SourceQuery.All, cancellation) : reader.ListAsync(source, cancellation)) entries.Add(entry);
        if (entries.Any(e => e.Details is not null))
        {
            // A server already knows the metadata: nothing is downloaded to catalogue it.
            var listed = entries.Select(e => Item(id, e, e.Details!)).ToList();
            store.PutCatalog(listed);
            progress?.Report(new ImportProgress(listed.Count, listed.Count));
            return listed;
        }
        var changed = entries.Where(e => !known.TryGetValue(e.SourceRef, out var k) || k.Length != e.Length || k.Modified != (e.Modified?.ToUnixTimeTicks() ?? 0) || k.Rating is null && !k.IsVideo).ToList();
        var read = new ConcurrentBag<CatalogItem>();
        var done = 0;
        var batch = new ConcurrentQueue<CatalogItem>();
        try
        {
            await Parallel.ForEachAsync(changed, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 6), CancellationToken = cancellation }, async (entry, ct) =>
            {
                MediaMetadata meta;
                try
                {
                    await using var stream = await reader.OpenAsync(source, entry.SourceRef, ct);
                    meta = entry.MediaType.StartsWith("image/", StringComparison.Ordinal) ? MediaMetadata.Read(stream) : MediaMetadata.Empty;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    meta = MediaMetadata.Empty;
                }
                var item = new CatalogItem(id, entry.SourceRef, entry.Name, entry.MediaType, entry.Length, entry.Modified?.ToUnixTimeTicks() ?? 0,
                    meta.Taken?.Instant, meta.Wall, meta.Position?.Latitude, meta.Position?.Longitude, meta.Camera, meta.Width, meta.Height, meta.Panorama, Rating: meta.Rating);
                read.Add(item);
                batch.Enqueue(item);
                var n = Interlocked.Increment(ref done);
                if (n % 200 == 0)
                {
                    var chunk = new List<CatalogItem>();
                    while (chunk.Count < 400 && batch.TryDequeue(out var x)) chunk.Add(x);
                    lock (store) store.PutCatalog(chunk);
                }
                progress?.Report(new ImportProgress(n, changed.Count));
            });
        }
        finally
        {
            var rest = new List<CatalogItem>();
            while (batch.TryDequeue(out var x)) rest.Add(x);
            if (rest.Count > 0) lock (store) store.PutCatalog(rest);
        }
        var present = entries.Select(e => e.SourceRef).ToHashSet(StringComparer.Ordinal);
        var gone = server is not null ? [] : known.Keys.Where(k => !present.Contains(k)).ToList();
        if (gone.Count > 0) store.DropCatalog(id, gone);
        var fresh = read.ToDictionary(i => i.Ref, StringComparer.Ordinal);
        return [.. entries.Select(e => fresh.TryGetValue(e.SourceRef, out var f) ? f : known[e.SourceRef])];
    }

    private static CatalogItem Item(Guid source, SourceEntry e, SourceDetails d) =>
        new(source, e.SourceRef, e.Name, e.MediaType, e.Length, e.Modified?.ToUnixTimeTicks() ?? 0, d.Taken, d.Wall, d.Latitude, d.Longitude, d.Camera, d.Width, d.Height, d.Panorama, d.Place, d.Linked, d.Rating, d.Favorite);

    /// <summary>The items that pass a filter, by time where there is one, else by name.</summary>
    /// <param name="items">The catalogue.</param>
    /// <param name="filter">The filter.</param>
    /// <param name="project">The project, for the day zones and what is imported.</param>
    public static IReadOnlyList<CatalogItem> Filter(IEnumerable<CatalogItem> items, CatalogFilter filter, Project project)
    {
        var zones = ChapterPhotos.Zones(project);
        var imported = project.Library.Where(m => m.SourceRef is not null).Select(m => (m.Source.Value, m.SourceRef!)).ToHashSet();
        LocalDate? Day(CatalogItem i) => i.Taken is { } t ? zones.DateOf(t) : i.Wall?.Date;
        bool Near(CatalogItem i) => filter.Places is null || i.Latitude is not { } lat || i.Longitude is not { } lon
            || filter.Places.Any(p => Geodesy.DistanceKm(p.At, new GeoPoint(lat, lon)) <= p.Km);
        return [.. items.Where(i =>
                (filter.Source is null || i.Source == filter.Source) &&
                (filter.Videos is null || i.IsVideo == filter.Videos) &&
                (filter.Camera is null || string.Equals(i.Camera, filter.Camera, StringComparison.Ordinal)) &&
                (!filter.HideImported || !imported.Contains((i.Source, i.Ref))) &&
                (filter.MinRating is not { } min || Stars(i) >= min) &&
                (!filter.Favorites || i.Favorite) &&
                (filter.From is null && filter.To is null || Day(i) is { } d && (filter.From is null || d >= filter.From) && (filter.To is null || d <= filter.To)) &&
                Near(i))
            .OrderBy(i => i.Taken is null && i.Wall is null ? 1 : 0).ThenBy(i => i.Taken?.ToUnixTimeTicks() ?? i.Wall?.ToDateTimeUnspecified().Ticks).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static int Stars(CatalogItem i) => i.Favorite ? 5 : i.Rating ?? 0;

    /// <summary>
    /// The suggestion's order, best first (gap round): stars and favourites, near one of the trip's places, a known time
    /// and position, and the first of a burst (the same camera within three seconds) before its repeats. Each item
    /// keeps its reasons as string keys. Ties keep the time order.
    /// </summary>
    /// <param name="items">Filtered items, in time order.</param>
    /// <param name="project">The project, for the trip's places.</param>
    public static IReadOnlyList<(CatalogItem Item, double Score, IReadOnlyList<string> Reasons)> Rank(IReadOnlyList<CatalogItem> items, Project project)
    {
        var places = project.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null && p.Longitude is not null)
            .Select(p => new GeoPoint(p.Latitude!.Value, p.Longitude!.Value)).ToList();
        var ranked = new List<(CatalogItem, double, IReadOnlyList<string>, int)>();
        CatalogItem? previous = null;
        for (var n = 0; n < items.Count; n++)
        {
            var i = items[n];
            var reasons = new List<string>();
            double score = 0;
            if (i.Favorite) { score += 3; reasons.Add("Rank.Favorite"); }
            if (i.Rating is { } stars and > 0) { score += stars; reasons.Add("Rank.Stars"); }
            if (i.Latitude is { } lat && i.Longitude is { } lon && places.Count > 0 && places.Min(p => Geodesy.DistanceKm(p, new GeoPoint(lat, lon))) <= 5) { score += 1; reasons.Add("Rank.NearPlace"); }
            if (i.Taken is not null || i.Wall is not null) score += 0.5;
            if (i.Latitude is not null) score += 0.5;
            var burst = previous is { } p0 && p0.Camera == i.Camera && Time(p0) is { } a && Time(i) is { } b && Math.Abs(b - a) <= 3;
            if (burst) { score -= 2; reasons.Add("Rank.Burst"); }
            ranked.Add((i, score, reasons, n));
            previous = i;
        }
        return [.. ranked.OrderByDescending(r => r.Item2).ThenBy(r => r.Item4).Select(r => (r.Item1, r.Item2, r.Item3))];

        static double? Time(CatalogItem i) => i.Taken is { } t ? t.ToUnixTimeTicks() / 1e7 : i.Wall is { } w ? w.ToDateTimeUnspecified().Ticks / 1e7 : null;
    }

    /// <summary>Whether the library has an item from this source at this place.</summary>
    /// <param name="project">The project.</param>
    /// <param name="item">The catalogue item.</param>
    public static bool Imported(Project project, CatalogItem item) => project.Library.Any(m => m.Source.Value == item.Source && m.SourceRef == item.Ref);
}
