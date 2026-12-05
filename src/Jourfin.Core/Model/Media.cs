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

    /// <summary>Frames per second, for videos.</summary>
    public double? FrameRate { get; init; }

    /// <summary>Whether a video has sound.</summary>
    public bool Audio { get; init; }

    /// <summary>
    /// Whether the picture is flat or a 360° equirectangular image. Derived from metadata or suggested from a
    /// 2 : 1 aspect ratio; the user can override it.
    /// </summary>
    public Suggested<Projection> Projection { get; init; } = new(Model.Projection.Flat);

    /// <summary>The view a 360° item opens with, from its metadata.</summary>
    public ViewAngles? InitialView { get; init; }

    /// <summary>The clip of a motion photo or Live Photo, which belongs to the photo; null for other items.</summary>
    public MotionClip? Motion { get; init; }

    /// <summary>The camera or device: make, model and serial when known.</summary>
    public string? Camera { get; init; }

    /// <summary>When it was taken, with how precise and how corrected that is; null without any time.</summary>
    public CaptureTime? Taken { get; init; }

    /// <summary>Where it was taken, with provenance; null without any position.</summary>
    public TimelinePosition? Position { get; init; }

    /// <summary>
    /// The device's own fix (GEO.md §6) while the position is something else: placed by hand, or taken from the path
    /// because the fix did not fit it. Null while the position is the fix itself, or when the file has none.
    /// </summary>
    public TimelinePosition? Gps { get; init; }

    /// <summary>The device's own fix: kept aside in <see cref="Gps"/>, or the position itself when it is measured and from nothing else.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TimelinePosition? Fix => Gps ?? (Position is { Provenance: Provenance.Measured, From: null } ? Position : null);

    /// <summary>
    /// The position the item gives by itself, never one derived from tracks or the trip: a position set by hand, else
    /// the device's own fix. Tracks and calibration read this, so what fusion derives never feeds back into them.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TimelinePosition? OwnPosition => Position is { Provenance: Provenance.Manual } ? Position : Fix;

    /// <summary>The item with another position; its own fix is kept aside while the position is something else.</summary>
    /// <param name="position">The new position.</param>
    public MediaItem WithPosition(TimelinePosition? position)
    {
        var fix = Fix;
        return this with { Position = position, Gps = fix == position ? null : fix };
    }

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

/// <summary>How a picture maps onto the view.</summary>
public enum Projection
{
    /// <summary>An ordinary flat picture.</summary>
    Flat,

    /// <summary>A 360° picture in equirectangular projection: longitude across, latitude down, 2 : 1.</summary>
    Equirectangular,
}

/// <summary>A direction to look in, in degrees.</summary>
/// <param name="Yaw">Turn to the right from the picture's centre, −180 to 180.</param>
/// <param name="Pitch">Up from the horizon, −90 to 90.</param>
/// <param name="Roll">Tilt clockwise.</param>
public readonly record struct ViewAngles(double Yaw, double Pitch, double Roll);

/// <summary>The short clip of a motion photo or Live Photo, kept with the photo as one library item.</summary>
/// <param name="Hash">The clip's bytes in the asset store.</param>
/// <param name="MediaType">The clip's media type, such as <c>video/mp4</c> or <c>video/quicktime</c>.</param>
/// <param name="Duration">Its length.</param>
/// <param name="Still">Where in the clip the photo was taken.</param>
public sealed record MotionClip(ContentHash Hash, string MediaType, Duration Duration, Duration Still);

/// <summary>A capture time as the device recorded it and as Jourfin corrected it.</summary>
/// <param name="Wall">The device's wall-clock time, as recorded.</param>
/// <param name="Clock">The clock offset applied, if any.</param>
/// <param name="Instant">The corrected instant; derived.</param>
/// <param name="Confidence">How precise it is.</param>
/// <param name="Basis">What the time is relative to.</param>
/// <param name="Recorded">The UTC offset the device wrote with the time (EXIF <c>OffsetTimeOriginal</c>), when it did; trusted
/// unless the camera's clock is set by hand.</param>
public sealed record CaptureTime(LocalDateTime? Wall, Id<ClockOffset>? Clock, Instant? Instant, TimeConfidence Confidence, TimeBasis Basis, Offset? Recorded = null);

/// <summary>A position on the timeline. Its provenance stays with it through fusion and rendering.</summary>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Altitude">Metres above sea level, when known.</param>
/// <param name="Provenance">Where it comes from.</param>
/// <param name="AccuracyMetres">Estimated accuracy in metres.</param>
/// <param name="From">The track or trip place it was taken from, if any.</param>
public sealed record TimelinePosition(double Latitude, double Longitude, double? Altitude, Provenance Provenance, double AccuracyMetres, Guid? From = null);

