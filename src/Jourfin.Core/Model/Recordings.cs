using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>One recorded point. Times are UTC; a point of a file without times has none.</summary>
/// <param name="Time">When, if recorded.</param>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Elevation">Metres, when recorded.</param>
public readonly record struct RecordedPoint(Instant? Time, double Latitude, double Longitude, double? Elevation);

/// <summary>A continuous piece of a recording.</summary>
/// <param name="Points">The points in file order.</param>
public sealed record RecordingSegment(ValueList<RecordedPoint> Points);

/// <summary>A named point of the file, such as a GPX waypoint, shown as an optional marker.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Time">When, if known.</param>
public sealed record RecordingMarker(string? Name, double Latitude, double Longitude, Instant? Time);

/// <summary>What a history says the person did between two times: a suggested part of a track (TRACKS.md §2.3).</summary>
/// <param name="From">Start.</param>
/// <param name="To">End.</param>
/// <param name="Kind">walk, bike, car, bus, train, flight or ferry.</param>
public sealed record RecordingActivity(Instant From, Instant To, string Kind);

/// <summary>A time range, from inclusive to exclusive.</summary>
/// <param name="From">Start.</param>
/// <param name="To">End.</param>
public sealed record TimeRange(Instant From, Instant To);

/// <summary>Where a recording came from. A second import of the same bytes adds an origin, never a recording.</summary>
/// <param name="Kind"><c>import</c> for a file the person added, <c>trip</c> for a file attached in the trip.</param>
/// <param name="Name">The file's name.</param>
/// <param name="Trip">The trip link, for files from a trip.</param>
/// <param name="Item">The schedule item the file is attached to; null for one on the trip or a day.</param>
/// <param name="File">The file's path in the trip.</param>
/// <param name="Gone">Whether the file is no longer in the trip; the recording stays (the project is canonical).</param>
public sealed record RecordingOrigin(string Kind, string? Name, Id<TripLink>? Trip = null, Guid? Item = null, string? File = null, bool Gone = false)
{
    /// <summary>A file the person added.</summary>
    /// <param name="name">Its name.</param>
    public static RecordingOrigin Import(string name) => new("import", name);

    /// <summary>A file attached in a trip.</summary>
    public static RecordingOrigin FromTrip(Id<TripLink> trip, Guid? item, string file, string name) => new("trip", name, trip, item, file);
}

/// <summary>
/// An imported recording, unchanged (TRACKS.md §2, PROJECT_FORMAT §3.3): the points Jourfin uses, with the original file
/// kept as an asset. Tracks are made from recordings and never change them.
/// </summary>
public sealed record Recording : IEntity
{
    /// <summary>The recording's id.</summary>
    public required Id<Recording> Id { get; init; }

    /// <summary>Its name.</summary>
    public required string Name { get; init; }

    /// <summary>The device or app that recorded it, when the file says.</summary>
    public string? Device { get; init; }

    /// <summary>The file name it came from.</summary>
    public string? SourceName { get; init; }

    /// <summary>The format read: gpx, fit, tcx, kml, kmz, geojson, dawarich, owntracks or google-history.</summary>
    public required string SourceFormat { get; init; }

    /// <summary>For a long history: the range that was taken. Only that range is stored, as a GPX.</summary>
    public TimeRange? Range { get; init; }

    /// <summary>Where it came from.</summary>
    public ValueList<RecordingOrigin> Origins { get; init; } = [];

    /// <summary>
    /// Whether it is only a reference next to a more precise recording of the same way (TRACKS.md §2.5). A suggestion:
    /// "Swap" overrides it, and the override survives.
    /// </summary>
    public Suggested<bool> ReferenceOnly { get; init; } = new(false);

    /// <summary>The recording it looks like the same way as, when there is one.</summary>
    public Id<Recording>? SameAs { get; init; }

    /// <summary>
    /// The group of consecutive recordings of one device suggested to join into one track (TRACKS.md §2.2); null when
    /// none, or when the person kept them separate. T06 turns an accepted group into a track.
    /// </summary>
    public Suggested<Guid?> JoinGroup { get; init; } = new(null);

    /// <summary>The median recorded accuracy in metres, when the file records it; used to pick the more precise duplicate.</summary>
    public double? Accuracy { get; init; }

    /// <summary>
    /// The original file, or for a history the range written as GPX. Null only for a recording a 1.0 track became
    /// without one (PROJECT_FORMAT §9).
    /// </summary>
    public ContentHash? Original { get; init; }

    /// <summary>The points.</summary>
    public ValueList<RecordingSegment> Segments { get; init; } = [];

    /// <summary>Named points.</summary>
    public ValueList<RecordingMarker> Markers { get; init; } = [];

    /// <summary>Activities of a history, as suggested parts.</summary>
    public ValueList<RecordingActivity> Activities { get; init; } = [];

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;

    /// <summary>All points.</summary>
    public IEnumerable<RecordedPoint> Points => Segments.SelectMany(s => s.Points);

    /// <summary>The first and last time, or null for a recording without times.</summary>
    public TimeRange? Span
    {
        get
        {
            Instant? first = null, last = null;
            foreach (var p in Points)
            {
                if (p.Time is not { } t) continue;
                if (first is null || t < first) first = t;
                if (last is null || t > last) last = t;
            }
            return first is { } a && last is { } b ? new TimeRange(a, b) : null;
        }
    }
}
