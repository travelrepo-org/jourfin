namespace Jourfin.Core;

/// <summary>
/// Where a position comes from. It stays with the position through fusion and rendering, and an inferred
/// position is never shown as measured.
/// </summary>
public enum Provenance
{
    /// <summary>Recorded by a device: the photo's GPS or a track point at that moment.</summary>
    Measured,

    /// <summary>Between two measured points of a track.</summary>
    Interpolated,

    /// <summary>From the trip: a place, a stay or a transport leg at that time.</summary>
    Inferred,

    /// <summary>Set by a person or an assistant.</summary>
    Manual,
}

/// <summary>What a time value is relative to. Every fusion step says which it works with.</summary>
public enum TimeBasis
{
    /// <summary>An instant in UTC, as GPX track points have.</summary>
    Utc,

    /// <summary>A local time with a known time zone, as TravelRepo schedule times have.</summary>
    Zoned,

    /// <summary>A camera's wall-clock time corrected by a calibrated clock offset.</summary>
    LocalCalibrated,

    /// <summary>A camera's wall-clock time with no known offset; its zone is a guess.</summary>
    LocalUncalibrated,

    /// <summary>Only the day is known.</summary>
    Day,

    /// <summary>No time at all. The item is placed by the order the user gives it.</summary>
    Unknown,
}

/// <summary>How precise a capture time is.</summary>
public enum TimeConfidence
{
    /// <summary>To the second.</summary>
    Exact,

    /// <summary>To the minute.</summary>
    Minute,

    /// <summary>To the hour.</summary>
    Hour,

    /// <summary>To the day.</summary>
    Day,

    /// <summary>Not known.</summary>
    Unknown,
}

/// <summary>Who caused a change. It is shown in the history and decides whether a rebuild may replace a value.</summary>
public enum CommandOrigin
{
    /// <summary>The person using Jourfin, through the window or the command line.</summary>
    User,

    /// <summary>An AI assistant through the MCP server.</summary>
    Assistant,

    /// <summary>Jourfin itself, rebuilding from the trip, the storyboard or a template.</summary>
    Rebuild,
}
