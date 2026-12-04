using NodaTime;

namespace Jourfin.Geo.Recordings;

/// <summary>One point as a file records it.</summary>
/// <param name="Time">When, in UTC; null in files without times, such as a drawn route.</param>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Elevation">Metres, when recorded.</param>
/// <param name="Accuracy">Horizontal accuracy in metres, when recorded.</param>
public readonly record struct GeoSample(Instant? Time, double Latitude, double Longitude, double? Elevation = null, double? Accuracy = null);

/// <summary>A named point of a file: a GPX waypoint, a KML placemark, a GeoJSON point without time.</summary>
/// <param name="Name">Its name, when it has one.</param>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="Time">When, if known.</param>
public sealed record GeoMarker(string? Name, double Latitude, double Longitude, Instant? Time = null);

/// <summary>
/// What a history says the person was doing between two times (Google's activities): a suggested part of kind walk,
/// car, bus, train, flight, ferry or bike (TRACKS.md §2.3).
/// </summary>
/// <param name="From">Start.</param>
/// <param name="To">End.</param>
/// <param name="Kind">The kind.</param>
public sealed record GeoActivity(Instant From, Instant To, string Kind);

/// <summary>
/// What a reader gets out of a file: its points in segments, markers, activities, and the device and name the file
/// gives. Only what Jourfin uses; everything else stays in the original.
/// </summary>
/// <param name="Format">The format: gpx, fit, tcx, kml, kmz, geojson, dawarich, owntracks or google-history.</param>
/// <param name="Name">A name from the file, when it has one.</param>
/// <param name="Device">The recording device or app, when the file says.</param>
/// <param name="Segments">Continuous pieces, each in file order.</param>
/// <param name="Markers">Named points.</param>
/// <param name="Activities">Activities of a history.</param>
public sealed record RecordingData(
    string Format,
    string? Name,
    string? Device,
    IReadOnlyList<IReadOnlyList<GeoSample>> Segments,
    IReadOnlyList<GeoMarker> Markers,
    IReadOnlyList<GeoActivity> Activities)
{
    /// <summary>All points.</summary>
    public IEnumerable<GeoSample> Points => Segments.SelectMany(s => s);

    /// <summary>Whether the file holds no point at all.</summary>
    public bool IsEmpty => !Points.Any();

    /// <summary>The first and last time of the points, or null when they have none.</summary>
    public (Instant From, Instant To)? Span
    {
        get
        {
            var times = Points.Where(p => p.Time is not null).Select(p => p.Time!.Value).ToList();
            return times.Count == 0 ? null : (times.Min(), times.Max());
        }
    }

    /// <summary>Whether this format holds long histories that are imported by a range (TRACKS.md §2.3).</summary>
    public bool IsHistory => Format is "google-history" or "dawarich" or "owntracks";

    /// <summary>Only the points, markers and activities in a range, from inclusive to exclusive; points without time go.</summary>
    /// <param name="from">Start.</param>
    /// <param name="to">End.</param>
    public RecordingData Within(Instant from, Instant to) => this with
    {
        Segments = Segments.Select(s => (IReadOnlyList<GeoSample>)s.Where(p => p.Time is { } t && t >= from && t < to).ToList()).Where(s => s.Count > 0).ToList(),
        Markers = Markers.Where(m => m.Time is { } t && t >= from && t < to).ToList(),
        Activities = Activities.Where(a => a.To > from && a.From < to).ToList(),
    };

    /// <summary>The median of the recorded accuracies, or null when none is recorded.</summary>
    public double? MedianAccuracy
    {
        get
        {
            var values = Points.Where(p => p.Accuracy is > 0).Select(p => p.Accuracy!.Value).Order().ToList();
            return values.Count == 0 ? null : values[values.Count / 2];
        }
    }
}

/// <summary>A file this reader cannot make sense of.</summary>
/// <param name="message">What is wrong, in English, for logs.</param>
public sealed class RecordingFormatException(string message) : Exception(message);
