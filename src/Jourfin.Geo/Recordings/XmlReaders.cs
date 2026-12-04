using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using NodaTime;
using NodaTime.Text;

namespace Jourfin.Geo.Recordings;

/// <summary>Reading the XML formats: GPX, TCX, KML and KMZ. Element names are matched without their namespace.</summary>
internal static class Xml
{
    public static XDocument Load(Stream stream)
    {
        // No DTDs and no external entities: a recording is data from anywhere.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
        try
        {
            using var reader = XmlReader.Create(stream, settings);
            return XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new RecordingFormatException("Not well-formed XML: " + e.Message);
        }
    }

    public static IEnumerable<XElement> All(this XContainer node, string name) => node.Descendants().Where(e => e.Name.LocalName == name);

    public static IEnumerable<XElement> Kids(this XContainer node, string name) => node.Elements().Where(e => e.Name.LocalName == name);

    public static XElement? Kid(this XContainer node, string name) => node.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    public static string? Text(this XContainer node, string name) => node.Kid(name)?.Value.Trim() is { Length: > 0 } t ? t : null;

    public static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    public static Instant? Time(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        var offset = OffsetDateTimePattern.ExtendedIso.Parse(t);
        if (offset.Success) return offset.Value.ToInstant();
        var instant = InstantPattern.ExtendedIso.Parse(t);
        if (instant.Success) return instant.Value;
        // A time without an offset in a GPS file is UTC by the formats' definitions.
        var local = LocalDateTimePattern.ExtendedIso.Parse(t);
        return local.Success ? local.Value.InUtc().ToInstant() : null;
    }

    public static bool Valid(double lat, double lon) => lat is >= -90 and <= 90 && lon is >= -180 and <= 180;
}

/// <summary>GPX 1.0 and 1.1: tracks and their segments, routes, waypoints; the creator as the device.</summary>
public sealed class GpxReader : IRecordingReader
{
    /// <inheritdoc />
    public string Format => "gpx";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) =>
        name.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase) || Sniff.Contains(head, "<gpx");

    /// <inheritdoc />
    public RecordingData Read(Stream stream)
    {
        var doc = Xml.Load(stream);
        var root = doc.Root is { Name.LocalName: "gpx" } r ? r : throw new RecordingFormatException("No <gpx> element.");
        static GeoSample? Point(XElement p)
        {
            if (Xml.Number(p.Attribute("lat")?.Value) is not { } lat || Xml.Number(p.Attribute("lon")?.Value) is not { } lon || !Xml.Valid(lat, lon)) return null;
            return new GeoSample(Xml.Time(p.Text("time")), lat, lon, Xml.Number(p.Text("ele")), Xml.Number(p.Text("hdop")) is { } hdop ? hdop * 5 : null);
        }
        var segments = new List<IReadOnlyList<GeoSample>>();
        foreach (var segment in root.Kids("trk").SelectMany(t => t.Kids("trkseg")))
        {
            var points = segment.Kids("trkpt").Select(Point).OfType<GeoSample>().ToList();
            if (points.Count > 0) segments.Add(points);
        }
        foreach (var route in root.Kids("rte"))
        {
            var points = route.Kids("rtept").Select(Point).OfType<GeoSample>().ToList();
            if (points.Count > 0) segments.Add(points);
        }
        var markers = root.Kids("wpt").Select(w => Point(w) is { } p ? new GeoMarker(w.Text("name"), p.Latitude, p.Longitude, p.Time) : null).OfType<GeoMarker>().ToList();
        var name = root.Kid("metadata")?.Text("name") ?? root.Kids("trk").Select(t => t.Text("name")).FirstOrDefault(n => n is not null);
        return new RecordingData(Format, name, root.Attribute("creator")?.Value.Trim() is { Length: > 0 } c ? c : null, segments, markers, []);
    }
}

/// <summary>Garmin's TCX: the trackpoints of each lap's track; the creator's name as the device.</summary>
public sealed class TcxReader : IRecordingReader
{
    /// <inheritdoc />
    public string Format => "tcx";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) =>
        name.EndsWith(".tcx", StringComparison.OrdinalIgnoreCase) || Sniff.Contains(head, "TrainingCenterDatabase");

    /// <inheritdoc />
    public RecordingData Read(Stream stream)
    {
        var doc = Xml.Load(stream);
        var root = doc.Root is { Name.LocalName: "TrainingCenterDatabase" } r ? r : throw new RecordingFormatException("No <TrainingCenterDatabase> element.");
        var segments = new List<IReadOnlyList<GeoSample>>();
        foreach (var track in root.All("Track"))
        {
            var points = new List<GeoSample>();
            foreach (var p in track.Kids("Trackpoint"))
            {
                var position = p.Kid("Position");
                if (Xml.Number(position?.Text("LatitudeDegrees")) is not { } lat || Xml.Number(position?.Text("LongitudeDegrees")) is not { } lon || !Xml.Valid(lat, lon)) continue;
                points.Add(new GeoSample(Xml.Time(p.Text("Time")), lat, lon, Xml.Number(p.Text("AltitudeMeters"))));
            }
            if (points.Count > 0) segments.Add(points);
        }
        var activity = root.All("Activity").FirstOrDefault();
        var device = activity?.Kid("Creator")?.Text("Name");
        return new RecordingData(Format, activity?.Attribute("Sport")?.Value, device, segments, [], []);
    }
}

/// <summary>KML and KMZ: <c>gx:Track</c> with times, <c>LineString</c> without, placemarks with a point as markers.</summary>
public sealed class KmlReader : IRecordingReader
{
    /// <inheritdoc />
    public string Format => "kml";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) =>
        name.EndsWith(".kml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".kmz", StringComparison.OrdinalIgnoreCase) || Sniff.Contains(head, "<kml");

    /// <inheritdoc />
    public RecordingData Read(Stream stream)
    {
        if (Sniff.IsZip(stream))
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName == "doc.kml") ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".kml", StringComparison.OrdinalIgnoreCase))
                ?? throw new RecordingFormatException("The KMZ holds no KML.");
            using var kml = entry.Open();
            using var copy = new MemoryStream();
            kml.CopyTo(copy);
            copy.Position = 0;
            return ReadKml(copy) with { Format = "kmz" };
        }
        return ReadKml(stream);
    }

    private RecordingData ReadKml(Stream stream)
    {
        var doc = Xml.Load(stream);
        var root = doc.Root is { Name.LocalName: "kml" } r ? r : throw new RecordingFormatException("No <kml> element.");
        var segments = new List<IReadOnlyList<GeoSample>>();
        foreach (var track in root.All("Track"))
        {
            var whens = track.Kids("when").Select(w => Xml.Time(w.Value)).ToList();
            var coords = track.Kids("coord").Select(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
            var points = new List<GeoSample>();
            for (var i = 0; i < coords.Count; i++)
            {
                if (coords[i].Length < 2 || Xml.Number(coords[i][0]) is not { } lon || Xml.Number(coords[i][1]) is not { } lat || !Xml.Valid(lat, lon)) continue;
                points.Add(new GeoSample(i < whens.Count ? whens[i] : null, lat, lon, coords[i].Length > 2 ? Xml.Number(coords[i][2]) : null));
            }
            if (points.Count > 0) segments.Add(points);
        }
        foreach (var line in root.All("LineString"))
        {
            var points = Coordinates(line.Text("coordinates")).Select(c => new GeoSample(null, c.Lat, c.Lon, c.Ele)).ToList();
            if (points.Count > 0) segments.Add(points);
        }
        var markers = new List<GeoMarker>();
        foreach (var placemark in root.All("Placemark"))
        {
            if (placemark.Kid("Point") is not { } point || Coordinates(point.Text("coordinates")).Select(x => ((double Lat, double Lon, double? Ele)?)x).FirstOrDefault() is not { } c) continue;
            markers.Add(new GeoMarker(placemark.Text("name"), c.Lat, c.Lon, Xml.Time(placemark.Kid("TimeStamp")?.Text("when"))));
        }
        var name = root.Kid("Document")?.Text("name");
        return new RecordingData(Format, name, null, segments, markers, []);
    }

    private static IEnumerable<(double Lat, double Lon, double? Ele)> Coordinates(string? text)
    {
        foreach (var tuple in (text ?? "").Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = tuple.Split(',');
            if (parts.Length < 2 || Xml.Number(parts[0]) is not { } lon || Xml.Number(parts[1]) is not { } lat || !Xml.Valid(lat, lon)) continue;
            yield return (lat, lon, parts.Length > 2 ? Xml.Number(parts[2]) : null);
        }
    }
}

/// <summary>Writes a recording as GPX 1.1, the original of a range taken from a long history (TRACKS.md §2.3).</summary>
public static class GpxWriter
{
    /// <summary>The GPX bytes, UTF-8, deterministic for the same data.</summary>
    /// <param name="data">What to write.</param>
    /// <param name="creator">The creator attribute.</param>
    public static byte[] Write(RecordingData data, string creator = "Jourfin")
    {
        XNamespace ns = "http://www.topografix.com/GPX/1/1";
        static string F(double v) => v.ToString("0.#######", CultureInfo.InvariantCulture);
        static string T(Instant t) => InstantPattern.ExtendedIso.Format(t);
        XElement Pt(string tag, double lat, double lon, double? ele, Instant? time, string? name = null) => new(ns + tag,
            new XAttribute("lat", F(lat)), new XAttribute("lon", F(lon)),
            ele is { } e ? new XElement(ns + "ele", F(e)) : null,
            time is { } t ? new XElement(ns + "time", T(t)) : null,
            name is not null ? new XElement(ns + "name", name) : null);
        var gpx = new XElement(ns + "gpx", new XAttribute("version", "1.1"), new XAttribute("creator", creator),
            data.Name is { } n ? new XElement(ns + "metadata", new XElement(ns + "name", n)) : null,
            data.Markers.Select(m => Pt("wpt", m.Latitude, m.Longitude, null, m.Time, m.Name)),
            data.Segments.Count == 0 ? null : new XElement(ns + "trk",
                data.Name is { } tn ? new XElement(ns + "name", tn) : null,
                data.Segments.Select(s => new XElement(ns + "trkseg", s.Select(p => Pt("trkpt", p.Latitude, p.Longitude, p.Elevation, p.Time))))));
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), Indent = true, NewLineChars = "\n" }))
        {
            new XDocument(new XDeclaration("1.0", "UTF-8", null), gpx).Save(writer);
        }
        return buffer.ToArray();
    }
}
