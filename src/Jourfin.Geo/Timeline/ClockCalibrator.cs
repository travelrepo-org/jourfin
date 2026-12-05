using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Geo.Timeline;

/// <summary>
/// What calibration found for a camera: the UTC offset its clock ran on, so that the instant is the wall time read as UTC
/// minus <see cref="ClockUtcOffset"/>, with how it was found and how well it fits.
/// </summary>
/// <param name="ClockUtcOffset">The offset the camera's clock was set to, such as +02:00 for a camera left on summer time in Germany.</param>
/// <param name="Basis">Calibrated from tracks or journeys, or assumed.</param>
/// <param name="Anchor">The photo and moment it lined up best, for the inspector.</param>
/// <param name="Residual">The typical time error of the photos it used.</param>
/// <param name="Photos">How many photos it used.</param>
public sealed record ClockEstimate(Duration ClockUtcOffset, ClockBasis Basis, ClockAnchor? Anchor, Duration? Residual, int Photos);

/// <summary>
/// Finds a camera's clock (GEO.md §3): from its photos with GPS against measured tracks, else from photos at the airports
/// of timed journeys; null when neither works, and the caller assumes the trip's zone.
/// </summary>
public static class ClockCalibrator
{
    private const double CapMetres = 5000;

    /// <summary>Estimates the clock of one camera.</summary>
    /// <param name="media">The camera's photos.</param>
    /// <param name="path">The trip path; only what tracks measured is used.</param>
    /// <param name="trips">The linked trips, for their journeys.</param>
    public static ClockEstimate? Estimate(IReadOnlyList<MediaItem> media, TripPath path, IReadOnlyList<TripSnapshot> trips) =>
        FromTracks(media, path) ?? FromJourneys(media, trips);

    /// <summary>Lines the photos' own fixes up with the tracks: whole quarter hours first, then minutes, then seconds.</summary>
    public static ClockEstimate? FromTracks(IReadOnlyList<MediaItem> media, TripPath path)
    {
        if (path.Coverage is null) return null;
        var photos = media.Where(m => m.Taken?.Wall is not null && m.Fix is not null)
            .Select(m => (Media: m, Wall: m.Taken!.Wall!.Value.InUtc().ToInstant(), At: new GeoPoint(m.Fix!.Latitude, m.Fix.Longitude))).ToList();
        if (photos.Count == 0) return null;

        (double Score, int Matched, double Median) Score(Duration u)
        {
            var distances = new List<double>();
            var total = 0.0;
            foreach (var (_, wall, at) in photos)
            {
                if (path.Measured(wall - u) is { } s)
                {
                    var d = Geodesy.DistanceKm(at, s.At) * 1000;
                    distances.Add(d);
                    total += Math.Min(d, CapMetres);
                }
                else total += CapMetres;
            }
            distances.Sort();
            return (total / photos.Count, distances.Count, distances.Count == 0 ? double.MaxValue : distances[distances.Count / 2]);
        }

        Duration Best(Duration from, Duration to, Duration step)
        {
            var best = from;
            var bestScore = double.MaxValue;
            for (var u = from; u <= to; u += step)
            {
                var (score, matched, _) = Score(u);
                // Ties go to the offset closest to the middle of the window, so a refinement never wanders off.
                if (matched > 0 && (score < bestScore - 1e-9 || Math.Abs(score - bestScore) <= 1e-9 && Abs(u - (from + (to - from) / 2)) < Abs(best - (from + (to - from) / 2))))
                {
                    best = u;
                    bestScore = score;
                }
            }
            return best;
        }

        var coarse = Best(Duration.FromHours(-14), Duration.FromHours(14), Duration.FromMinutes(15));
        var minute = Best(coarse - Duration.FromMinutes(15), coarse + Duration.FromMinutes(15), Duration.FromMinutes(1));
        var second = Best(minute - Duration.FromSeconds(60), minute + Duration.FromSeconds(60), Duration.FromSeconds(1));
        var (_, count, median) = Score(second);
        if (count < Math.Min(2, photos.Count) || median > 1000) return null;

        // The residual: how far each photo's own best moment lies from the camera's, typically.
        var shifts = new List<double>();
        ClockAnchor? anchor = null;
        var closest = double.MaxValue;
        foreach (var (m, wall, at) in photos)
        {
            if (path.Measured(wall - second) is not { } s) continue;
            var d = Geodesy.DistanceKm(at, s.At) * 1000;
            if (d < closest)
            {
                closest = d;
                anchor = new ClockAnchor(m.Id, wall - second);
            }
            var bestShift = 0;
            var bestD = d;
            for (var k = -120; k <= 120; k += 2)
            {
                if (path.Measured(wall - second + Duration.FromSeconds(k)) is { } x && Geodesy.DistanceKm(at, x.At) * 1000 is var dk && dk < bestD - 0.01)
                {
                    bestD = dk;
                    bestShift = k;
                }
            }
            shifts.Add(Math.Abs(bestShift));
        }
        shifts.Sort();
        var residual = shifts.Count == 0 ? (Duration?)null : Duration.FromSeconds(Math.Round(shifts[shifts.Count / 2]));
        return new ClockEstimate(second, ClockBasis.Calibrated, anchor, residual, count);
    }

    /// <summary>
    /// From photos at the airports of timed journeys: a photo at the departure airport was taken in the hours before the
    /// departure, one at the arrival airport in the hours after. The quarter hour that agrees with all of them wins; of
    /// several, the one nearest the zone of the place.
    /// </summary>
    public static ClockEstimate? FromJourneys(IReadOnlyList<MediaItem> media, IReadOnlyList<TripSnapshot> trips)
    {
        var rules = new List<(Instant Wall, Instant From, Instant To, Duration Local, Id<MediaItem> Media)>();
        foreach (var trip in trips)
        {
            var places = trip.Places.Where(p => p.Latitude is not null && p.Longitude is not null).ToDictionary(p => p.Id);
            foreach (var leg in trip.Legs.Where(l => l.Kind == "flight" && l.Start is not null && l.End is not null))
            {
                foreach (var m in media.Where(m => m.Taken?.Wall is not null && m.Fix is not null))
                {
                    var at = new GeoPoint(m.Fix!.Latitude, m.Fix.Longitude);
                    var wall = m.Taken!.Wall!.Value.InUtc().ToInstant();
                    if (places.TryGetValue(leg.From, out var from) && Near(at, from))
                    {
                        rules.Add((wall, leg.Start!.Value - Duration.FromHours(4), leg.Start.Value, LocalOffset(from, leg.Start.Value), m.Id));
                    }
                    else if (places.TryGetValue(leg.To, out var to) && Near(at, to))
                    {
                        rules.Add((wall, leg.End!.Value, leg.End.Value + Duration.FromHours(4), LocalOffset(to, leg.End.Value), m.Id));
                    }
                }
            }
        }
        if (rules.Count == 0) return null;
        Duration? best = null;
        for (var u = Duration.FromHours(-14); u <= Duration.FromHours(14); u += Duration.FromMinutes(15))
        {
            if (!rules.All(r => r.Wall - u >= r.From && r.Wall - u <= r.To)) continue;
            var expected = rules[0].Local;
            if (best is null || Abs(u - expected) < Abs(best.Value - expected)) best = u;
        }
        return best is { } b ? new ClockEstimate(b, ClockBasis.Calibrated, new ClockAnchor(rules[0].Media, rules[0].Wall - b), null, rules.Count) : null;

        static bool Near(GeoPoint a, TripPlace p) => Geodesy.DistanceKm(a, new GeoPoint(p.Latitude!.Value, p.Longitude!.Value)) <= 3;

        static Duration LocalOffset(TripPlace p, Instant at) =>
            p.Zone is not null && DateTimeZoneProviders.Tzdb.GetZoneOrNull(p.Zone) is { } z ? Duration.FromTicks(z.GetUtcOffset(at).ToTimeSpan().Ticks) : Duration.Zero;
    }

    /// <summary>
    /// The camera's clock from photos someone dated: one gives the offset, two or more a line with drift, fitted to the
    /// earliest and the latest.
    /// </summary>
    /// <param name="anchors">Each photo's wall time and the instant it was taken.</param>
    /// <returns>The clock's UTC offset at the first anchor's wall time, the drift per day, and that wall time.</returns>
    public static (Duration ClockUtcOffset, Duration? DriftPerDay, LocalDateTime Reference)? FromAnchors(IReadOnlyList<(LocalDateTime Wall, Instant At)> anchors)
    {
        if (anchors.Count == 0) return null;
        var ordered = anchors.OrderBy(a => a.Wall).ToList();
        var (w1, a1) = ordered[0];
        var u1 = w1.InUtc().ToInstant() - a1;
        if (ordered.Count == 1) return (u1, null, w1);
        var (w2, a2) = ordered[^1];
        var u2 = w2.InUtc().ToInstant() - a2;
        var days = (w2.InUtc().ToInstant() - w1.InUtc().ToInstant()).TotalDays;
        if (days <= 0) return (u1, null, w1);
        // The clock's offset grows by this much per day: a clock that runs fast shows later and later times.
        var drift = Duration.FromTicks((long)((u2 - u1).BclCompatibleTicks / days));
        return (u1, drift == Duration.Zero ? null : drift, w1);
    }

    private static Duration Abs(Duration d) => d < Duration.Zero ? -d : d;
}
