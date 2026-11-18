using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>What a library item is.</summary>
public enum MediaKind
{
    /// <summary>A still image.</summary>
    Photo,

    /// <summary>A video clip.</summary>
    Video,

    /// <summary>An audio file, such as music for a video.</summary>
    Audio,

    /// <summary>A drawing, such as an SVG.</summary>
    Graphic,
}

/// <summary>What the project file holds of an item.</summary>
public enum StoredForm
{
    /// <summary>The original bytes.</summary>
    Original,

    /// <summary>A smaller copy; the original stays at the source.</summary>
    Proxy,

    /// <summary>Metadata only.</summary>
    None,
}

/// <summary>A content hash, the identity of bytes in the asset store.</summary>
/// <param name="Algorithm">The algorithm; <c>sha256</c>.</param>
/// <param name="Value">The hash in lower-case hex.</param>
public sealed record ContentHash(string Algorithm, string Value)
{
    /// <summary>A SHA-256 hash.</summary>
    /// <param name="hex">The hash in hex.</param>
    public static ContentHash Sha256(string hex) => new("sha256", hex.ToLowerInvariant());
}

/// <summary>
/// An item in the project's library. It is imported once and referenced by any number of productions;
/// removing it from a page keeps it in the library.
/// </summary>
public sealed record MediaItem : IEntity
{
    /// <summary>The item's id.</summary>
    public required Id<MediaItem> Id { get; init; }

    /// <summary>What it is.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>The hash of the original.</summary>
    public required ContentHash Hash { get; init; }

    /// <summary>What the file holds of it.</summary>
    public StoredForm Stored { get; init; } = StoredForm.Original;

    /// <summary>The original file name.</summary>
    public required string Name { get; init; }

    /// <summary>The media type, such as <c>image/jpeg</c>.</summary>
    public required string MediaType { get; init; }

    /// <summary>The source it came from.</summary>
    public required Id<MediaSource> Source { get; init; }

    /// <summary>Where the source keeps it (a relative path or a server's asset id), for re-linking.</summary>
    public string? SourceRef { get; init; }

    /// <summary>Width in pixels.</summary>
    public int Width { get; init; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; init; }

    /// <summary>Length, for videos and audio.</summary>
    public Duration? Duration { get; init; }

    /// <summary>The camera or device: make, model and serial when known.</summary>
    public string? Camera { get; init; }

    /// <summary>When it was taken, with how precise and how corrected that is; null without any time.</summary>
    public CaptureTime? Taken { get; init; }

    /// <summary>Where it was taken, with provenance; null without any position.</summary>
    public TimelinePosition? Position { get; init; }

    /// <summary>The user's rating, 0 to 5.</summary>
    public int Rating { get; init; }

    /// <summary>Tags.</summary>
    public ValueList<string> Tags { get; init; } = [];

    /// <summary>The caption the user wrote.</summary>
    public string? Caption { get; init; }

    /// <summary>A description for people who cannot see the picture.</summary>
    public string? Alt { get; init; }

    /// <summary>People of the trip on the picture, by their trip-local id.</summary>
    public ValueList<Guid> People { get; init; } = [];

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>A capture time as the device recorded it and as Jourfin corrected it.</summary>
/// <param name="Wall">The device's wall-clock time, as recorded.</param>
/// <param name="Clock">The clock offset applied, if any.</param>
/// <param name="Instant">The corrected instant; derived.</param>
/// <param name="Confidence">How precise it is.</param>
/// <param name="Basis">What the time is relative to.</param>
public sealed record CaptureTime(LocalDateTime? Wall, Id<ClockOffset>? Clock, Instant? Instant, TimeConfidence Confidence, TimeBasis Basis);

/// <summary>A position on the timeline. Its provenance stays with it through fusion and rendering.</summary>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Altitude">Metres above sea level, when known.</param>
/// <param name="Provenance">Where it comes from.</param>
/// <param name="AccuracyMetres">Estimated accuracy in metres.</param>
/// <param name="From">The track or trip place it was taken from, if any.</param>
public sealed record TimelinePosition(double Latitude, double Longitude, double? Altitude, Provenance Provenance, double AccuracyMetres, Guid? From = null);

/// <summary>A GPS track, such as a GPX file from a watch.</summary>
public sealed record Track : IEntity
{
    /// <summary>The track's id.</summary>
    public required Id<Track> Id { get; init; }

    /// <summary>Its name.</summary>
    public required string Name { get; init; }

    /// <summary>The recording device, when known.</summary>
    public string? Device { get; init; }

    /// <summary>The file it was imported from.</summary>
    public string? SourceName { get; init; }

    /// <summary>The original file in the asset store, kept for export and audit.</summary>
    public ContentHash? Original { get; init; }

    /// <summary>Continuous pieces of the recording.</summary>
    public ValueList<TrackSegment> Segments { get; init; } = [];

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>A continuous piece of a track.</summary>
/// <param name="Points">The points, in time order.</param>
public sealed record TrackSegment(ValueList<TrackPoint> Points);

/// <summary>One recorded point. Track times are UTC.</summary>
/// <param name="Time">When.</param>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Elevation">Metres, when recorded.</param>
public readonly record struct TrackPoint(Instant Time, double Latitude, double Longitude, double? Elevation);
