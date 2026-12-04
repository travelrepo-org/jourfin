using System.Text.Json.Serialization;
using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>How two parts of a track connect (TRACKS.md §3.3).</summary>
public enum TrackJoin
{
    /// <summary>The next part starts where this one ends; a long gap in time is drawn as interpolated.</summary>
    Direct,

    /// <summary>A straight connecting line, interpolated.</summary>
    Line,

    /// <summary>Nothing in between: the track has two sections.</summary>
    Gap,
}

/// <summary>The shape of a leg (TRACKS.md §3.2).</summary>
public enum LegShape
{
    /// <summary>The shortest way on the globe, for flights.</summary>
    GreatCircle,

    /// <summary>A raised curve that reads as a flight on flat maps.</summary>
    Arc,

    /// <summary>A straight line on the map.</summary>
    Straight,
}

/// <summary>What happens to a stop (TRACKS.md §3.4).</summary>
public enum PauseAction
{
    /// <summary>Shown as a dwell.</summary>
    Keep,

    /// <summary>One point, still counted in time.</summary>
    Collapse,

    /// <summary>Taken out of the time axis: profiles by time, animations and moving time skip it.</summary>
    Trim,
}

/// <summary>How strongly positions are smoothed.</summary>
public enum SmoothStrength
{
    /// <summary>Not at all.</summary>
    Off,

    /// <summary>A Gaussian over 5 m.</summary>
    Light,

    /// <summary>A Gaussian over 10 m.</summary>
    Medium,

    /// <summary>A Gaussian over 20 m.</summary>
    Strong,
}

/// <summary>
/// What a suggested track was made from, which also is its key: a trip item with attachments, a group of
/// recordings to join, or one recording (TRACKS.md §§2.2, 2.4, 3.7). Null on a track made by hand.
/// </summary>
/// <param name="Kind"><c>trip</c>, <c>join</c> or <c>recording</c>.</param>
/// <param name="Trip">The trip link, for <c>trip</c>.</param>
/// <param name="Item">The schedule item, for <c>trip</c>.</param>
/// <param name="Group">The join group, for <c>join</c>.</param>
/// <param name="Recording">The recording, for <c>recording</c>.</param>
public sealed record TrackSource(string Kind, Id<TripLink>? Trip = null, Guid? Item = null, Guid? Group = null, Id<Recording>? Recording = null)
{
    /// <summary>A stable key, for declining a suggestion so it does not come back.</summary>
    public string Key => Kind switch
    {
        "trip" => $"trip:{Trip}:{Item:D}",
        "join" => $"join:{Group:D}",
        _ => $"recording:{Recording}",
    };
}

/// <summary>A change to one point of a recording, addressed by its time, or by its distance along an untimed recording.</summary>
/// <param name="Time">The point's time.</param>
/// <param name="AtMetres">Its distance from the start, for recordings without time.</param>
/// <param name="MoveTo">Where it goes instead; null with <paramref name="Remove"/>.</param>
/// <param name="Remove">Whether it is taken out.</param>
public sealed record PointEdit(Instant? Time, double? AtMetres, GeoPosition? MoveTo, bool Remove = false);

/// <summary>A position in degrees.</summary>
/// <param name="Latitude">North.</param>
/// <param name="Longitude">East.</param>
public readonly record struct GeoPosition(double Latitude, double Longitude);

/// <summary>A point the person drew, optionally snapped to a photo (whose time and position it then takes).</summary>
/// <param name="At">Where.</param>
/// <param name="Time">When, if known.</param>
/// <param name="Elevation">Metres, if known.</param>
/// <param name="Media">The photo it snaps to.</param>
public sealed record Waypoint(GeoPosition At, Instant? Time = null, double? Elevation = null, Id<MediaItem>? Media = null);

/// <summary>Which photos a photo path goes through: a chapter, a time range, a camera, or a hand-picked list.</summary>
/// <param name="Chapter">The chapter's photos.</param>
/// <param name="Range">Photos taken in a range.</param>
/// <param name="Camera">Photos of one camera.</param>
/// <param name="Media">These photos.</param>
public sealed record MediaSelect(Id<Chapter>? Chapter = null, TimeRange? Range = null, string? Camera = null, ValueList<Id<MediaItem>>? Media = null);

/// <summary>One end of a leg: a place of a linked trip, a photo's position or a point.</summary>
/// <param name="Place">The trip place.</param>
/// <param name="Media">The photo.</param>
/// <param name="Point">The point.</param>
public sealed record LegEnd(Guid? Place = null, Id<MediaItem>? Media = null, GeoPosition? Point = null);

/// <summary>One piece of a track (TRACKS.md §§3.1–3.2). Its id never changes; edits address it by id.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(RecordingPart), "recording")]
[JsonDerivedType(typeof(DrawnPart), "drawn")]
[JsonDerivedType(typeof(PhotosPart), "photos")]
[JsonDerivedType(typeof(LegPart), "leg")]
public abstract record TrackPart
{
    /// <summary>The part's id.</summary>
    public required Guid Id { get; init; }

    /// <summary>How it connects to the part before it.</summary>
    public TrackJoin Join { get; init; } = TrackJoin.Direct;

    /// <summary>Its kind when it differs from the track's, such as the bus ride home after a hike.</summary>
    public string? Kind { get; init; }

    /// <summary>Unknown fields and extension namespaces.</summary>
    public Extensions Extensions { get; init; } = Extensions.Empty;
}

/// <summary>A range of a recording: kept from and to, with cuts, single points moved or removed, chosen segments.</summary>
public sealed record RecordingPart : TrackPart
{
    /// <summary>The recording.</summary>
    public required Id<Recording> Recording { get; init; }

    /// <summary>The range kept; the whole recording when null.</summary>
    public TimeRange? Keep { get; init; }

    /// <summary>Ranges taken out, such as a lunch break or a bus ride.</summary>
    public ValueList<TimeRange> Cuts { get; init; } = [];

    /// <summary>Single points moved or removed.</summary>
    public ValueList<PointEdit> Edits { get; init; } = [];

    /// <summary>Which of the recording's segments are used, by their order in the file; all when null.</summary>
    public ValueList<int>? Segments { get; init; }

    /// <summary>Whether the part runs backwards, such as a route recorded the other way.</summary>
    public bool Reversed { get; init; }
}

/// <summary>Points the person clicked, each optionally with a time or snapped to a photo; provenance manual.</summary>
public sealed record DrawnPart : TrackPart
{
    /// <summary>The points in order.</summary>
    public ValueList<Waypoint> Waypoints { get; init; } = [];
}

/// <summary>A path through the positions of the photos a selector picks, in time order.</summary>
public sealed record PhotosPart : TrackPart
{
    /// <summary>Which photos.</summary>
    public required MediaSelect Select { get; init; }
}

/// <summary>A journey drawn between two ends, such as a flight or a ferry; provenance inferred.</summary>
public sealed record LegPart : TrackPart
{
    /// <summary>Where it starts.</summary>
    public required LegEnd From { get; init; }

    /// <summary>Where it ends.</summary>
    public required LegEnd To { get; init; }

    /// <summary>Its shape.</summary>
    public LegShape Shape { get; init; } = LegShape.GreatCircle;

    /// <summary>When it starts, if known.</summary>
    public Instant? Start { get; init; }

    /// <summary>When it ends, if known.</summary>
    public Instant? End { get; init; }
}

/// <summary>The answer to one detected pause, addressed by a time inside it.</summary>
/// <param name="At">A time within the pause.</param>
/// <param name="Action">Keep, collapse or trim.</param>
public sealed record PauseDecision(Instant At, PauseAction Action);

/// <summary>A known height difference for one part, such as the viewing platform at the falls.</summary>
/// <param name="Part">The part.</param>
/// <param name="Metres">What to add to its elevations.</param>
public sealed record ElevationOffset(Guid Part, double Metres);

/// <summary>The filters of a track, applied in this order (TRACKS.md §3.4).</summary>
/// <param name="Spikes">Drop points that imply an impossible speed for the kind.</param>
/// <param name="Smooth">Smooth positions.</param>
/// <param name="Simplify">Simplify for drawing.</param>
/// <param name="SimplifyMetres">The simplification's tolerance.</param>
/// <param name="Pauses">Detect pauses.</param>
/// <param name="PauseMinimum">How long a stop lasts at least to be a pause.</param>
/// <param name="PauseRadius">Within how many metres.</param>
/// <param name="Decisions">What happens to each pause; a pause without one is kept.</param>
/// <param name="ElevationSmooth">Smooth elevations.</param>
/// <param name="FillElevation">Fill missing elevations between known ones.</param>
/// <param name="Offsets">Known height corrections per part.</param>
public sealed record TrackFilters(
    bool Spikes,
    SmoothStrength Smooth,
    bool Simplify,
    double SimplifyMetres,
    bool Pauses,
    Duration PauseMinimum,
    double PauseRadius,
    ValueList<PauseDecision> Decisions,
    SmoothStrength ElevationSmooth,
    bool FillElevation,
    ValueList<ElevationOffset> Offsets)
{
    /// <summary>The defaults: spikes off the line, light smoothing, pauses of 3 minutes within 25 m, light elevation smoothing.</summary>
    public static TrackFilters Default { get; } = new(true, SmoothStrength.Light, false, 3, true, Duration.FromMinutes(3), 25, [], SmoothStrength.Light, true, []);
}

/// <summary>
/// A track: a recipe of parts, joins and filters that builds the same route every time (TRACKS.md §3). Maps, profiles
/// and animations show tracks; the recordings they are made of never change.
/// </summary>
public sealed record Track : IEntity
{
    /// <summary>The track's id.</summary>
    public required Id<Track> Id { get; init; }

    /// <summary>Its name.</summary>
    public required string Name { get; init; }

    /// <summary>hike, walk, run, bike, car, bus, train, ferry, flight or other.</summary>
    public string Kind { get; init; } = "walk";

    /// <summary>The chapter it belongs to by hand; by time when null.</summary>
    public Id<Chapter>? Chapter { get; init; }

    /// <summary>What Jourfin suggested it from; null for a track made by hand.</summary>
    public TrackSource? Source { get; init; }

    /// <summary>Whether someone changed a suggested track; then updates leave it as it is.</summary>
    public bool Edited { get; init; }

    /// <summary>The parts in order.</summary>
    public ValueList<TrackPart> Parts { get; init; } = [];

    /// <summary>The filters.</summary>
    public TrackFilters Filters { get; init; } = TrackFilters.Default;

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;

    /// <summary>The recordings the track uses.</summary>
    public IEnumerable<Id<Recording>> Recordings => Parts.OfType<RecordingPart>().Select(p => p.Recording).Distinct();
}
