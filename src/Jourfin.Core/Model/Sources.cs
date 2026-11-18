using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>
/// A link to a TravelRepo trip. Jourfin reads the trip and keeps a snapshot of what it uses; it never writes
/// into the trip.
/// </summary>
public sealed record TripLink : IEntity
{
    /// <summary>The link's id; everything derived from this trip carries it.</summary>
    public required Id<TripLink> Id { get; init; }

    /// <summary>The trip folder as last seen. It may be stale; re-linking finds it again.</summary>
    public required string Path { get; init; }

    /// <summary>The trip's remote URL, when it has one.</summary>
    public string? Remote { get; init; }

    /// <summary>The version (commit) the snapshot was taken from.</summary>
    public string? Commit { get; init; }

    /// <summary>The variant (Git branch) followed.</summary>
    public string? Variant { get; init; }

    /// <summary>When the snapshot was last taken.</summary>
    public Instant? Imported { get; init; }

    /// <summary>Whether the snapshot includes changes that were not yet saved as a version in Jourfold.</summary>
    public bool Unsaved { get; init; }

    /// <summary>How the snapshot follows the trip.</summary>
    public TripFollow Follow { get; init; } = TripFollow.Versions;

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>How a linked trip's snapshot is kept up to date.</summary>
public enum TripFollow
{
    /// <summary>Each new version of the trip is applied within seconds. The default.</summary>
    Versions,

    /// <summary>Every saved change, also before it becomes a version.</summary>
    Changes,

    /// <summary>Only when the user asks.</summary>
    Off,
}

/// <summary>The kind of a media source, by its stable id. New sources add kinds without a Core change.</summary>
/// <param name="Value">The id, such as <c>folder</c>.</param>
public readonly record struct SourceKind(string Value)
{
    /// <summary>Files dropped, pasted or picked directly.</summary>
    public static SourceKind Added { get; } = new("added");

    /// <summary>A folder on this computer.</summary>
    public static SourceKind Folder { get; } = new("folder");

    /// <summary>An Immich server.</summary>
    public static SourceKind Immich { get; } = new("immich");

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>Where media comes from, with what is needed to find it again.</summary>
public sealed record MediaSource : IEntity
{
    /// <summary>The source's id.</summary>
    public required Id<MediaSource> Id { get; init; }

    /// <summary>The kind of source.</summary>
    public required SourceKind Kind { get; init; }

    /// <summary>The name the user gave it; null for the implicit "Added files" source, which the interface names.</summary>
    public string? Name { get; init; }

    /// <summary>The folder, for a folder source.</summary>
    public string? Root { get; init; }

    /// <summary>File patterns a folder source includes.</summary>
    public ValueList<string> Include { get; init; } = [];

    /// <summary>The server address, for a server source. Keys and passwords are in the OS secret store, never here.</summary>
    public string? Server { get; init; }

    /// <summary>The album on the server, when the source is limited to one.</summary>
    public string? Album { get; init; }

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;

    /// <summary>The implicit source for files dropped, pasted or picked directly.</summary>
    /// <param name="id">Its id.</param>
    public static MediaSource Added(Id<MediaSource> id) => new() { Id = id, Kind = SourceKind.Added };
}

/// <summary>A clock correction for one camera or device.</summary>
public sealed record ClockOffset : IEntity
{
    /// <summary>The offset's id.</summary>
    public required Id<ClockOffset> Id { get; init; }

    /// <summary>The camera: make, model and serial when known.</summary>
    public required string Camera { get; init; }

    /// <summary>What to add to the camera's wall time to get the true local time.</summary>
    public required Duration Offset { get; init; }

    /// <summary>The time zone the corrected wall time belongs to, when known (TZDB id).</summary>
    public string? Zone { get; init; }

    /// <summary>How the offset was found.</summary>
    public required ClockBasis Basis { get; init; }

    /// <summary>The photo and track point the calibration used, for the inspector.</summary>
    public ClockAnchor? Anchor { get; init; }

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>How a clock offset was found.</summary>
public enum ClockBasis
{
    /// <summary>From photos that overlap a track.</summary>
    Calibrated,

    /// <summary>Set by hand.</summary>
    Manual,

    /// <summary>Assumed from the trip's time zone.</summary>
    Assumed,
}

/// <summary>The pair a calibration lined up.</summary>
/// <param name="Media">The photo.</param>
/// <param name="TrackPointTime">The time of the track point it was matched with.</param>
public sealed record ClockAnchor(Id<MediaItem> Media, Instant TrackPointTime);
