using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Jourfin.Core.Model;
using Jourfin.Geo.Recordings;
using NodaTime;
using NodaTime.Text;

namespace Jourfin.Tests.Geo;

/// <summary>
/// One synthetic walk in Nara Park, from the park towards Todai-ji on the sample trip's day 6, written in every format
/// Jourfin reads (T05 acceptance). Made up: thirty points a minute apart along a gentle curve.
/// </summary>
public static class RecordingSamples
{
    /// <summary>10:00 in Nara on 8 April 2027.</summary>
    public static readonly Instant Start = Instant.FromUtc(2027, 4, 8, 1, 0);

    /// <summary>The walk: one point a minute.</summary>
    public static IReadOnlyList<GeoSample> Walk(int count = 30, Instant? start = null, double shift = 0) => [.. Enumerable.Range(0, count).Select(i => new GeoSample(
        (start ?? Start) + Duration.FromMinutes(i),
        Math.Round(34.6851 + 0.00013 * i + shift, 6),
        Math.Round(135.8430 - 0.00011 * i + 0.00002 * Math.Sin(i / 3.0), 6),
        Math.Round(100 + 0.4 * i, 1)))];

    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private static string T(Instant t) => InstantPattern.ExtendedIso.Format(t);

    public static byte[] Gpx(IReadOnlyList<GeoSample> walk, string creator = "Pixel 8 GPS Logger") => Encoding.UTF8.GetBytes(
        $"""<?xml version="1.0" encoding="UTF-8"?><gpx version="1.1" creator="{creator}" xmlns="http://www.topografix.com/GPX/1/1"><wpt lat="34.6890" lon="135.8398"><name>Todai-ji</name></wpt><trk><name>Nara Park</name><trkseg>"""
        + string.Concat(walk.Select(p => $"""<trkpt lat="{F(p.Latitude)}" lon="{F(p.Longitude)}"><ele>{F(p.Elevation!.Value)}</ele><time>{T(p.Time!.Value)}</time></trkpt>"""))
        + "</trkseg></trk></gpx>");

    public static byte[] Tcx(IReadOnlyList<GeoSample> walk) => Encoding.UTF8.GetBytes(
        """<?xml version="1.0" encoding="UTF-8"?><TrainingCenterDatabase xmlns="http://www.garmin.com/xmlschemas/TrainingCenterDatabase/v2"><Activities><Activity Sport="Other"><Lap><Track>"""
        + string.Concat(walk.Select(p => $"<Trackpoint><Time>{T(p.Time!.Value)}</Time><Position><LatitudeDegrees>{F(p.Latitude)}</LatitudeDegrees><LongitudeDegrees>{F(p.Longitude)}</LongitudeDegrees></Position><AltitudeMeters>{F(p.Elevation!.Value)}</AltitudeMeters></Trackpoint>"))
        + "</Track></Lap><Creator><Name>Forerunner 265</Name></Creator></Activity></Activities></TrainingCenterDatabase>");

    public static byte[] Kml(IReadOnlyList<GeoSample> walk) => Encoding.UTF8.GetBytes(
        """<?xml version="1.0" encoding="UTF-8"?><kml xmlns="http://www.opengis.net/kml/2.2" xmlns:gx="http://www.google.com/kml/ext/2.2"><Document><name>Nara Park</name><Placemark><gx:Track>"""
        + string.Concat(walk.Select(p => $"<when>{T(p.Time!.Value)}</when>"))
        + string.Concat(walk.Select(p => $"<gx:coord>{F(p.Longitude)} {F(p.Latitude)} {F(p.Elevation!.Value)}</gx:coord>"))
        + """</gx:Track></Placemark><Placemark><name>Todai-ji</name><Point><coordinates>135.8398,34.6890,0</coordinates></Point></Placemark></Document></kml>""");

    public static byte[] Kmz(IReadOnlyList<GeoSample> walk) => Zip(("doc.kml", Kml(walk)));

    public static byte[] GeoJson(IReadOnlyList<GeoSample> walk) => Encoding.UTF8.GetBytes(
        """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"Nara Park","coordTimes":["""
        + string.Join(",", walk.Select(p => $"\"{T(p.Time!.Value)}\""))
        + """]},"geometry":{"type":"LineString","coordinates":["""
        + string.Join(",", walk.Select(p => $"[{F(p.Longitude)},{F(p.Latitude)},{F(p.Elevation!.Value)}]"))
        + "]}}]}");

    /// <summary>Dawarich's export: a ZIP with a GeoJSON collection of points carrying a Unix timestamp.</summary>
    public static byte[] Dawarich(IReadOnlyList<GeoSample> walk) => Zip(("export.json", Encoding.UTF8.GetBytes(
        """{"type":"FeatureCollection","features":["""
        + string.Join(",", walk.Select(p => $$"""{"type":"Feature","geometry":{"type":"Point","coordinates":[{{F(p.Longitude)}},{{F(p.Latitude)}}]},"properties":{"timestamp":{{p.Time!.Value.ToUnixTimeSeconds()}},"altitude":{{F(p.Elevation!.Value)}},"velocity":"1.2","accuracy":5""" + "}}"))
        + "]}")));

    /// <summary>An OwnTracks Recorder file: one line per record, with a transition the reader skips.</summary>
    public static byte[] OwnTracksRec(IReadOnlyList<GeoSample> walk) => Encoding.UTF8.GetBytes(string.Concat(walk.Select(p =>
        $$"""{{T(p.Time!.Value)}}	*                 	{"_type":"location","tid":"al","lat":{{F(p.Latitude)}},"lon":{{F(p.Longitude)}},"alt":{{F(p.Elevation!.Value)}},"acc":8,"tst":{{p.Time!.Value.ToUnixTimeSeconds()}}}""" + "\n"))
        + T(walk[^1].Time!.Value) + "\t*                 \t{\"_type\":\"transition\",\"event\":\"leave\",\"tst\":1}\n");

    /// <summary>A Records.json of the older Takeout: the walk plus two months of points around Tokyo and Kyoto.</summary>
    public static byte[] GoogleRecords(IReadOnlyList<GeoSample> walk)
    {
        // Two months of hourly points around Tokyo Station, made up.
        (double Lat, double Lon) tokyo = (35.6812, 139.7671);
        var others = Enumerable.Range(0, 60 * 24).Select(i => new GeoSample(Instant.FromUtc(2027, 3, 1, 0, 0) + Duration.FromHours(i), tokyo.Lat + (i % 7) / 1000.0, tokyo.Lon, null, 20));
        var all = others.Where(o => o.Time < Start - Duration.FromHours(12) || o.Time > Start + Duration.FromHours(24)).Concat(walk.Select(w => w with { Accuracy = 10 })).OrderBy(p => p.Time);
        return Encoding.UTF8.GetBytes("""{"locations":["""
            + string.Join(",", all.Select(p => $$"""{"latitudeE7":{{(long)Math.Round(p.Latitude * 1e7)}},"longitudeE7":{{(long)Math.Round(p.Longitude * 1e7)}},"accuracy":{{F(p.Accuracy ?? 20)}},{{(p.Elevation is { } e ? $"\"altitude\":{F(e)}," : "")}}"timestamp":"{{T(p.Time!.Value)}}"}"""))
            + "]}");
    }

    /// <summary>The phone's newer Timeline.json: a path for the walk, an activity, a visit and raw signals.</summary>
    public static byte[] GoogleTimeline(IReadOnlyList<GeoSample> walk)
    {
        string Q(Instant t) => "\"" + T(t) + "\"";
        var from = Q(walk[0].Time!.Value);
        var to = Q(walk[^1].Time!.Value);
        var path = string.Join(",", walk.Select(p => "{\"point\":\"" + F(p.Latitude) + "°, " + F(p.Longitude) + "°\",\"time\":" + Q(p.Time!.Value) + "}"));
        return Encoding.UTF8.GetBytes(
            "{\"semanticSegments\":["
            + "{\"startTime\":" + from + ",\"endTime\":" + to + ",\"timelinePath\":[" + path + "]},"
            + "{\"startTime\":" + from + ",\"endTime\":" + to + ",\"activity\":{\"topCandidate\":{\"type\":\"WALKING\"}}},"
            + "{\"startTime\":" + to + ",\"endTime\":" + Q(walk[^1].Time!.Value + Duration.FromHours(1)) + ",\"visit\":{\"topCandidate\":{\"placeLocation\":{\"latLng\":\"34.6890°, 135.8398°\"}}}}"
            + "],\"rawSignals\":[]}");
    }

    private static byte[] Zip(params (string Name, byte[] Bytes)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in entries)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(bytes);
            }
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// A FIT file as a Garmin watch writes one: file_id, then records with position, enhanced altitude and a full
    /// timestamp, every other record with a compressed timestamp header; little endian, or big endian when asked.
    /// </summary>
    public static byte[] Fit(IReadOnlyList<GeoSample> walk, bool bigEndian = false)
    {
        var epoch = Instant.FromUtc(1989, 12, 31, 0, 0);
        var data = new MemoryStream();
        void U8(byte v) => data.WriteByte(v);
        void U16(ushort v) { var b = new byte[2]; if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(b, v); else BinaryPrimitives.WriteUInt16LittleEndian(b, v); data.Write(b); }
        void U32(uint v) { var b = new byte[4]; if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(b, v); else BinaryPrimitives.WriteUInt32LittleEndian(b, v); data.Write(b); }
        void Define(byte local, ushort global, params (byte Num, byte Size, byte Type)[] fields)
        {
            U8((byte)(0x40 | local)); U8(0); U8(bigEndian ? (byte)1 : (byte)0); U16(global); U8((byte)fields.Length);
            foreach (var f in fields) { U8(f.Num); U8(f.Size); U8(f.Type); }
        }
        Define(0, 0, (0, 1, 0x00), (1, 2, 0x84), (2, 2, 0x84), (4, 4, 0x86));
        U8(0); U8(4); U16(1); U16(4315); U32((uint)(Start - epoch).TotalSeconds);
        Define(1, 20, (253, 4, 0x86), (0, 4, 0x85), (1, 4, 0x85), (78, 4, 0x86));
        Define(2, 20, (0, 4, 0x85), (1, 4, 0x85), (78, 4, 0x86));
        uint? last = null;
        foreach (var p in walk)
        {
            var seconds = (uint)(p.Time!.Value - epoch).TotalSeconds;
            var lat = (uint)(int)Math.Round(p.Latitude / (180.0 / 2147483648.0));
            var lon = (uint)(int)Math.Round(p.Longitude / (180.0 / 2147483648.0));
            var alt = (uint)Math.Round((p.Elevation!.Value + 500) * 5);
            if (last is { } l && seconds - l < 32 && seconds % 2 == 0)
            {
                U8((byte)(0x80 | (2 << 5) | (seconds & 0x1F))); U32(lat); U32(lon); U32(alt);
            }
            else
            {
                U8(1); U32(seconds); U32(lat); U32(lon); U32(alt);
            }
            last = seconds;
        }
        Define(3, 18, (5, 1, 0x00));
        U8(3); U8(11);
        var body = data.ToArray();
        var file = new byte[14 + body.Length + 2];
        file[0] = 14; file[1] = 0x20;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 2132);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)body.Length);
        ".FIT"u8.CopyTo(file.AsSpan(8));
        body.CopyTo(file, 14);
        return file;
    }

    /// <summary>
    /// The hike to Kegon Falls near Nikko: walking from 09:40 (JST), lunch at a restaurant from 11:55 to 12:50 with the
    /// watch still recording, walking on, then the bus back from 14:10, all in one recording every 30 seconds.
    /// </summary>
    public static (List<RecordedPoint> All, List<RecordedPoint> Walking) Kegon()
    {
        var start = Instant.FromUtc(2027, 4, 5, 0, 40);
        var points = new List<RecordedPoint>();
        var walking = new List<RecordedPoint>();
        var (lat, lon) = (36.7450, 139.4930);
        for (var t = start; t < start + Duration.FromMinutes(135); t += Duration.FromSeconds(30))
        {
            lat -= 0.00012; lon += 0.00004;           // about 4 km/h
            points.Add(new RecordedPoint(t, lat, lon, 1270 + 0.05 * points.Count));
        }
        walking.AddRange(points);
        var (restaurantLat, restaurantLon) = (lat, lon);
        for (var t = start + Duration.FromMinutes(135); t < start + Duration.FromMinutes(190); t += Duration.FromSeconds(30))
        {
            points.Add(new RecordedPoint(t, restaurantLat + 0.00002 * (points.Count % 3 - 1), restaurantLon + 0.00002 * (points.Count % 2), 1280));
        }
        var afterLunch = points.Count;
        for (var t = start + Duration.FromMinutes(190); t < start + Duration.FromMinutes(270); t += Duration.FromSeconds(30))
        {
            lat -= 0.00012; lon += 0.00004;
            points.Add(new RecordedPoint(t, lat, lon, 1280 - 0.05 * (points.Count - afterLunch)));
        }
        walking.AddRange(points.Skip(afterLunch));
        for (var t = start + Duration.FromMinutes(270); t <= start + Duration.FromMinutes(330); t += Duration.FromSeconds(30))
        {
            lat -= 0.0012; lon -= 0.0006;              // the bus, about 40 km/h
            points.Add(new RecordedPoint(t, lat, lon, 1000));
        }
        return (points, walking);
    }
}
