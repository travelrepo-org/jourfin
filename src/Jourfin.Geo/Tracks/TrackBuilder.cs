using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Geo.Tracks;

/// <summary>One point of a built track.</summary>
/// <param name="Time">When, if the part has time.</param>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east; continuous within a section, so a flight across the date line goes past 180.</param>
/// <param name="Elevation">Metres, if known.</param>
/// <param name="Provenance">How the point is known: measured, manual, interpolated or inferred.</param>
/// <param name="Part">The part it comes from.</param>
/// <param name="Lead">How the line leading to this point is known: interpolated across a gap or a straight join.</param>
public readonly record struct BuiltPoint(Instant? Time, double Latitude, double Longitude, double? Elevation, Provenance Provenance, Guid Part, Provenance Lead);

/// <summary>A stop the pause filter found, with what happens to it.</summary>
/// <param name="From">Start.</param>
/// <param name="To">End.</param>
/// <param name="At">Where.</param>
/// <param name="Action">Keep, collapse or trim.</param>
/// <param name="Decided">Whether someone decided; otherwise it is kept as a suggestion.</param>
public sealed record BuiltPause(Instant From, Instant To, GeoPosition At, PauseAction Action, bool Decided)
{
    /// <summary>How long it lasts.</summary>
    public Duration Length => To - From;
}

/// <summary>Statistics of a track or one part (TRACKS.md §6). Values that need what the track lacks are null, never invented.</summary>
/// <param name="DistanceMetres">Along the line.</param>
/// <param name="TotalTime">From the first to the last timed point.</param>
/// <param name="MovingTime">The total time without pauses.</param>
/// <param name="Ascent">Metres up.</param>
/// <param name="Descent">Metres down.</param>
/// <param name="Highest">The highest point.</param>
/// <param name="Lowest">The lowest point.</param>
/// <param name="SpeedKmh">Distance over moving time.</param>
public sealed record TrackStatistics(double DistanceMetres, Duration? TotalTime, Duration? MovingTime, double? Ascent, double? Descent, double? Highest, double? Lowest, double? SpeedKmh)
{
    /// <summary>Nothing.</summary>
    public static TrackStatistics Empty { get; } = new(0, null, null, null, null, null, null, null);
}

/// <summary>Whether a built track has times.</summary>
public enum TrackTiming
{
    /// <summary>Every point has a time.</summary>
    Timed,

    /// <summary>Some points have one.</summary>
    PartlyTimed,

    /// <summary>None has.</summary>
    Untimed,
}

/// <summary>
/// The route a track's recipe gives (TRACKS.md §3.6): sections of points with provenance, the pauses and statistics.
/// Derived, deterministic and cached by <see cref="Key"/>; never edited directly.
/// </summary>
/// <param name="Sections">Continuous pieces; a gap join or a gap between recordings starts a new one.</param>
/// <param name="Pauses">The pauses found.</param>
/// <param name="Total">Statistics of the whole track.</param>
/// <param name="Parts">Statistics per part.</param>
/// <param name="Key">A hash of the recipe and its inputs.</param>
public sealed record BuiltTrack(ValueList<ValueList<BuiltPoint>> Sections, ValueList<BuiltPause> Pauses, TrackStatistics Total, ValueList<(Guid Part, TrackStatistics Statistics)> Parts, string Key)
{
    /// <summary>All points.</summary>
    public IEnumerable<BuiltPoint> Points => Sections.SelectMany(s => s);

    /// <summary>Whether the track has times.</summary>
    public TrackTiming Timing
    {
        get
        {
            var points = Points.ToList();
            if (points.Count == 0 || points.All(p => p.Time is null)) return TrackTiming.Untimed;
            return points.All(p => p.Time is not null) ? TrackTiming.Timed : TrackTiming.PartlyTimed;
        }
    }

    /// <summary>
    /// The values for template bindings (TRACKS.md §6): <c>track.distance</c>, <c>track.ascent</c>, <c>track.moving_time</c> and
    /// more, formatted for a culture. A value the track does not have is left out, so its template falls back.
    /// </summary>
    /// <param name="culture">How numbers are written.</param>
    public IReadOnlyDictionary<string, string> Bindings(System.Globalization.CultureInfo culture)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var t = Total;
        if (Points.Any()) values["track.distance"] = (t.DistanceMetres / 1000).ToString(t.DistanceMetres < 10_000 ? "0.0" : "#,0", culture) + " km";
        if (t.Ascent is { } up) values["track.ascent"] = up.ToString("#,0", culture) + " m";
        if (t.Descent is { } down) values["track.descent"] = down.ToString("#,0", culture) + " m";
        if (t.Highest is { } high) values["track.highest"] = high.ToString("#,0", culture) + " m";
        if (t.MovingTime is { } moving) values["track.moving_time"] = Clock(moving);
        if (t.TotalTime is { } total) values["track.total_time"] = Clock(total);
        if (t.SpeedKmh is { } speed) values["track.speed"] = speed.ToString("0.0", culture) + " km/h";
        return values;
    }

    private static string Clock(Duration d) => $"{(int)d.TotalHours}:{d.Minutes:00}";

    /// <summary>
    /// A time on the track's time axis, which skips trimmed pauses: what profiles by time and animations use. Points keep
    /// their real times; this is where a trimmed pause leaves no hole.
    /// </summary>
    /// <param name="time">A real time of the track.</param>
    public Duration Axis(Instant time)
    {
        var first = Points.Where(p => p.Time is not null).Select(p => p.Time!.Value).DefaultIfEmpty(time).Min();
        var skipped = Duration.Zero;
        foreach (var pause in Pauses.Where(p => p.Action == PauseAction.Trim))
        {
            if (time >= pause.To) skipped += pause.Length;
            else if (time > pause.From) skipped += time - pause.From;
        }
        return time - first - skipped;
    }
}

/// <summary>Builds tracks (TRACKS.md §3): a pure function of the recipe and the project's recordings, photos and trip places.</summary>
public interface ITrackBuilder
{
    /// <summary>The route a track gives in a project.</summary>
    /// <param name="track">The track.</param>
    /// <param name="project">The project with its recordings, photos and trips.</param>
    BuiltTrack Build(Track track, Project project);
}

/// <summary>The track builder: parts, joins, then the filters in their order, then statistics.</summary>
public sealed class TrackBuilder : ITrackBuilder
{
    /// <summary>The longest gap in time that joins directly; longer ones are drawn as interpolated (see <see cref="DirectGap"/>).</summary>
    public static readonly Duration JoinGap = Duration.FromMinutes(2);

    /// <summary>The builder.</summary>
    public static TrackBuilder Instance { get; } = new();

    private sealed record Raw(Instant? Time, double Lat, double Lon, double? Ele, Provenance Provenance, Guid Part, Provenance Lead, bool Fixed);

    /// <inheritdoc />
    public BuiltTrack Build(Track track, Project project)
    {
        var sections = new List<List<Raw>>();
        foreach (var part in track.Parts)
        {
            var pieces = Points(part, project).Where(p => p.Count > 0).ToList();
            for (var i = 0; i < pieces.Count; i++)
            {
                // The first piece connects by the part's join; pieces within a part (segments, cuts) connect directly.
                var join = i == 0 ? part.Join : track.Parts.Count == 0 ? TrackJoin.Direct : part.Join == TrackJoin.Gap ? TrackJoin.Gap : TrackJoin.Direct;
                Append(sections, pieces[i], sections.Count == 0 ? TrackJoin.Gap : join);
            }
        }
        var kinds = track.Parts.ToDictionary(p => p.Id, p => p.Kind ?? track.Kind);
        var filters = track.Filters;
        if (filters.Spikes) sections = [.. sections.Select(s => Spikes(s, kinds))];
        if (filters.Smooth != SmoothStrength.Off) sections = [.. sections.Select(s => Smooth(s, Sigma(filters.Smooth)))];
        if (filters.Simplify) sections = [.. sections.Select(s => Simplify(s, filters.SimplifyMetres))];
        var pauses = new List<BuiltPause>();
        if (filters.Pauses) sections = [.. sections.Select(s => Pauses(s, filters, pauses))];
        sections = [.. sections.Select(s => Elevation(s, filters))];
        sections = [.. sections.Where(s => s.Count > 0).Select(Unwrap)];

        var built = sections.Select(s => s.Select(p => new BuiltPoint(p.Time, p.Lat, p.Lon, p.Ele, p.Provenance, p.Part, p.Lead)).ToValueList()).ToValueList();
        var total = Statistics(built, pauses);
        var perPart = track.Parts.Select(p => (p.Id, Statistics(built.Select(s => s.Where(x => x.Part == p.Id).ToValueList()).Where(s => s.Count > 0).ToValueList(),
            pauses.Where(x => built.SelectMany(s => s).Any(b => b.Part == p.Id && b.Time >= x.From && b.Time <= x.To)).ToList()))).ToValueList();
        return new BuiltTrack(built, pauses.ToValueList(), total, perPart, Key(track, project));
    }

    /// <summary>
    /// The cache key of a track's build: a hash of its recipe and of the inputs it reads, so a changed recipe, recording,
    /// photo position or trip place gives a new key and nothing else does.
    /// </summary>
    /// <param name="track">The track.</param>
    /// <param name="project">The project.</param>
    public static string Key(Track track, Project project)
    {
        var recordings = track.Recordings.Select(id => project.Recordings.FirstOrDefault(r => r.Id == id)).OfType<Recording>()
            .Select(r => (object)new { r.Id, r.Original, Points = r.Points.Count(), r.Span });
        // Only what photos give by themselves: positions fusion derives never change a track (and so never loop back).
        var media = project.Library.Where(m => m.OwnPosition is not null).Select(m => (object)new { m.Id, Position = m.OwnPosition, m.Taken?.Instant });
        var places = project.TripSnapshots.SelectMany(t => t.Places).Select(p => (object)new { p.Id, p.Latitude, p.Longitude });
        var chapters = project.Storyboard.Chapters.Select(c => (object)new { c.Id, Media = c.Media.Value });
        var json = JsonSerializer.Serialize(new { track, recordings, media, places, chapters, Version = 1 });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..32];
    }

    // ---- parts ----

    private static IEnumerable<List<Raw>> Points(TrackPart part, Project project) => part switch
    {
        RecordingPart r => FromRecording(r, project),
        DrawnPart d => [FromDrawn(d, project)],
        PhotosPart p => [FromPhotos(p, project)],
        LegPart l => [FromLeg(l, project)],
        _ => [],
    };

    private static IEnumerable<List<Raw>> FromRecording(RecordingPart part, Project project)
    {
        if (project.Recordings.FirstOrDefault(r => r.Id == part.Recording) is not { } recording) yield break;
        var segments = recording.Segments.Select((s, i) => (s, i)).Where(x => part.Segments is null || part.Segments.Contains(x.i)).Select(x => x.s).ToList();
        if (part.Reversed) segments.Reverse();
        foreach (var segment in segments)
        {
            var source = part.Reversed ? segment.Points.Reverse().ToList() : segment.Points.ToList();
            var along = 0.0;
            RecordedPoint? previous = null;
            var piece = new List<Raw>();
            foreach (var point in source)
            {
                if (previous is { } prev) along += Metres(prev.Latitude, prev.Longitude, point.Latitude, point.Longitude);
                previous = point;
                // A reversed part runs the other way: its times would go backwards, so it has none.
                var time = part.Reversed ? null : point.Time;
                var edit = part.Edits.FirstOrDefault(e => e.Time is { } t ? t == point.Time : e.AtMetres is { } m && Math.Abs(m - along) < 0.5);
                if (edit is { Remove: true }) continue;
                if (part.Keep is { } keep && time is { } kt && (kt < keep.From || kt > keep.To)) continue;
                if (time is { } ct && part.Cuts.Any(c => ct >= c.From && ct < c.To))
                {
                    if (piece.Count > 0) yield return Fix(piece);
                    piece = [];
                    continue;
                }
                piece.Add(edit?.MoveTo is { } to
                    ? new Raw(time, to.Latitude, to.Longitude, point.Elevation, Provenance.Manual, part.Id, Provenance.Manual, true)
                    : new Raw(time, point.Latitude, point.Longitude, point.Elevation, Provenance.Measured, part.Id, Provenance.Measured, false));
            }
            if (piece.Count > 0) yield return Fix(piece);
        }
    }

    /// <summary>The ends of a piece stay where they are under every filter: they are cut edges or a part's ends.</summary>
    private static List<Raw> Fix(List<Raw> piece)
    {
        piece[0] = piece[0] with { Fixed = true };
        piece[^1] = piece[^1] with { Fixed = true };
        return piece;
    }

    private static List<Raw> FromDrawn(DrawnPart part, Project project)
    {
        var points = new List<Raw>();
        foreach (var w in part.Waypoints)
        {
            var photo = w.Media is { } id ? project.Library.FirstOrDefault(m => m.Id == id) : null;
            var (lat, lon) = photo?.OwnPosition is { } p ? (p.Latitude, p.Longitude) : (w.At.Latitude, w.At.Longitude);
            var time = w.Time ?? photo?.Taken?.Instant;
            // Drawn and snapped points are known by hand, never as measured.
            points.Add(new Raw(time, lat, lon, w.Elevation ?? photo?.OwnPosition?.Altitude, Provenance.Manual, part.Id, Provenance.Manual, true));
        }
        return points;
    }

    private static List<Raw> FromPhotos(PhotosPart part, Project project)
    {
        var select = part.Select;
        IEnumerable<MediaItem> media = project.Library;
        if (select.Media is { } ids) media = media.Where(m => ids.Contains(m.Id));
        if (select.Chapter is { } chapter && project.Storyboard.Chapters.FirstOrDefault(c => c.Id == chapter) is { } c) media = media.Where(m => c.Media.Value.Contains(m.Id));
        if (select.Range is { } range) media = media.Where(m => m.Taken?.Instant is { } t && t >= range.From && t < range.To);
        if (select.Camera is { } camera) media = media.Where(m => m.Camera == camera);
        return [.. media.Where(m => m.OwnPosition is not null)
            .OrderBy(m => m.Taken?.Instant ?? Instant.MaxValue).ThenBy(m => m.Id.Value)
            .Select(m => new Raw(m.Taken?.Instant, m.OwnPosition!.Latitude, m.OwnPosition.Longitude, m.OwnPosition.Altitude, m.OwnPosition.Provenance, part.Id, Provenance.Interpolated, true))];
    }

    private static List<Raw> FromLeg(LegPart part, Project project)
    {
        if (End(part.From, project) is not { } a || End(part.To, project) is not { } b) return [];
        var points = part.Shape == LegShape.Straight
            ? [new GeoPoint(a.Latitude, a.Longitude), new GeoPoint(b.Latitude, b.Longitude)]
            : Geodesy.GreatCircle(new GeoPoint(a.Latitude, a.Longitude), new GeoPoint(b.Latitude, b.Longitude), 64);
        var distances = new List<double> { 0 };
        for (var i = 1; i < points.Count; i++) distances.Add(distances[^1] + Metres(points[i - 1].Latitude, points[i - 1].Longitude, points[i].Latitude, points[i].Longitude));
        var raws = new List<Raw>();
        for (var i = 0; i < points.Count; i++)
        {
            Instant? time = part.Start is { } s && part.End is { } e && distances[^1] > 0 ? s + (e - s) * (distances[i] / distances[^1]) : i == 0 ? part.Start : i == points.Count - 1 ? part.End : null;
            raws.Add(new Raw(time, points[i].Latitude, points[i].Longitude, null, Provenance.Inferred, part.Id, Provenance.Inferred, i == 0 || i == points.Count - 1));
        }
        return raws;
    }

    private static GeoPosition? End(LegEnd end, Project project)
    {
        if (end.Point is { } p) return p;
        if (end.Media is { } id && project.Library.FirstOrDefault(m => m.Id == id)?.OwnPosition is { } position) return new GeoPosition(position.Latitude, position.Longitude);
        if (end.Place is { } place && project.TripSnapshots.SelectMany(t => t.Places).FirstOrDefault(x => x.Id == place) is { Latitude: { } lat, Longitude: { } lon }) return new GeoPosition(lat, lon);
        return null;
    }

    // ---- joins ----

    private static void Append(List<List<Raw>> sections, List<Raw> piece, TrackJoin join)
    {
        if (join == TrackJoin.Gap || sections.Count == 0)
        {
            sections.Add([.. piece]);
            return;
        }
        var section = sections[^1];
        var last = section[^1];
        var first = piece[0];
        // A point the files share at their seam is one point.
        var start = first.Time == last.Time && Metres(last.Lat, last.Lon, first.Lat, first.Lon) < 1 ? 1 : 0;
        if (start >= piece.Count) return;
        var next = piece[start];
        var lead = join == TrackJoin.Line || next.Time is { } b && last.Time is { } a && b - a > DirectGap(section, piece) ? Provenance.Interpolated : Weaker(next.Lead, Provenance.Measured);
        section.Add(next with { Lead = Weaker(lead, next.Provenance), Fixed = true });
        section.AddRange(piece.Skip(start + 1));
    }

    /// <summary>
    /// How long a gap at a seam may be and still join directly: three times the recording's own interval between
    /// points, at least 30 seconds and at most <see cref="JoinGap"/>. A missing one-minute file of a logger that records
    /// every ten seconds is a gap; the next file starting a few seconds late is not.
    /// </summary>
    private static Duration DirectGap(List<Raw> before, List<Raw> after)
    {
        var intervals = new List<Duration>();
        void Collect(IEnumerable<Raw> points)
        {
            Instant? previous = null;
            foreach (var p in points)
            {
                if (p.Time is { } t && previous is { } q && t > q) intervals.Add(t - q);
                previous = p.Time ?? previous;
            }
        }
        Collect(before.Skip(Math.Max(0, before.Count - 6)));
        Collect(after.Take(6));
        if (intervals.Count == 0) return JoinGap;
        intervals.Sort();
        var limit = intervals[intervals.Count / 2] * 3;
        return limit < Duration.FromSeconds(30) ? Duration.FromSeconds(30) : limit > JoinGap ? JoinGap : limit;
    }

    // ---- filters ----

    private static double Sigma(SmoothStrength s) => s switch { SmoothStrength.Light => 5, SmoothStrength.Medium => 10, _ => 20 };

    /// <summary>Drops measured points that imply an impossible speed for their kind; flights are exempt.</summary>
    private static List<Raw> Spikes(List<Raw> section, IReadOnlyDictionary<Guid, string> kinds)
    {
        var kept = new List<Raw>();
        foreach (var p in section)
        {
            var kind = kinds.TryGetValue(p.Part, out var k) ? k : "walk";
            var limit = kind switch { "flight" => double.PositiveInfinity, "hike" or "walk" or "run" => 30, _ => 300 };
            if (kept.Count > 0 && !p.Fixed && p.Provenance == Provenance.Measured && kept[^1].Time is { } a && p.Time is { } b && b > a)
            {
                var kmh = Metres(kept[^1].Lat, kept[^1].Lon, p.Lat, p.Lon) / 1000 / (b - a).TotalHours;
                if (kmh > limit) continue;
            }
            kept.Add(p);
        }
        return kept;
    }

    /// <summary>A Gaussian over the distance along the line; fixed points (ends, cut edges, drawn and moved points) stay.</summary>
    private static List<Raw> Smooth(List<Raw> section, double sigma)
    {
        if (section.Count < 3) return section;
        var along = new double[section.Count];
        for (var i = 1; i < section.Count; i++) along[i] = along[i - 1] + Metres(section[i - 1].Lat, section[i - 1].Lon, section[i].Lat, section[i].Lon);
        var result = new List<Raw>(section.Count);
        for (var i = 0; i < section.Count; i++)
        {
            var p = section[i];
            if (p.Fixed || p.Provenance != Provenance.Measured)
            {
                result.Add(p);
                continue;
            }
            double weight = 0, lat = 0, lon = 0;
            for (var j = i; j >= 0 && along[i] - along[j] <= 3 * sigma; j--) Add(j);
            for (var j = i + 1; j < section.Count && along[j] - along[i] <= 3 * sigma; j++) Add(j);
            void Add(int j)
            {
                // Smoothing stays within one part: neighbours of another part do not pull the line.
                if (section[j].Part != p.Part) return;
                var d = along[j] - along[i];
                var w = Math.Exp(-d * d / (2 * sigma * sigma));
                weight += w;
                lat += w * section[j].Lat;
                lon += w * section[j].Lon;
            }
            result.Add(p with { Lat = lat / weight, Lon = lon / weight });
        }
        return result;
    }

    /// <summary>Ramer–Douglas–Peucker with a tolerance in metres; fixed points always stay, and times stay on the kept points.</summary>
    private static List<Raw> Simplify(List<Raw> section, double tolerance)
    {
        if (section.Count < 3) return section;
        var keep = new bool[section.Count];
        keep[0] = keep[^1] = true;
        for (var i = 0; i < section.Count; i++) keep[i] |= section[i].Fixed;
        var anchors = Enumerable.Range(0, section.Count).Where(i => keep[i]).ToList();
        for (var k = 1; k < anchors.Count; k++) Rdp(anchors[k - 1], anchors[k]);
        void Rdp(int a, int b)
        {
            if (b - a < 2) return;
            var (best, at) = (0.0, -1);
            for (var i = a + 1; i < b; i++)
            {
                var d = Offset(section[a], section[b], section[i]);
                if (d > best) (best, at) = (d, i);
            }
            if (best <= tolerance) return;
            keep[at] = true;
            Rdp(a, at);
            Rdp(at, b);
        }
        return [.. section.Where((_, i) => keep[i])];
    }

    /// <summary>
    /// Finds stops (at least the minimum time within the radius) and applies their decisions: kept as they are,
    /// collapsed to one place, or trimmed out of the time axis.
    /// </summary>
    private static List<Raw> Pauses(List<Raw> section, TrackFilters filters, List<BuiltPause> found)
    {
        var result = new List<Raw>();
        var i = 0;
        while (i < section.Count)
        {
            var j = i;
            if (section[i].Time is not null)
            {
                while (j + 1 < section.Count && section[j + 1].Time is not null && Metres(section[i].Lat, section[i].Lon, section[j + 1].Lat, section[j + 1].Lon) <= filters.PauseRadius) j++;
            }
            if (j > i && section[j].Time!.Value - section[i].Time!.Value >= filters.PauseMinimum)
            {
                var run = section.GetRange(i, j - i + 1);
                var at = new GeoPosition(run.Average(p => p.Lat), run.Average(p => p.Lon));
                var (from, to) = (run[0].Time!.Value, run[^1].Time!.Value);
                var decision = filters.Decisions.FirstOrDefault(d => d.At >= from && d.At <= to);
                var action = decision?.Action ?? PauseAction.Keep;
                found.Add(new BuiltPause(from, to, at, action, decision is not null));
                switch (action)
                {
                    case PauseAction.Keep:
                        result.AddRange(run);
                        break;
                    case PauseAction.Collapse:
                        result.Add(run[0] with { Lat = at.Latitude, Lon = at.Longitude });
                        result.Add(run[^1] with { Lat = at.Latitude, Lon = at.Longitude });
                        break;
                    case PauseAction.Trim:
                        // One place, its start and end keep their real times; the time axis of views skips the
                        // pause (BuiltTrack.Axis), and the points stay addressable by their recorded times.
                        result.Add(run[0] with { Lat = at.Latitude, Lon = at.Longitude });
                        result.Add(run[^1] with { Lat = at.Latitude, Lon = at.Longitude });
                        break;
                }
                i = j + 1;
                continue;
            }
            result.Add(section[i]);
            i++;
        }
        return result;
    }

    /// <summary>Elevation offsets per part, gaps filled along the distance, then smoothed.</summary>
    private static List<Raw> Elevation(List<Raw> section, TrackFilters filters)
    {
        var points = section.Select(p => filters.Offsets.FirstOrDefault(o => o.Part == p.Part) is { } o && p.Ele is { } e ? p with { Ele = e + o.Metres } : p).ToList();
        if (filters.FillElevation)
        {
            var along = new double[points.Count];
            for (var i = 1; i < points.Count; i++) along[i] = along[i - 1] + Metres(points[i - 1].Lat, points[i - 1].Lon, points[i].Lat, points[i].Lon);
            for (var i = 0; i < points.Count; i++)
            {
                if (points[i].Ele is not null) continue;
                var before = Enumerable.Range(0, i).Reverse().FirstOrDefault(k => points[k].Ele is not null, -1);
                var after = Enumerable.Range(i + 1, points.Count - i - 1).FirstOrDefault(k => points[k].Ele is not null, -1);
                // Only between known heights: no invented heights at the ends.
                if (before < 0 || after < 0) continue;
                var f = along[after] - along[before] > 0 ? (along[i] - along[before]) / (along[after] - along[before]) : 0;
                points[i] = points[i] with { Ele = points[before].Ele + (points[after].Ele - points[before].Ele) * f };
            }
        }
        var window = filters.ElevationSmooth switch { SmoothStrength.Off => 0, SmoothStrength.Light => 1, SmoothStrength.Medium => 2, _ => 4 };
        if (window == 0) return points;
        var smoothed = new List<Raw>(points.Count);
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i].Ele is null)
            {
                smoothed.Add(points[i]);
                continue;
            }
            var near = Enumerable.Range(Math.Max(0, i - window), Math.Min(points.Count, i + window + 1) - Math.Max(0, i - window))
                .Where(k => points[k].Ele is not null && points[k].Part == points[i].Part).Select(k => points[k].Ele!.Value).ToList();
            smoothed.Add(points[i] with { Ele = near.Average() });
        }
        return smoothed;
    }

    /// <summary>Longitudes made continuous within a section, so a line never wraps around the map.</summary>
    private static List<Raw> Unwrap(List<Raw> section)
    {
        var lons = Geodesy.Unwrap(section.Select(p => p.Lon)).ToList();
        return [.. section.Select((p, i) => p with { Lon = lons[i] })];
    }

    // ---- statistics ----

    private static TrackStatistics Statistics(ValueList<ValueList<BuiltPoint>> sections, IReadOnlyList<BuiltPause> pauses)
    {
        if (!sections.Any(s => s.Count > 0)) return TrackStatistics.Empty;
        double distance = 0, up = 0, down = 0;
        var anyClimb = false;
        Duration moving = Duration.Zero;
        var timed = false;
        foreach (var s in sections)
        {
            for (var i = 1; i < s.Count; i++)
            {
                distance += Metres(s[i - 1].Latitude, s[i - 1].Longitude, s[i].Latitude, s[i].Longitude);
                if (s[i - 1].Elevation is { } a && s[i].Elevation is { } b)
                {
                    anyClimb = true;
                    if (b > a) up += b - a;
                    else down += a - b;
                }
                if (s[i - 1].Time is { } t0 && s[i].Time is { } t1 && t1 > t0)
                {
                    timed = true;
                    // Across an interpolated connector (a cut, a missing file) nobody was moving on the track.
                    if (s[i].Lead != Provenance.Interpolated) moving += t1 - t0;
                }
            }
        }
        var times = sections.SelectMany(s => s).Where(p => p.Time is not null).Select(p => p.Time!.Value).ToList();
        Duration? total = times.Count > 1 ? times.Max() - times.Min() : null;
        // Pauses pass on the clock, whatever is decided for them; they are not moving time.
        foreach (var pause in pauses) moving -= pause.Length;
        if (moving < Duration.Zero) moving = Duration.Zero;
        Duration? movingTime = timed ? moving : null;
        var heights = sections.SelectMany(s => s).Where(p => p.Elevation is not null).Select(p => p.Elevation!.Value).ToList();
        return new TrackStatistics(
            distance,
            total,
            movingTime,
            anyClimb ? Math.Round(up, 1) : null,
            anyClimb ? Math.Round(down, 1) : null,
            heights.Count > 0 ? heights.Max() : null,
            heights.Count > 0 ? heights.Min() : null,
            movingTime is { } m && m > Duration.Zero ? distance / 1000 / m.TotalHours : null);
    }

    // ---- geometry ----

    private static double Metres(double lat1, double lon1, double lat2, double lon2) => Geodesy.DistanceKm(new GeoPoint(lat1, lon1), new GeoPoint(lat2, lon2)) * 1000;

    /// <summary>The distance of <paramref name="p"/> from the line through <paramref name="a"/> and <paramref name="b"/>, in metres, in a local flat projection.</summary>
    private static double Offset(Raw a, Raw b, Raw p)
    {
        var k = Math.Cos(a.Lat * Math.PI / 180);
        double X(Raw r) => (r.Lon - a.Lon) * k * 111_320;
        double Y(Raw r) => (r.Lat - a.Lat) * 110_540;
        var (bx, by, px, py) = (X(b), Y(b), X(p), Y(p));
        var length = Math.Sqrt(bx * bx + by * by);
        return length < 1e-9 ? Math.Sqrt(px * px + py * py) : Math.Abs(bx * py - by * px) / length;
    }

    /// <summary>Certainty: measured, then manual, then interpolated, then inferred.</summary>
    public static int Certainty(Provenance p) => p switch { Provenance.Measured => 3, Provenance.Manual => 2, Provenance.Interpolated => 1, _ => 0 };

    private static Provenance Weaker(Provenance a, Provenance b) => Certainty(a) <= Certainty(b) ? a : b;
}
