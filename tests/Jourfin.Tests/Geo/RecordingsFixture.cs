using Jourfin.Application.Projects;
using Jourfin.Application.Recordings;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo.Recordings;
using Jourfin.Tests.Format;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>
/// The fixture <c>recordings</c> (TRACKS.md §2, T10): one recording per format Jourfin reads, each imported from a
/// generated file with its original kept, each a short walk at another place and day of the sample trip.
/// <c>JOURFIN_UPDATE_FIXTURES=1</c> writes it again; otherwise this checks a fresh import gives the same.
/// </summary>
public sealed class RecordingsFixture
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    /// <summary>Where and when each format's walk is, on the sample trip (tests/example-data.yaml); 10:00 in Japan.</summary>
    private static readonly (string File, string Name, double Lat, double Lon, int Day)[] Walks =
    [
        ("senso-ji.gpx", "Senso-ji", 35.7148, 139.7967, 2),
        ("toshogu.fit", "Toshogu Shrine", 36.7581, 139.5989, 3),
        ("kegon-falls.tcx", "Kegon Falls", 36.7383, 139.5014, 3),
        ("kyoto-station.kml", "Kyoto Station", 34.9858, 135.7588, 4),
        ("fushimi-inari.kmz", "Fushimi Inari Taisha", 34.9671, 135.7727, 4),
        ("arashiyama.geojson", "Arashiyama Bamboo Grove", 35.0170, 135.6713, 5),
        ("nishiki-market-dawarich.zip", "Nishiki Market", 35.0050, 135.7649, 5),
        ("nara-park.rec", "Nara Park", 34.6851, 135.8430, 6),
        ("Records.json", "Dotonbori", 34.6687, 135.5013, 7),
    ];

    private static IReadOnlyList<GeoSample> WalkAt(double lat, double lon, int day, int hour = 1) =>
        [.. RecordingSamples.Walk(20, Instant.FromUtc(2027, 4, day, hour, 0)).Select(p => p with { Latitude = Math.Round(p.Latitude - 34.6851 + lat, 6), Longitude = Math.Round(p.Longitude - 135.8430 + lon, 6) })];

    /// <summary>The walk in a format, named after its place; the samples' waypoint at Todai-ji in Nara is left out.</summary>
    private static byte[] Bytes(string file, string name, IReadOnlyList<GeoSample> walk)
    {
        byte[] Named(byte[] text) => System.Text.Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(
            System.Text.Encoding.UTF8.GetString(text).Replace("Nara Park", name, StringComparison.Ordinal), "<wpt [^>]*><name>Todai-ji</name></wpt>|<Placemark><name>Todai-ji</name>.*?</Placemark>", ""));
        return Path.GetExtension(file) switch
        {
            ".gpx" => Named(RecordingSamples.Gpx(walk)),
            ".fit" => RecordingSamples.Fit(walk),
            ".tcx" => Named(RecordingSamples.Tcx(walk)),
            ".kml" => Named(RecordingSamples.Kml(walk)),
            ".kmz" => Zip("doc.kml", Named(RecordingSamples.Kml(walk))),
            ".geojson" => Named(RecordingSamples.GeoJson(walk)),
            ".zip" => RecordingSamples.Dawarich(walk),
            ".rec" => RecordingSamples.OwnTracksRec(walk),
            _ => RecordingSamples.GoogleRecords(walk),
        };
    }

    private static byte[] Zip(string entry, byte[] bytes)
    {
        using var memory = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = zip.CreateEntry(entry).Open();
            stream.Write(bytes);
        }
        return memory.ToArray();
    }

    [Fact]
    public async Task TheRecordingsFixtureImportsWhatAFreshProjectImports()
    {
        using var temp = new TempFolder();
        var file = temp.File("recordings.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        using (workspace)
        {
            var drop = Path.Combine(temp.Path, "drop");
            Directory.CreateDirectory(drop);
            var paths = Walks.Select(w =>
            {
                var path = Path.Combine(drop, w.File);
                File.WriteAllBytes(path, Bytes(w.File, w.Name, WalkAt(w.Lat, w.Lon, w.Day)));
                return path;
            }).ToList();
            var import = new RecordingImport(workspace);
            var result = await import.ImportAsync(paths, TestContext.Current.CancellationToken);
            Assert.Empty(result.Failed);
            // Location history is a file of months: the day of the walk in Osaka is taken from it.
            var history = Assert.Single(result.Histories);
            Assert.Equal(1, import.ImportRange(history, new TimeRange(Instant.FromUtc(2027, 4, 6, 15, 0), Instant.FromUtc(2027, 4, 7, 15, 0)), "Dotonbori").Added);
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
            Check(workspace.Document);
        }
        var folder = Path.Combine(FormatSupport.Root, "tests", "fixtures", "recordings");
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_FIXTURES") == "1")
        {
            ClocksFixture.Extract(file, folder);
            return;
        }
        Assert.True(File.Exists(Path.Combine(folder, "jourfin.yaml")), "Run with JOURFIN_UPDATE_FIXTURES=1 to write the fixture.");
        var fixture = temp.File("fixture.jourfin");
        FormatSupport.Pack(folder, fixture);
        var expected = (await Jourfin.Format.Container.ProjectFile.OpenAsync(fixture, TestContext.Current.CancellationToken)).Document;
        var fresh = (await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        Check(expected);
        Assert.Equal(Shape(expected), Shape(fresh));
    }

    private static void Check(Project p)
    {
        // Every format Jourfin reads is there, once, with its original in the asset store.
        Assert.Equal(["dawarich", "fit", "geojson", "google-history", "gpx", "kml", "kmz", "owntracks", "tcx"], p.Recordings.Select(r => r.SourceFormat).Order(StringComparer.Ordinal));
        Assert.All(p.Recordings, r => Assert.NotNull(r.Original));
        Assert.All(p.Recordings, r => Assert.InRange(r.Points.Count(), 20, r.SourceFormat == "google-history" ? 60 : 20));
        Assert.Equal(p.Recordings.Count, p.Tracks.Count);
    }

    private static string Shape(Project p) => string.Join("\n", p.Recordings.OrderBy(r => r.SourceFormat, StringComparer.Ordinal)
        .Select(r => $"{r.SourceFormat} {r.Name} {r.SourceName} {r.Points.Count()} {r.Span?.From} {r.Points.First().Latitude:0.0000} {r.Original is not null}"));
}
