using Jourfin.Geo.Recordings;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>The recording readers (T05 §1): one walk in Nara in every format reads to the same points.</summary>
public sealed class RecordingReaderTests
{
    public static TheoryData<string, string, string> Files => new()
    {
        { "nara.gpx", "gpx", "Pixel 8 GPS Logger" },
        { "nara.fit", "fit", "Garmin 4315" },
        { "nara-big-endian.fit", "fit", "Garmin 4315" },
        { "nara.tcx", "tcx", "Forerunner 265" },
        { "nara.kml", "kml", "" },
        { "nara.kmz", "kmz", "" },
        { "nara.geojson", "geojson", "" },
        { "dawarich-export.zip", "dawarich", "Dawarich" },
        { "2027-04.rec", "owntracks", "OwnTracks al" },
        { "Records.json", "google-history", "Google location history" },
        { "Timeline.json", "google-history", "Google location history" },
    };

    private static byte[] Bytes(string name)
    {
        var walk = RecordingSamples.Walk();
        return name switch
        {
            "nara.gpx" => RecordingSamples.Gpx(walk),
            "nara.fit" => RecordingSamples.Fit(walk),
            "nara-big-endian.fit" => RecordingSamples.Fit(walk, bigEndian: true),
            "nara.tcx" => RecordingSamples.Tcx(walk),
            "nara.kml" => RecordingSamples.Kml(walk),
            "nara.kmz" => RecordingSamples.Kmz(walk),
            "nara.geojson" => RecordingSamples.GeoJson(walk),
            "dawarich-export.zip" => RecordingSamples.Dawarich(walk),
            "2027-04.rec" => RecordingSamples.OwnTracksRec(walk),
            "Records.json" => RecordingSamples.GoogleRecords(walk),
            _ => RecordingSamples.GoogleTimeline(walk),
        };
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void TheWalkReadsToTheSamePointsInEveryFormat(string name, string format, string device)
    {
        var walk = RecordingSamples.Walk();
        var data = RecordingReaders.Default.Read(name, Bytes(name))!;
        Assert.Equal(format, data.Format);
        Assert.Equal(device, data.Device ?? "");
        var points = data.Points.ToList();
        if (format == "google-history")
        {
            // The history holds two months; the walk is what the range keeps.
            points = data.Within(walk[0].Time!.Value, walk[^1].Time!.Value + Duration.FromSeconds(1)).Points.ToList();
        }
        Assert.Equal(walk.Count, points.Count);
        for (var i = 0; i < walk.Count; i++)
        {
            Assert.Equal(walk[i].Time, points[i].Time);
            // Within a metre: FIT stores positions as semicircles.
            Assert.InRange(Math.Abs(walk[i].Latitude - points[i].Latitude), 0, 1e-5);
            Assert.InRange(Math.Abs(walk[i].Longitude - points[i].Longitude), 0, 1e-5);
            if (points[i].Elevation is { } e) Assert.Equal(walk[i].Elevation!.Value, e, 1);
        }
        // Every format with elevation keeps it; the phone's Google timeline has none.
        if (name != "Timeline.json") Assert.All(points, p => Assert.NotNull(p.Elevation));
    }

    [Fact]
    public void MarkersAndActivitiesComeAlong()
    {
        var walk = RecordingSamples.Walk();
        Assert.Equal("Todai-ji", Assert.Single(RecordingReaders.Default.Read("nara.gpx", RecordingSamples.Gpx(walk))!.Markers).Name);
        Assert.Equal("Todai-ji", Assert.Single(RecordingReaders.Default.Read("nara.kml", RecordingSamples.Kml(walk))!.Markers).Name);
        var timeline = RecordingReaders.Default.Read("Timeline.json", RecordingSamples.GoogleTimeline(walk))!;
        Assert.Equal("walk", Assert.Single(timeline.Activities).Kind);
        Assert.Single(timeline.Markers);
        Assert.True(timeline.IsHistory);
        Assert.Equal(10, RecordingReaders.Default.Read("Records.json", RecordingSamples.GoogleRecords(walk))!.Within(walk[0].Time!.Value, walk[^1].Time!.Value).MedianAccuracy);
    }

    [Fact]
    public void AGpxWrittenForARangeReadsBack()
    {
        var walk = RecordingSamples.Walk();
        var history = RecordingReaders.Default.Read("Records.json", RecordingSamples.GoogleRecords(walk))!;
        var range = history.Within(walk[0].Time!.Value, walk[^1].Time!.Value + Duration.FromSeconds(1));
        var gpx = GpxWriter.Write(range with { Name = "Nara Park" });
        Assert.Equal(gpx, GpxWriter.Write(range with { Name = "Nara Park" }));
        var back = RecordingReaders.Default.Read("range.gpx", gpx)!;
        Assert.Equal(range.Points.Select(p => (p.Time, Math.Round(p.Latitude, 6), Math.Round(p.Longitude, 6))), back.Points.Select(p => (p.Time, p.Latitude, p.Longitude)));
    }

    [Theory]
    [InlineData("walk.gpx", "<gpx><trk><trkseg><trkpt lat=\"a\"")]
    [InlineData("Records.json", "{\"locations\": [{\"latitudeE7\": 346851000,")]
    [InlineData("walk.gpx", "<!DOCTYPE gpx [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><gpx>&x;</gpx>")]
    public void BrokenFilesSayWhatIsWrong(string name, string text) =>
        Assert.Throws<RecordingFormatException>(() => RecordingReaders.Default.Read(name, System.Text.Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void FilesNoReaderTakesAreNotRecordings() =>
        Assert.Null(RecordingReaders.Default.Read("notes.txt", "Lunch at Nishiki Market"u8.ToArray()));
}
