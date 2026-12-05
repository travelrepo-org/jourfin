using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Tracks;
using NodaTime;

namespace Jourfin.Application.Recordings;

/// <summary>A range along a built track, in metres from its start; gaps between sections do not count.</summary>
/// <param name="From">Start.</param>
/// <param name="To">End.</param>
public readonly record struct TrackRange(double From, double To)
{
    /// <summary>Its length.</summary>
    public double Length => To - From;

    /// <summary>The same range with its ends in order and within a track of the given length.</summary>
    /// <param name="length">The track's length.</param>
    public TrackRange Clamp(double length)
    {
        var (a, b) = From <= To ? (From, To) : (To, From);
        return new TrackRange(Math.Clamp(a, 0, length), Math.Clamp(b, 0, length));
    }
}

/// <summary>A point of a built track with where it lies along it.</summary>
/// <param name="Point">The point.</param>
/// <param name="Along">Metres from the start.</param>
/// <param name="Section">Its section.</param>
public readonly record struct AlongPoint(BuiltPoint Point, double Along, int Section);

/// <summary>
/// What the track editor's tools do (T08, TRACKS.md §4), without a window: between a selected range and times, and
/// from a tool to the commands of T06. Every tool is one or more commands, so it is undoable and open to an assistant.
/// </summary>
public static class TrackEditing
{
    /// <summary>The built points in order with their distance along the track.</summary>
    /// <param name="built">The built track.</param>
    public static IReadOnlyList<AlongPoint> Along(BuiltTrack built)
    {
        var result = new List<AlongPoint>();
        double along = 0;
        for (var s = 0; s < built.Sections.Count; s++)
        {
            var section = built.Sections[s];
            for (var i = 0; i < section.Count; i++)
            {
                if (i > 0) along += Metres(section[i - 1], section[i]);
                result.Add(new AlongPoint(section[i], along, s));
            }
        }
        return result;
    }

    /// <summary>The time at a distance along the track, interpolated between the points around it; null where there is none.</summary>
    /// <param name="points">The points with their distances.</param>
    /// <param name="metres">The distance.</param>
    public static Instant? TimeAt(IReadOnlyList<AlongPoint> points, double metres)
    {
        if (points.Count == 0) return null;
        var i = 0;
        while (i + 1 < points.Count && points[i + 1].Along < metres) i++;
        var a = points[i];
        if (i + 1 >= points.Count || a.Along >= metres) return a.Point.Time;
        var b = points[i + 1];
        if (a.Point.Time is not { } ta || b.Point.Time is not { } tb) return a.Point.Time ?? b.Point.Time;
        var f = b.Along - a.Along > 0 ? (metres - a.Along) / (b.Along - a.Along) : 0;
        return ta + (tb - ta) * f;
    }

    /// <summary>The distance at a time: the first point at or after it.</summary>
    /// <param name="points">The points with their distances.</param>
    /// <param name="time">The time.</param>
    public static double? MetresAt(IReadOnlyList<AlongPoint> points, Instant time) =>
        points.FirstOrDefault(p => p.Point.Time >= time) is { Point.Time: not null } p ? p.Along : null;

    /// <summary>The times a range spans, when its ends have times.</summary>
    public static TimeRange? Times(IReadOnlyList<AlongPoint> points, TrackRange range)
    {
        if (TimeAt(points, range.From) is not { } a || TimeAt(points, range.To) is not { } b || b <= a) return null;
        // A range that reaches an end of the track takes the end point along: ranges end before their last moment.
        if (points.Count > 0 && range.To >= points[^1].Along - 0.5) b += Duration.FromSeconds(1);
        return new TimeRange(a, b);
    }

    /// <summary>"from 1.2 km to 3.8 km, 2.6 km, 41 minutes": what a screen reader says about a range.</summary>
    /// <param name="points">The points with their distances.</param>
    /// <param name="range">The range.</param>
    /// <param name="strings">The interface strings.</param>
    public static string Describe(IReadOnlyList<AlongPoint> points, TrackRange range, Strings strings)
    {
        string Km(double m) => (m / 1000).ToString("0.0", strings.Culture);
        var text = strings.Format("RangeAnnounce", Km(range.From), Km(range.To), Km(range.Length));
        return Times(points, range) is { } t ? text + ", " + strings.Format("Minutes", (int)Math.Round((t.To - t.From).TotalMinutes)) : text;
    }

    /// <summary>
    /// "Cut out": takes the range out of every recording part it touches. Parts without time cannot be cut by time; an
    /// empty list then says there is nothing to cut.
    /// </summary>
    public static IReadOnlyList<DocumentCommand> Cut(Project project, Track track, IReadOnlyList<AlongPoint> points, TrackRange range)
    {
        if (Times(points, range) is not { } times) return [];
        return [.. RecordingParts(project, track, times).Select(p => (DocumentCommand)new CutRange(track.Id, p.Id, times))];
    }

    /// <summary>"Keep only": recording parts keep only the range; timed parts outside it go.</summary>
    public static IReadOnlyList<DocumentCommand> KeepOnly(Project project, Track track, IReadOnlyList<AlongPoint> points, TrackRange range)
    {
        if (Times(points, range) is not { } times) return [];
        var commands = new List<DocumentCommand>();
        foreach (var part in track.Parts)
        {
            var span = TrackEdits.SpanOf(part, project);
            if (span is null) continue;
            if (span.To <= times.From || span.From >= times.To)
            {
                commands.Add(new RemovePart(track.Id, part.Id));
                continue;
            }
            if (part is RecordingPart)
            {
                var keep = new TimeRange(Instant.Max(span.From, times.From), Instant.Min(span.To, times.To));
                if (keep != span) commands.Add(new SetPartRange(track.Id, part.Id, keep));
            }
        }
        return commands;
    }

    /// <summary>"Split the track here", at the start of the range.</summary>
    public static DocumentCommand? Split(Track track, IReadOnlyList<AlongPoint> points, TrackRange range) =>
        TimeAt(points, range.From) is { } at ? new SplitTrack(track.Id, at, Id<Track>.New(), Guid.CreateVersion7()) : null;

    /// <summary>The pause that lies most within a range, for "Trim only the pause".</summary>
    public static BuiltPause? PauseIn(BuiltTrack built, IReadOnlyList<AlongPoint> points, TrackRange range) =>
        Times(points, range) is { } t
            ? built.Pauses.Where(p => p.To > t.From && p.From < t.To).OrderByDescending(p => (Instant.Min(p.To, t.To) - Instant.Max(p.From, t.From)).TotalSeconds).FirstOrDefault()
            : null;

    /// <summary>
    /// A point the person clicks while drawing, snapped within <paramref name="radiusMetres"/> to a photo with a position
    /// (it then takes the photo's time) or else to a point of a recording (its time and height); otherwise as clicked.
    /// </summary>
    public static Waypoint Snap(Project project, GeoPosition clicked, double radiusMetres, Instant? time = null)
    {
        var at = new GeoPoint(clicked.Latitude, clicked.Longitude);
        var photo = project.Library.Where(m => m.Position is { Provenance: Provenance.Measured or Provenance.Manual })
            .Select(m => (Media: m, Metres: Geodesy.DistanceKm(at, new GeoPoint(m.Position!.Latitude, m.Position.Longitude)) * 1000))
            .Where(x => x.Metres <= radiusMetres).OrderBy(x => x.Metres).Select(x => x.Media).FirstOrDefault();
        if (photo is not null) return new Waypoint(new GeoPosition(photo.Position!.Latitude, photo.Position.Longitude), photo.Taken?.Instant, photo.Position.Altitude, photo.Id);
        var recorded = project.Recordings.Where(r => !r.ReferenceOnly.Value).SelectMany(r => r.Points)
            .Select(p => (Point: p, Metres: Geodesy.DistanceKm(at, new GeoPoint(p.Latitude, p.Longitude)) * 1000))
            .Where(x => x.Metres <= radiusMetres).OrderBy(x => x.Metres).Select(x => (RecordedPoint?)x.Point).FirstOrDefault();
        if (recorded is { } r1) return new Waypoint(new GeoPosition(r1.Latitude, r1.Longitude), r1.Time ?? time, r1.Elevation);
        return new Waypoint(clicked, time);
    }

    /// <summary>A leg from a journey of a linked trip, such as the flight from Frankfurt, with its places and times.</summary>
    public static LegPart LegFromTrip(TripLeg leg) => new()
    {
        Id = Guid.CreateVersion7(),
        Join = TrackJoin.Gap,
        Kind = leg.Kind is "flight" or "train" or "ferry" or "bus" or "car" ? leg.Kind : "other",
        From = new LegEnd(Place: leg.From),
        To = new LegEnd(Place: leg.To),
        Shape = leg.Kind == "flight" ? LegShape.GreatCircle : LegShape.Straight,
        Start = leg.Start,
        End = leg.End,
    };

    /// <summary>
    /// An end of a leg drawn by clicks: a place of a linked trip within the radius (place to place, such as Frankfurt
    /// airport to Tokyo), else a photo with a measured or manual position, else the point as clicked.
    /// </summary>
    public static LegEnd LegEndAt(Project project, GeoPosition clicked, double radiusMetres)
    {
        var at = new GeoPoint(clicked.Latitude, clicked.Longitude);
        var place = project.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null && p.Longitude is not null)
            .Select(p => (Place: p, Metres: Geodesy.DistanceKm(at, new GeoPoint(p.Latitude!.Value, p.Longitude!.Value)) * 1000))
            .Where(x => x.Metres <= radiusMetres).OrderBy(x => x.Metres).Select(x => x.Place).FirstOrDefault();
        if (place is not null) return new LegEnd(Place: place.Id);
        var photo = Snap(project, clicked, radiusMetres);
        return photo.Media is { } media ? new LegEnd(Media: media) : new LegEnd(Point: clicked);
    }

    /// <summary>The recorded point nearest to a position, for "move" and "remove", when one lies within the radius.</summary>
    public static (Guid Part, Instant Time)? NearestRecorded(Track track, IReadOnlyList<AlongPoint> points, GeoPosition at, double radiusMetres)
    {
        var recordingParts = track.Parts.OfType<RecordingPart>().Select(p => p.Id).ToHashSet();
        var here = new GeoPoint(at.Latitude, at.Longitude);
        var best = points.Where(p => p.Point.Provenance is Provenance.Measured or Provenance.Manual && p.Point.Time is not null && recordingParts.Contains(p.Point.Part))
            .Select(p => (p.Point, Metres: Geodesy.DistanceKm(here, new GeoPoint(p.Point.Latitude, Geodesy.Normalize(p.Point.Longitude))) * 1000))
            .Where(x => x.Metres <= radiusMetres).OrderBy(x => x.Metres).Select(x => (BuiltPoint?)x.Point).FirstOrDefault();
        return best is { } b ? (b.Part, b.Time!.Value) : null;
    }

    /// <summary>Metres a screen pixel covers at a zoom and latitude, for snapping by pixels.</summary>
    public static double MetresPerPixel(double zoom, double latitude) => 156_543.034 * Math.Cos(latitude * Math.PI / 180) / Math.Pow(2, zoom);

    private static IEnumerable<RecordingPart> RecordingParts(Project project, Track track, TimeRange times) =>
        track.Parts.OfType<RecordingPart>().Where(p => TrackEdits.SpanOf(p, project) is { } s && s.To > times.From && s.From < times.To);

    private static double Metres(BuiltPoint a, BuiltPoint b) => Geodesy.DistanceKm(new GeoPoint(a.Latitude, a.Longitude), new GeoPoint(b.Latitude, b.Longitude)) * 1000;
}
