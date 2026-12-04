using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NodaTime;

namespace Jourfin.Geo.Recordings;

/// <summary>Helpers for the JSON formats.</summary>
internal static class Json
{
    public static JsonNode? Parse(Stream stream)
    {
        try
        {
            return JsonNode.Parse(stream, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 });
        }
        catch (JsonException e)
        {
            throw new RecordingFormatException("Not valid JSON: " + e.Message);
        }
    }

    public static double? Number(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<double>(out var d) && double.IsFinite(d) => d,
        JsonValue v when v.TryGetValue<string>(out var s) => Xml.Number(s),
        _ => null,
    };

    public static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>A time as ISO text, or as Unix seconds or milliseconds.</summary>
    public static Instant? Time(JsonNode? node)
    {
        if (Text(node) is { } text)
        {
            if (Xml.Time(text) is { } t) return t;
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return Unix(n);
            return null;
        }
        return node is JsonValue v && v.TryGetValue<long>(out var number) ? Unix(number) : null;
    }

    private static Instant Unix(long n) => n > 100_000_000_000 ? Instant.FromUnixTimeMilliseconds(n) : Instant.FromUnixTimeSeconds(n);
}

/// <summary>
/// GeoJSON: <c>LineString</c> and <c>MultiLineString</c> features with times from <c>coordTimes</c>, point features
/// as markers. A collection of points that all carry a time, as a Dawarich export, is a log: one segment in time order.
/// </summary>
public sealed class GeoJsonReader : IRecordingReader
{
    /// <inheritdoc />
    public string Format => "geojson";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) =>
        name.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase) || Sniff.Contains(head, "\"FeatureCollection\"") || Sniff.Contains(head, "\"LineString\"");

    /// <inheritdoc />
    public RecordingData Read(Stream stream) => Read(Json.Parse(stream), Format);

    internal static RecordingData Read(JsonNode? root, string format)
    {
        var features = root?["type"]?.GetValue<string>() switch
        {
            "FeatureCollection" => (root["features"] as JsonArray ?? []).OfType<JsonObject>().ToList(),
            "Feature" => [(JsonObject)root],
            _ when root?["coordinates"] is not null => [new JsonObject { ["type"] = "Feature", ["geometry"] = root.DeepClone() }],
            _ => throw new RecordingFormatException("Not GeoJSON."),
        };
        var segments = new List<IReadOnlyList<GeoSample>>();
        var log = new List<GeoSample>();
        var markers = new List<GeoMarker>();
        foreach (var feature in features)
        {
            var geometry = feature["geometry"];
            var properties = feature["properties"];
            switch (geometry?["type"]?.GetValue<string>())
            {
                case "LineString":
                    Add(segments, geometry["coordinates"] as JsonArray, properties?["coordTimes"] as JsonArray, properties);
                    break;
                case "MultiLineString":
                    var lines = geometry["coordinates"] as JsonArray ?? [];
                    var times = properties?["coordTimes"] as JsonArray;
                    for (var i = 0; i < lines.Count; i++) Add(segments, lines[i] as JsonArray, times?.ElementAtOrDefault(i) as JsonArray, properties);
                    break;
                case "Point" when Position(geometry["coordinates"]) is { } p:
                    var time = Json.Time(properties?["timestamp"] ?? properties?["time"] ?? properties?["tst"]);
                    if (time is not null)
                    {
                        log.Add(new GeoSample(time, p.Lat, p.Lon, Json.Number(properties?["altitude"]) ?? p.Ele, Json.Number(properties?["accuracy"] ?? properties?["horizontal_accuracy"])));
                    }
                    else
                    {
                        markers.Add(new GeoMarker(Json.Text(properties?["name"]), p.Lat, p.Lon));
                    }
                    break;
            }
        }
        if (log.Count > 0) segments.Insert(0, log.OrderBy(p => p.Time).ToList());
        return new RecordingData(format, Json.Text(root?["name"]), null, segments, markers, []);
    }

    private static void Add(List<IReadOnlyList<GeoSample>> segments, JsonArray? coordinates, JsonArray? times, JsonNode? properties)
    {
        var points = new List<GeoSample>();
        for (var i = 0; i < (coordinates?.Count ?? 0); i++)
        {
            if (Position(coordinates![i]) is not { } p) continue;
            points.Add(new GeoSample(Json.Time(times?.ElementAtOrDefault(i)), p.Lat, p.Lon, p.Ele));
        }
        if (points.Count > 0) segments.Add(points);
    }

    private static (double Lat, double Lon, double? Ele)? Position(JsonNode? node) =>
        node is JsonArray { Count: >= 2 } a && Json.Number(a[0]) is { } lon && Json.Number(a[1]) is { } lat && Xml.Valid(lat, lon) ? (lat, lon, a.Count > 2 ? Json.Number(a[2]) : null) : null;
}

/// <summary>
/// The Dawarich export: a ZIP holding a GeoJSON collection of timestamped points or a GPX. Its documentation calls the
/// JSON OwnTracks format, so OwnTracks records inside are read as well (TRACKS.md §2.1).
/// </summary>
public sealed class DawarichReader : IRecordingReader
{
    /// <inheritdoc />
    public string Format => "dawarich";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) => Sniff.IsZip(head) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public RecordingData Read(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase))
            ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase))
            ?? throw new RecordingFormatException("The ZIP holds no JSON or GPX.");
        using var inner = entry.Open();
        using var copy = new MemoryStream();
        inner.CopyTo(copy);
        copy.Position = 0;
        if (entry.FullName.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase)) return new GpxReader().Read(copy) with { Format = Format, Device = "Dawarich" };
        var root = Json.Parse(copy);
        var data = root?["type"] is not null ? GeoJsonReader.Read(root, Format) : OwnTracksReader.Read(root, Format);
        return data with { Device = data.Device ?? "Dawarich" };
    }
}

/// <summary>
/// OwnTracks location records (<c>_type: location</c>, <c>lat</c>, <c>lon</c>, <c>tst</c>, <c>alt</c>, <c>acc</c>): as a JSON
/// array, an object holding such a list, one record per line, or the Recorder's <c>.rec</c> lines.
/// </summary>
public sealed class OwnTracksReader : IRecordingReader
{
    /// <inheritdoc />
    public string Format => "owntracks";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) =>
        name.EndsWith(".rec", StringComparison.OrdinalIgnoreCase) || Sniff.Contains(head, "\"_type\"") && Sniff.Contains(head, "\"location\"");

    /// <inheritdoc />
    public RecordingData Read(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        var text = reader.ReadToEnd();
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith('[') || trimmed.StartsWith('{') && !LooksLikeLines(trimmed))
        {
            using var json = new MemoryStream(Encoding.UTF8.GetBytes(text));
            return Read(Json.Parse(json), Format);
        }
        // One record per line: plain JSON lines, or the Recorder's "time<TAB>*<TAB>{json}".
        var records = new JsonArray();
        foreach (var line in text.Split('\n'))
        {
            var brace = line.IndexOf('{');
            if (brace < 0) continue;
            try
            {
                if (JsonNode.Parse(line[brace..]) is JsonObject o) records.Add(o);
            }
            catch (JsonException)
            {
                // A line cut off at the end of a file that is still being written.
            }
        }
        return Read(records, Format);
    }

    private static bool LooksLikeLines(string text) => text.Split('\n', 3).Length > 2 && text.Split('\n', 3)[1].TrimStart().StartsWith('{');

    internal static RecordingData Read(JsonNode? root, string format)
    {
        var list = root as JsonArray
            ?? (root as JsonObject)?.Select(p => p.Value).OfType<JsonArray>().FirstOrDefault(a => a.OfType<JsonObject>().Any(o => o["lat"] is not null))
            ?? (root is JsonObject single && single["lat"] is not null ? new JsonArray(single.DeepClone()) : null)
            ?? throw new RecordingFormatException("No OwnTracks locations.");
        var points = new List<GeoSample>();
        string? device = null;
        foreach (var record in list.OfType<JsonObject>())
        {
            if (Json.Text(record["_type"]) is { } type && type != "location") continue;
            if (Json.Number(record["lat"]) is not { } lat || Json.Number(record["lon"]) is not { } lon || !Xml.Valid(lat, lon)) continue;
            points.Add(new GeoSample(Json.Time(record["tst"]), lat, lon, Json.Number(record["alt"]), Json.Number(record["acc"])));
            device ??= Json.Text(record["tid"]) is { } tid ? "OwnTracks " + tid : null;
        }
        return new RecordingData(format, null, device ?? "OwnTracks", points.Count == 0 ? [] : [points.OrderBy(p => p.Time).ToList()], [], []);
    }
}

/// <summary>
/// Google location history (TRACKS.md §2.3): the older Takeout (<c>Records.json</c> and the monthly semantic history)
/// and the newer export from the phone (<c>Timeline.json</c> with <c>semanticSegments</c>, <c>timelinePath</c> and
/// <c>rawSignals</c>, or the iPhone's <c>location-history.json</c>). Activities become suggested parts. Read locally;
/// nothing is sent anywhere.
/// </summary>
public sealed class GoogleHistoryReader : IRecordingReader
{
    /// <inheritdoc />
    public string Format => "google-history";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) =>
        Sniff.Contains(head, "\"latitudeE7\"") || Sniff.Contains(head, "\"semanticSegments\"") || Sniff.Contains(head, "\"timelineObjects\"")
        || Sniff.Contains(head, "\"timelinePath\"") || Sniff.Contains(head, "\"rawSignals\"") || Sniff.Contains(head, "\"geo:");

    /// <inheritdoc />
    public RecordingData Read(Stream stream)
    {
        var root = Json.Parse(stream);
        var points = new List<GeoSample>();
        var activities = new List<GeoActivity>();
        var markers = new List<GeoMarker>();

        // Older Takeout: Records.json.
        foreach (var location in (root?["locations"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (E7(location["latitudeE7"]) is not { } lat || E7(location["longitudeE7"]) is not { } lon) continue;
            points.Add(new GeoSample(Json.Time(location["timestamp"] ?? location["timestampMs"]), lat, lon, Json.Number(location["altitude"]), Json.Number(location["accuracy"])));
        }
        // Older Takeout: Semantic Location History/<year>/<month>.json.
        foreach (var item in (root?["timelineObjects"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (item["activitySegment"] is JsonObject segment && Duration(segment["duration"]) is { } span)
            {
                if (Kind(Json.Text(segment["activityType"])) is { } kind) activities.Add(new GeoActivity(span.From, span.To, kind));
                foreach (var p in (segment["simplifiedRawPath"]?["points"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    if (E7(p["latE7"]) is { } lat && E7(p["lngE7"]) is { } lon) points.Add(new GeoSample(Json.Time(p["timestamp"]), lat, lon, null, Json.Number(p["accuracyMeters"])));
                }
            }
            if (item["placeVisit"] is JsonObject visit && E7(visit["location"]?["latitudeE7"]) is { } vlat && E7(visit["location"]?["longitudeE7"]) is { } vlon)
            {
                markers.Add(new GeoMarker(Json.Text(visit["location"]?["name"]), vlat, vlon, Duration(visit["duration"])?.From));
            }
        }
        // Newer export from the phone: Timeline.json (Android) or location-history.json (iPhone, a list of segments).
        var segments = (root?["semanticSegments"] as JsonArray ?? root as JsonArray ?? []).OfType<JsonObject>();
        foreach (var segment in segments)
        {
            var start = Json.Time(segment["startTime"]);
            var end = Json.Time(segment["endTime"]);
            foreach (var p in (segment["timelinePath"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (LatLng(Json.Text(p["point"])) is not { } at) continue;
                var time = Json.Time(p["time"]) ?? (start is { } s && Json.Number(p["durationMinutesOffsetFromStartTime"]) is { } minutes ? s + NodaTime.Duration.FromMinutes(minutes) : null);
                points.Add(new GeoSample(time, at.Lat, at.Lon));
            }
            if (start is { } from && end is { } to && segment["activity"] is JsonObject activity)
            {
                if (Kind(Json.Text(activity["topCandidate"]?["type"])) is { } kind) activities.Add(new GeoActivity(from, to, kind));
                // The iPhone's export has only where an activity starts and ends.
                if (LatLng(Json.Text(activity["start"])) is { } a) points.Add(new GeoSample(from, a.Lat, a.Lon));
                if (LatLng(Json.Text(activity["end"])) is { } b) points.Add(new GeoSample(to, b.Lat, b.Lon));
                if (activity["start"] is JsonObject so && LatLng(Json.Text(so["latLng"])) is { } c) points.Add(new GeoSample(from, c.Lat, c.Lon));
                if (activity["end"] is JsonObject eo && LatLng(Json.Text(eo["latLng"])) is { } d) points.Add(new GeoSample(to, d.Lat, d.Lon));
            }
            var place = segment["visit"]?["topCandidate"]?["placeLocation"];
            if (start is not null && LatLng(Json.Text(place) ?? Json.Text(place?["latLng"])) is { } v) markers.Add(new GeoMarker(null, v.Lat, v.Lon, start));
        }
        foreach (var signal in (root?["rawSignals"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (signal["position"] is not JsonObject position || LatLng(Json.Text(position["LatLng"]) ?? Json.Text(position["latLng"])) is not { } at) continue;
            points.Add(new GeoSample(Json.Time(position["timestamp"]), at.Lat, at.Lon, Json.Number(position["altitudeMeters"]), Json.Number(position["accuracyMeters"])));
        }
        if (points.Count == 0 && markers.Count == 0) throw new RecordingFormatException("No Google location history found.");
        var timed = points.Where(p => p.Time is not null).OrderBy(p => p.Time).DistinctBy(p => (p.Time, p.Latitude, p.Longitude)).ToList();
        return new RecordingData(Format, null, "Google location history", timed.Count == 0 ? [] : [timed], markers.OrderBy(m => m.Time).ToList(), activities.OrderBy(a => a.From).ToList());
    }

    private static double? E7(JsonNode? node) => Json.Number(node) is { } v && Math.Abs(v / 1e7) <= 180 ? v / 1e7 : null;

    private static (Instant From, Instant To)? Duration(JsonNode? duration) =>
        Json.Time(duration?["startTimestamp"] ?? duration?["startTimestampMs"]) is { } a && Json.Time(duration?["endTimestamp"] ?? duration?["endTimestampMs"]) is { } b ? (a, b) : null;

    /// <summary>"36.7383°, 139.5014°" or "geo:36.7383,139.5014".</summary>
    private static (double Lat, double Lon)? LatLng(string? text)
    {
        if (text is null) return null;
        var parts = text.Replace("geo:", "", StringComparison.Ordinal).Replace("°", "", StringComparison.Ordinal).Split(',', StringSplitOptions.TrimEntries);
        return parts.Length == 2 && Xml.Number(parts[0]) is { } lat && Xml.Number(parts[1]) is { } lon && Xml.Valid(lat, lon) ? (lat, lon) : null;
    }

    /// <summary>Google's activity types as the kinds of track parts (TRACKS.md §3.2).</summary>
    internal static string? Kind(string? type) => type?.ToUpperInvariant() switch
    {
        null => null,
        "WALKING" or "ON_FOOT" or "RUNNING" or "HIKING" => "walk",
        "CYCLING" or "ON_BICYCLE" => "bike",
        "IN_PASSENGER_VEHICLE" or "IN_VEHICLE" or "DRIVING" or "IN_TAXI" or "MOTORCYCLING" => "car",
        "IN_BUS" => "bus",
        "IN_TRAIN" or "IN_SUBWAY" or "IN_TRAM" or "IN_RAIL_VEHICLE" => "train",
        "FLYING" => "flight",
        "IN_FERRY" or "BOATING" or "SAILING" => "ferry",
        _ => null,
    };
}
