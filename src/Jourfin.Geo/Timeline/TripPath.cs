using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using NodaTime;

namespace Jourfin.Geo.Timeline;

/// <summary>Where the trip was at a moment, and how that is known (GEO.md §5).</summary>
/// <param name="At">The position.</param>
/// <param name="Altitude">Metres, when known.</param>
/// <param name="Provenance">Measured, interpolated, inferred or manual.</param>
/// <param name="AccuracyMetres">How far off it may be.</param>
/// <param name="From">The track, trip place, leg or photo it comes from.</param>
public sealed record PathSample(GeoPoint At, double? Altitude, Provenance Provenance, double AccuracyMetres, Guid? From);

/// <summary>A built track with its id, as fusion reads it.</summary>
/// <param name="Id">The track.</param>
/// <param name="Built">Its route.</param>
public sealed record PathTrack(Guid Id, BuiltTrack Built);

/// <summary>A position someone set for a moment, such as a photo placed by hand; it overrides everything at its time.</summary>
/// <param name="Time">When.</param>
/// <param name="At">Where.</param>
/// <param name="From">The photo.</param>
public sealed record ManualAnchor(Instant Time, GeoPoint At, Guid? From);

/// <summary>Thresholds of fusion (GEO.md §5).</summary>
/// <param name="GapTime">The longest gap interpolated across.</param>
/// <param name="GapKm">The farthest gap interpolated across.</param>
/// <param name="PlaceRadius">How far from a scheduled place a photo there may be.</param>
/// <param name="AnchorWindow">How close in time a manual anchor counts.</param>
public sealed record FusionOptions(Duration GapTime, double GapKm, double PlaceRadius, Duration AnchorWindow)
{
    /// <summary>2 hours and 50 km, 300 m around places, 2 minutes around anchors.</summary>
    public static FusionOptions Default { get; } = new(Duration.FromHours(2), 50, 300, Duration.FromMinutes(2));
}

/// <summary>A line of the path for maps, drawn by its provenance.</summary>
/// <param name="Points">The points.</param>
/// <param name="Provenance">How it is known.</param>
public sealed record PathLine(IReadOnlyList<GeoPoint> Points, Provenance Provenance);

/// <summary>
/// The trip path (GEO.md §5): position(t) with provenance, from built tracks, the linked trips and manual anchors. Pure
/// and deterministic; without tracks, trips or anchors it is empty and every sample is null.
/// </summary>
public sealed class TripPath
{
    private readonly List<Known> known;
    private readonly List<(Instant From, Instant To, PathTrack Track, BuiltPoint[] Points, Instant[] Times, bool Sorted)> spans;
    private readonly IReadOnlyList<PathTrack> tracks;
    private readonly IReadOnlyList<TripSnapshot> trips;
    private readonly IReadOnlyList<ManualAnchor> anchors;
    private readonly FusionOptions options;

    private readonly record struct Known(Instant Time, GeoPoint At, double? Altitude, Guid From);

    /// <summary>Builds the path.</summary>
    /// <param name="tracks">The tracks, built.</param>
    /// <param name="trips">The linked trips' snapshots.</param>
    /// <param name="anchors">Positions set by hand.</param>
    /// <param name="options">Thresholds.</param>
    public TripPath(IReadOnlyList<PathTrack> tracks, IReadOnlyList<TripSnapshot> trips, IReadOnlyList<ManualAnchor> anchors, FusionOptions? options = null)
    {
        this.tracks = tracks;
        this.trips = trips;
        this.anchors = [.. anchors.OrderBy(a => a.Time)];
        this.options = options ?? FusionOptions.Default;
        known = [];
        spans = [];
        foreach (var track in tracks)
        {
            for (var s = 0; s < track.Built.Sections.Count; s++)
            {
                var timed = track.Built.Sections[s].Where(p => p.Time is not null).ToList();
                foreach (var p in timed.Where(p => p.Provenance is Provenance.Measured or Provenance.Manual))
                {
                    known.Add(new Known(p.Time!.Value, new GeoPoint(p.Latitude, Geodesy.Normalize(p.Longitude)), p.Elevation, track.Id));
                }
                if (timed.Count == 0) continue;
                var times = timed.Select(p => p.Time!.Value).ToArray();
                var sorted = times.Zip(times.Skip(1)).All(x => x.First <= x.Second);
                spans.Add((times.Min(), times.Max(), track, [.. timed], times, sorted));
            }
        }
        known.AddRange(this.anchors.Select(a => new Known(a.Time, a.At, null, a.From ?? Guid.Empty)));
        known.Sort((a, b) => a.Time.CompareTo(b.Time));
    }

    /// <summary>Whether nothing is known: no track with times, no trip, no anchor.</summary>
    public bool IsEmpty => spans.Count == 0 && anchors.Count == 0 && !trips.Any(t => t.Places.Any(p => p.Latitude is not null));

    /// <summary>Where the trip was at a moment, or null when nothing says.</summary>
    /// <param name="t">The moment.</param>
    public PathSample? At(Instant t) => Manual(t) ?? Tracked(t) ?? Interpolated(t) ?? Inferred(t);

    /// <summary>Only what tracks measured at a moment: what calibration compares photos with.</summary>
    /// <param name="t">The moment.</param>
    public PathSample? Measured(Instant t) => Tracked(t) is { Provenance: Provenance.Measured } s ? s : null;

    /// <summary>The span of time the tracks cover, or null without timed tracks.</summary>
    public (Instant From, Instant To)? Coverage => spans.Count == 0 ? null : (spans.Min(s => s.From), spans.Max(s => s.To));

    private PathSample? Manual(Instant t)
    {
        var anchor = anchors.Where(a => Abs(a.Time - t) <= options.AnchorWindow).OrderBy(a => Abs(a.Time - t)).FirstOrDefault();
        return anchor is null ? null : new PathSample(anchor.At, null, Provenance.Manual, 0, anchor.From);
    }

    /// <summary>Inside a section of a track: between the two points around the moment, unless they are across a gap.</summary>
    private PathSample? Tracked(Instant t)
    {
        PathSample? best = null;
        var bestSpan = Duration.MaxValue;
        foreach (var (from, to, track, points, times, sorted) in spans)
        {
            if (t < from || t > to) continue;
            BuiltPoint? before = null;
            BuiltPoint? after = null;
            if (sorted)
            {
                // Sorted by time, as recordings are: a binary search finds the two points around the moment.
                var i = Array.BinarySearch(times, t);
                if (i >= 0) before = after = points[i];
                else
                {
                    var next = ~i;
                    if (next > 0) before = points[next - 1];
                    if (next < points.Length) after = points[next];
                }
            }
            else
            {
                foreach (var p in points)
                {
                    if (p.Time!.Value <= t) before = p;
                    if (p.Time!.Value >= t)
                    {
                        after = p;
                        break;
                    }
                }
            }
            if (before is not { } a || after is not { } b) continue;
            // Across a cut or a missing piece nothing was recorded: that is a gap, not a place.
            if (b.Time != a.Time && b.Lead == Provenance.Interpolated) continue;
            var span = b.Time!.Value - a.Time!.Value;
            if (span >= bestSpan) continue;
            var f = span == Duration.Zero ? 0 : (t - a.Time.Value) / span;
            var provenance = Weakest(a.Provenance, b.Provenance, b.Time == a.Time ? a.Provenance : b.Lead);
            var at = Lerp(new GeoPoint(a.Latitude, a.Longitude), new GeoPoint(b.Latitude, b.Longitude), f);
            var altitude = a.Elevation is { } ea && b.Elevation is { } eb ? ea + (eb - ea) * f : a.Elevation ?? b.Elevation;
            best = new PathSample(at with { Longitude = Geodesy.Normalize(at.Longitude) }, altitude, provenance, provenance == Provenance.Measured ? 10 : 50, track.Id);
            bestSpan = span;
        }
        return best;
    }

    /// <summary>Between the last known position before and the first after, when the gap is short (2 h and 50 km by default).</summary>
    private PathSample? Interpolated(Instant t)
    {
        var i = known.FindLastIndex(k => k.Time <= t);
        if (i < 0 || i + 1 >= known.Count) return null;
        var (a, b) = (known[i], known[i + 1]);
        if (b.Time - a.Time > options.GapTime) return null;
        var km = Geodesy.DistanceKm(a.At, b.At);
        if (km > options.GapKm) return null;
        var f = b.Time == a.Time ? 0 : (t - a.Time) / (b.Time - a.Time);
        var at = Geodesy.GreatCircle(a.At, b.At, 32) is var arc && arc.Count > 1 ? Along(arc, f) : a.At;
        return new PathSample(at with { Longitude = Geodesy.Normalize(at.Longitude) }, null, Provenance.Interpolated, 25 + km * 1000 * Math.Min(f, 1 - f), f < 0.5 ? a.From : b.From);
    }

    /// <summary>From the trip: along a journey, at a scheduled place, at the night's stay.</summary>
    private PathSample? Inferred(Instant t)
    {
        foreach (var trip in trips)
        {
            var places = trip.Places.Where(p => p.Latitude is not null && p.Longitude is not null).ToDictionary(p => p.Id);
            foreach (var leg in trip.Legs)
            {
                if (leg.Start is not { } s || leg.End is not { } e || t < s || t > e || !places.TryGetValue(leg.From, out var from) || !places.TryGetValue(leg.To, out var to)) continue;
                var (a, b) = (Point(from), Point(to));
                var f = e == s ? 0 : (t - s) / (e - s);
                var line = leg.Kind == "flight" ? Geodesy.GreatCircle(a, b, 64) : [a, b];
                var at = Along(line, f);
                var km = Geodesy.DistanceKm(a, b);
                return new PathSample(at with { Longitude = Geodesy.Normalize(at.Longitude) }, null, Provenance.Inferred, Math.Max(1000, km * 1000 * 0.05), leg.Id);
            }
            // The shortest scheduled item around the moment that has a place.
            var item = trip.Items.Where(i => i.Start is { } s && i.End is { } e && s <= t && t <= e && i.Place is { } p && places.ContainsKey(p))
                .OrderBy(i => i.End!.Value - i.Start!.Value).FirstOrDefault();
            if (item is not null) return new PathSample(Point(places[item.Place!.Value]), null, Provenance.Inferred, options.PlaceRadius, item.Place);
            foreach (var stay in trip.Stays)
            {
                if (!places.TryGetValue(stay.Place, out var place)) continue;
                var zone = Zone(place.Zone ?? trip.Zone);
                foreach (var night in stay.Nights)
                {
                    // A night at a stay: from eight in the evening to eight the next morning, in the place's zone.
                    var from = night.At(new LocalTime(20, 0)).InZoneLeniently(zone).ToInstant();
                    var to = night.PlusDays(1).At(new LocalTime(8, 0)).InZoneLeniently(zone).ToInstant();
                    if (t >= from && t <= to) return new PathSample(Point(place), null, Provenance.Inferred, options.PlaceRadius, place.Id);
                }
            }
        }
        return null;
    }

    /// <summary>The path as lines for a map: tracks per provenance, the journeys of the trips as inferred lines.</summary>
    public IEnumerable<PathLine> Lines()
    {
        foreach (var track in tracks)
        {
            foreach (var section in track.Built.Sections)
            {
                if (section.Count < 2) continue;
                var current = new List<GeoPoint> { new(section[0].Latitude, section[0].Longitude) };
                var kind = Kind(section[1]);
                for (var i = 1; i < section.Count; i++)
                {
                    var k = Kind(section[i]);
                    if (k != kind)
                    {
                        yield return new PathLine(current, kind);
                        current = [current[^1]];
                        kind = k;
                    }
                    current.Add(new GeoPoint(section[i].Latitude, section[i].Longitude));
                }
                yield return new PathLine(current, kind);
            }
        }
        foreach (var trip in trips)
        {
            var places = trip.Places.Where(p => p.Latitude is not null && p.Longitude is not null).ToDictionary(p => p.Id);
            foreach (var leg in trip.Legs)
            {
                if (!places.TryGetValue(leg.From, out var from) || !places.TryGetValue(leg.To, out var to)) continue;
                // A journey a track already draws is not drawn twice.
                if (leg.Start is { } s && leg.End is { } e && spans.Any(x => x.From <= e && x.To >= s)) continue;
                yield return new PathLine(leg.Kind == "flight" ? Geodesy.GreatCircle(Point(from), Point(to), 64) : [Point(from), Point(to)], Provenance.Inferred);
            }
        }
        static Provenance Kind(BuiltPoint p) => p.Lead == Provenance.Interpolated ? Provenance.Interpolated : Weakest(p.Provenance, p.Lead);
    }

    private static GeoPoint Point(TripPlace place) => new(place.Latitude!.Value, place.Longitude!.Value);

    private static DateTimeZone Zone(string? id) => id is not null && DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is { } z ? z : DateTimeZone.Utc;

    private static Duration Abs(Duration d) => d < Duration.Zero ? -d : d;

    /// <summary>The weakest of provenances: manual and measured are firm, interpolated less, inferred least.</summary>
    internal static Provenance Weakest(params Provenance[] values) =>
        values.Contains(Provenance.Inferred) ? Provenance.Inferred : values.Contains(Provenance.Interpolated) ? Provenance.Interpolated : values.Contains(Provenance.Manual) ? Provenance.Manual : Provenance.Measured;

    private static GeoPoint Lerp(GeoPoint a, GeoPoint b, double f) => new(a.Latitude + (b.Latitude - a.Latitude) * f, a.Longitude + (b.Longitude - a.Longitude) * f);

    /// <summary>The point at a fraction of a polyline's length.</summary>
    internal static GeoPoint Along(IReadOnlyList<GeoPoint> line, double f)
    {
        if (line.Count == 1) return line[0];
        var lengths = new List<double> { 0 };
        for (var i = 1; i < line.Count; i++) lengths.Add(lengths[^1] + Geodesy.DistanceKm(line[i - 1], line[i]));
        var target = lengths[^1] * Math.Clamp(f, 0, 1);
        for (var i = 1; i < line.Count; i++)
        {
            if (lengths[i] < target && i < line.Count - 1) continue;
            var piece = lengths[i] - lengths[i - 1];
            return Lerp(line[i - 1], line[i], piece <= 0 ? 0 : (target - lengths[i - 1]) / piece);
        }
        return line[^1];
    }
}
