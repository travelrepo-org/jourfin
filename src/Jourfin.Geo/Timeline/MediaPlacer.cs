using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Geo.Timeline;

/// <summary>Where a media item goes, and whether its own fix disagreed with the path.</summary>
/// <param name="Media">The item.</param>
/// <param name="Position">Its position, or null when nothing places it.</param>
/// <param name="FixDisagrees">Its own GPS fix is far from where the tracks measured the trip at that moment.</param>
public sealed record PlacedMedia(Id<MediaItem> Media, TimelinePosition? Position, bool FixDisagrees);

/// <summary>Thresholds of placement (GEO.md §6).</summary>
/// <param name="Neighbours">How close in time photos of the same camera count as neighbours.</param>
/// <param name="NeighbourRadius">How close together the neighbours must be to lend their place.</param>
/// <param name="FixTolerance">How far a photo's own fix may lie from a measured track before it counts as stale.</param>
public sealed record PlacementOptions(Duration Neighbours, double NeighbourRadius, double FixTolerance)
{
    /// <summary>30 minutes, 1 km, 2 km.</summary>
    public static PlacementOptions Default { get; } = new(Duration.FromMinutes(30), 1000, 2000);
}

/// <summary>
/// Gives every media item with a time a place (GEO.md §6): a position set by hand stays; the item's own fix when it fits
/// the path; else the path at that moment; else the agreeing neighbours of the same camera; else none. A place derived
/// here is never measured unless the tracks measured it, and never replaces a manual one.
/// </summary>
public static class MediaPlacer
{
    /// <summary>Places the items.</summary>
    /// <param name="media">The items with their corrected times.</param>
    /// <param name="path">The trip path.</param>
    /// <param name="options">Thresholds.</param>
    public static IReadOnlyList<PlacedMedia> Place(IReadOnlyList<MediaItem> media, TripPath path, PlacementOptions? options = null)
    {
        options ??= PlacementOptions.Default;
        var result = new Dictionary<Id<MediaItem>, PlacedMedia>();
        foreach (var m in media)
        {
            if (m.Position is { Provenance: Provenance.Manual })
            {
                result[m.Id] = new PlacedMedia(m.Id, m.Position, false);
                continue;
            }
            var t = m.Taken?.Instant;
            if (m.Fix is { } gps)
            {
                // A fix far from where the tracks measured the trip at that moment is stale (the last fix before going
                // indoors) or the time is wrong; the path is the better guess, and the fix stays for the person to choose.
                if (t is { } at && path.Measured(at) is { } measured && Geodesy.DistanceKm(new GeoPoint(gps.Latitude, gps.Longitude), measured.At) * 1000 > Math.Max(options.FixTolerance, 10 * gps.AccuracyMetres))
                {
                    result[m.Id] = new PlacedMedia(m.Id, Position(measured), true);
                }
                else result[m.Id] = new PlacedMedia(m.Id, gps, false);
                continue;
            }
            result[m.Id] = new PlacedMedia(m.Id, t is { } when && path.At(when) is { } s ? Position(s) : null, false);
        }

        // Still without a place: the photos of the same camera around it, when they agree.
        foreach (var m in media.Where(m => result[m.Id].Position is null && m.Taken?.Instant is not null))
        {
            var t = m.Taken!.Instant!.Value;
            var around = media.Where(n => n.Id != m.Id && n.Camera == m.Camera && n.Taken?.Instant is { } nt && Abs(nt - t) <= options.Neighbours && result[n.Id].Position is not null)
                .Select(n => result[n.Id].Position!).ToList();
            if (around.Count == 0) continue;
            var centre = new GeoPoint(around.Average(p => p.Latitude), around.Average(p => p.Longitude));
            var radius = around.Max(p => Geodesy.DistanceKm(centre, new GeoPoint(p.Latitude, p.Longitude)) * 1000);
            if (radius > options.NeighbourRadius) continue;
            result[m.Id] = new PlacedMedia(m.Id, new TimelinePosition(Math.Round(centre.Latitude, 6), Math.Round(centre.Longitude, 6), null, Provenance.Inferred, Math.Max(100, Math.Round(radius))), false);
        }
        return [.. media.Select(m => result[m.Id])];
    }

    private static TimelinePosition Position(PathSample s) =>
        new(Math.Round(s.At.Latitude, 6), Math.Round(s.At.Longitude, 6), s.Altitude is { } a ? Math.Round(a, 1) : null, s.Provenance, Math.Round(s.AccuracyMetres), s.From);

    private static Duration Abs(Duration d) => d < Duration.Zero ? -d : d;
}
