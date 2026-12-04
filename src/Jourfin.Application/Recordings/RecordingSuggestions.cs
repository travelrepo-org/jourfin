using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo;
using NodaTime;

namespace Jourfin.Application.Recordings;

/// <summary>
/// What Jourfin suggests about recordings (TRACKS.md §§2.2, 2.5): which recordings record the same way and which of
/// them to use, and which consecutive recordings of one device to join. Suggestions only; the person's answers stay.
/// </summary>
public static class RecordingSuggestions
{
    /// <summary>Two recordings overlapping in time by at least this share of each may be the same way.</summary>
    public const double SameWayOverlap = 0.8;

    /// <summary>…when their positions at the same moments lie within this many metres (median).</summary>
    public const double SameWayMetres = 30;

    /// <summary>Recordings of one device whose gap is at most this long are suggested to join.</summary>
    public static readonly Duration JoinGap = Duration.FromMinutes(30);

    /// <summary>The reason shown for a same-way suggestion.</summary>
    public const string SameWayReason = "Suggestion.SameWay";

    /// <summary>The reason shown for a join suggestion.</summary>
    public const string JoinReason = "Suggestion.JoinRecordings";

    /// <summary>
    /// The new recordings with their suggestions, and the existing ones that change because a new one is more precise.
    /// An existing recording the person already answered for keeps its answer.
    /// </summary>
    /// <param name="existing">The project's recordings.</param>
    /// <param name="added">New recordings, not yet in the project.</param>
    /// <param name="newGroup">Makes ids for join groups.</param>
    public static (ValueList<Recording> Added, ValueList<Recording> Changed) For(IReadOnlyList<Recording> existing, IReadOnlyList<Recording> added, Func<Guid>? newGroup = null)
    {
        newGroup ??= Guid.CreateVersion7;
        var current = added.ToDictionary(r => r.Id);
        var changed = new Dictionary<Id<Recording>, Recording>();
        Recording Get(Recording r) => current.TryGetValue(r.Id, out var a) ? a : changed.TryGetValue(r.Id, out var c) ? c : r;
        void Set(Recording r)
        {
            if (current.ContainsKey(r.Id)) current[r.Id] = r;
            else changed[r.Id] = r;
        }

        // The same way recorded twice: the more precise one is used, the other kept as a reference.
        var pool = existing.Concat(added).ToList();
        foreach (var fresh in added)
        {
            foreach (var other in pool.Where(o => o.Id != fresh.Id && !(added.Contains(o) && added.IndexOf(o) > added.IndexOf(fresh))))
            {
                var a = Get(fresh);
                var b = Get(other);
                if (a.SameAs is not null || b.SameAs is not null && b.SameAs != a.Id) continue;
                if (!SameWay(a, b)) continue;
                var (keep, reference) = Precision(a).CompareTo(Precision(b)) > 0 ? (a, b) : (b, a);
                if (reference.ReferenceOnly.IsOverridden || keep.ReferenceOnly.IsOverridden) continue;
                Set(keep with { SameAs = reference.Id, ReferenceOnly = keep.ReferenceOnly.WithSuggestion(new Suggestion<bool>(false, SuggestionBasis.Content, 0.8, SameWayReason)) });
                Set(reference with { SameAs = keep.Id, ReferenceOnly = reference.ReferenceOnly.WithSuggestion(new Suggestion<bool>(true, SuggestionBasis.Content, 0.8, SameWayReason)) });
                break;
            }
        }

        // Consecutive recordings of one device, in time order: one suggested group each.
        foreach (var device in added.Where(r => !IsHistory(r) && r.Span is not null).GroupBy(r => (r.Device ?? "", r.SourceFormat)))
        {
            var ordered = device.Select(Get).OrderBy(r => r.Span!.From).ToList();
            var run = new List<Recording> { ordered[0] };
            void Close()
            {
                if (run.Count >= 2)
                {
                    var group = newGroup();
                    foreach (var r in run) Set(Get(r) with { JoinGroup = Suggested<Guid?>.Of(new Suggestion<Guid?>(group, SuggestionBasis.Content, 0.7, JoinReason)) });
                }
            }
            for (var i = 1; i < ordered.Count; i++)
            {
                var gap = ordered[i].Span!.From - run[^1].Span!.To;
                if (gap <= JoinGap && gap >= -Duration.FromMinutes(1))
                {
                    run.Add(ordered[i]);
                }
                else
                {
                    Close();
                    run = [ordered[i]];
                }
            }
            Close();
        }
        return (added.Select(r => current[r.Id]).ToValueList(), changed.Values.OrderBy(r => r.Id).ToValueList());
    }

    /// <summary>Whether two recordings record the same way: enough overlap in time and close positions at the same moments.</summary>
    public static bool SameWay(Recording a, Recording b)
    {
        if (a.Span is not { } sa || b.Span is not { } sb) return false;
        var from = Instant.Max(sa.From, sb.From);
        var to = Instant.Min(sa.To, sb.To);
        // Both recordings lie at least 80 % in the shared time: a short piece inside a long recording is a part, not a duplicate.
        var longer = Duration.Max(sa.To - sa.From, sb.To - sb.From);
        if (to <= from || longer <= Duration.Zero || (to - from) / longer < SameWayOverlap) return false;
        var pa = Timed(a);
        var pb = Timed(b);
        var samples = pa.Where(p => p.Time >= from && p.Time <= to).ToList();
        if (samples.Count == 0) return false;
        var step = Math.Max(1, samples.Count / 200);
        var distances = new List<double>();
        for (var i = 0; i < samples.Count; i += step)
        {
            if (At(pb, samples[i].Time!.Value) is { } q) distances.Add(Geodesy.DistanceKm(new GeoPoint(samples[i].Latitude, samples[i].Longitude), q) * 1000);
        }
        if (distances.Count == 0) return false;
        distances.Sort();
        return distances[distances.Count / 2] <= SameWayMetres;
    }

    /// <summary>
    /// How precise a recording is, for choosing between duplicates: a real recording before a history, then recorded
    /// accuracy, then elevation, then points per minute.
    /// </summary>
    public static (int Real, double Accuracy, double Elevation, double Density) Precision(Recording r)
    {
        var points = r.Points.ToList();
        var span = r.Span is { } s ? (s.To - s.From).TotalMinutes : 0;
        return (IsHistory(r) ? 0 : 1, r.Accuracy is { } a ? -a : double.MinValue, points.Count == 0 ? 0 : points.Count(p => p.Elevation is not null) / (double)points.Count, span > 0 ? points.Count / span : 0);
    }

    /// <summary>Whether a recording comes from a long history, which always gives way to a real recording.</summary>
    public static bool IsHistory(Recording r) => r.SourceFormat is "google-history" or "dawarich" or "owntracks";

    private static List<RecordedPoint> Timed(Recording r) => [.. r.Points.Where(p => p.Time is not null).OrderBy(p => p.Time)];

    private static GeoPoint? At(List<RecordedPoint> points, Instant time)
    {
        var index = points.BinarySearch(new RecordedPoint(time, 0, 0, null), Comparer<RecordedPoint>.Create((x, y) => x.Time!.Value.CompareTo(y.Time!.Value)));
        if (index >= 0) return new GeoPoint(points[index].Latitude, points[index].Longitude);
        var next = ~index;
        if (next == 0 || next >= points.Count) return null;
        var (a, b) = (points[next - 1], points[next]);
        var f = (time - a.Time!.Value) / (b.Time!.Value - a.Time!.Value);
        return new GeoPoint(a.Latitude + (b.Latitude - a.Latitude) * f, a.Longitude + (b.Longitude - a.Longitude) * f);
    }

    private static int IndexOf(this IReadOnlyList<Recording> list, Recording r)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Id == r.Id) return i;
        }
        return -1;
    }

    private static bool Contains(this IReadOnlyList<Recording> list, Recording r) => list.IndexOf(r) >= 0;
}
