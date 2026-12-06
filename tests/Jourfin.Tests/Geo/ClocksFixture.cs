using System.IO.Compression;
using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Application.Recordings;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Tests.Format;
using Jourfin.Tests.Media;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Tests.Geo;

/// <summary>
/// The fixture <c>clocks</c> (GEO.md §§3–6, T09): a camera left on German summer time in Kyoto and calibrated against a
/// walk, a phone with its offsets and a stale fix kept aside, a camera dated by two photos with its drift, and a photo
/// placed by hand. <c>JOURFIN_UPDATE_FIXTURES=1</c> writes it again; otherwise this checks a fresh project fuses the same.
/// </summary>
public sealed class ClocksFixture
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    private static readonly Offset Berlin = Offset.FromHours(2);

    [Fact]
    public async Task TheClocksFixtureFusesWhatAFreshProjectFuses()
    {
        using var temp = new TempFolder();
        var file = temp.File("clocks.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        using (workspace)
        {
            var link = new TripLink { Id = new Id<TripLink>(new Guid("0195f36c-4d2c-7000-8000-0000000b0001")), Path = "/home/alex/Trips/Spring in Japan" };
            Assert.True(workspace.Execute(new AddTripLink(link)).Succeeded);
            Assert.True(workspace.Execute(new SetTripSnapshot(link.Id, new TripSnapshot
            {
                Id = link.Id,
                Title = "Spring in Japan",
                Start = new LocalDate(2027, 4, 2),
                End = new LocalDate(2027, 4, 9),
                Zone = "Asia/Tokyo",
            })).Succeeded);

            // The walk up to Fushimi Inari Taisha, a point every ten seconds.
            var walk = Enumerable.Range(0, 540).Select(i => new RecordedPoint(Instant.FromUtc(2027, 4, 3, 0, 30) + Duration.FromSeconds(10 * i), 34.9650 + 0.00004 * i, 135.7700 + 0.00003 * i, 40 + i * 0.1)).ToList();
            var drop = Path.Combine(temp.Path, "drop");
            Directory.CreateDirectory(drop);
            var gpx = Path.Combine(drop, "inari.gpx");
            File.WriteAllBytes(gpx, Jourfin.Geo.Recordings.GpxWriter.Write(new Jourfin.Geo.Recordings.RecordingData("gpx", "Fushimi Inari Taisha", "Forerunner 265",
                [walk.Select(p => new Jourfin.Geo.Recordings.GeoSample(p.Time, p.Latitude, p.Longitude, p.Elevation)).ToList()], [], []), "Forerunner 265"));
            await new RecordingImport(workspace).ImportAsync([gpx], TestContext.Current.CancellationToken);

            var camera = Path.Combine(temp.Path, "Camera");
            DateTime Wall(Instant t, Offset o) => t.WithOffset(o).LocalDateTime.ToDateTimeUnspecified();
            (double, double) On(Instant t) => walk.Where(p => p.Time == t).Select(p => (p.Latitude, p.Longitude)).Single();
            foreach (var (minutes, n) in new[] { (10, 1), (35, 2), (70, 3) })
            {
                var t = Instant.FromUtc(2027, 4, 3, 0, 30) + Duration.FromMinutes(minutes);
                var (lat, lon) = On(t);
                SyntheticPhoto.Write(camera, $"DSC0{n:000}.JPG", SyntheticPhoto.Jpeg(48, 32, new SKColor((byte)(60 * n), 120, 160), new SyntheticPhoto.Exif(Wall(t, Berlin), Make: "SONY", Model: "ILCE-7M4", Latitude: lat, Longitude: lon)));
            }
            // The phone writes its offset; at 10:20 it still had its last fix from Kyoto Station.
            var phone = Instant.FromUtc(2027, 4, 3, 1, 20);
            SyntheticPhoto.Write(camera, "PXL_0001.JPG", SyntheticPhoto.Jpeg(48, 32, SKColors.OrangeRed, new SyntheticPhoto.Exif(Wall(phone, Offset.FromHours(9)), "+09:00", "Google", "Pixel 9", Latitude: 34.9858, Longitude: 135.7588)));
            // A waterproof camera without GPS, dated by hand on two days.
            SyntheticPhoto.Write(camera, "P4020001.JPG", SyntheticPhoto.Jpeg(48, 32, SKColors.Teal, new SyntheticPhoto.Exif(new DateTime(2027, 4, 2, 10, 0, 0), Make: "OM Digital Solutions", Model: "TG-7")));
            SyntheticPhoto.Write(camera, "P4080001.JPG", SyntheticPhoto.Jpeg(48, 32, SKColors.DarkCyan, new SyntheticPhoto.Exif(new DateTime(2027, 4, 8, 10, 0, 0), Make: "OM Digital Solutions", Model: "TG-7")));
            using var cache = new Jourfin.Infrastructure.MediaCache(Path.Combine(temp.Path, "cache"));
            await new MediaImport(workspace, cache).ImportAsync([camera], cancellation: TestContext.Current.CancellationToken);

            var library = workspace.Document.Library;
            var first = library.Single(m => m.Name == "P4020001.JPG");
            var second = library.Single(m => m.Name == "P4080001.JPG");
            var tg = new Id<ClockOffset>(new Guid("0195f36c-4d2c-7000-8000-0000000b0002"));
            Assert.True(workspace.Execute(new AnchorPhoto(first.Id, tg, Instant.FromUtc(2027, 4, 2, 0, 55))).Succeeded);
            Assert.True(workspace.Execute(new AnchorPhoto(second.Id, tg, Instant.FromUtc(2027, 4, 8, 0, 53))).Succeeded);
            // The second one was at the Kiyomizu-dera terrace, by hand.
            Assert.True(workspace.Execute(new PlaceMedia([second.Id], new GeoPosition(34.9949, 135.7850))).Succeeded);
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
            Check(workspace.Document);
        }
        var folder = Path.Combine(FormatSupport.Root, "tests", "fixtures", "clocks");
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_FIXTURES") == "1")
        {
            Extract(file, folder);
            return;
        }
        Assert.True(File.Exists(Path.Combine(folder, "jourfin.yaml")), "Run with JOURFIN_UPDATE_FIXTURES=1 to write the fixture.");
        var fixture = temp.File("fixture.jourfin");
        FormatSupport.Pack(folder, fixture);
        var expected = (await Jourfin.Format.Container.ProjectFile.OpenAsync(fixture, TestContext.Current.CancellationToken)).Document;
        var fresh = (await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        Check(expected);
        Assert.Equal(Shape(expected), Shape(fresh));
        // Fusion of the fixture as it is changes nothing.
        Assert.Null(new Jourfin.Application.Timeline.Fusion().Run(expected));
    }

    private static void Check(Project p)
    {
        var sony = p.Clocks.Single(c => c.Camera == "SONY ILCE-7M4");
        Assert.Equal((ClockBasis.Calibrated, Duration.FromHours(7), "Asia/Tokyo"), (sony.Basis, sony.Offset, sony.Zone));
        var tg = p.Clocks.Single(c => c.Camera.Contains("TG-7", StringComparison.Ordinal));
        Assert.Equal((ClockBasis.Manual, 2, Duration.FromSeconds(-20)), (tg.Basis, tg.Anchors.Count, tg.Drift));
        var phone = p.Library.Single(m => m.Name == "PXL_0001.JPG");
        Assert.Equal(TimeBasis.Zoned, phone.Taken!.Basis);
        Assert.Equal(Offset.FromHours(9), phone.Taken.Recorded);
        Assert.NotNull(phone.Gps);
        Assert.NotNull(phone.Position!.From);
        Assert.Equal(Provenance.Manual, p.Library.Single(m => m.Name == "P4080001.JPG").Position!.Provenance);
        Assert.All(p.Library.Where(m => m.Camera == "SONY ILCE-7M4"), m => Assert.Equal(TimeBasis.LocalCalibrated, m.Taken!.Basis));
    }

    private static string Shape(Project p) => string.Join("\n",
        p.Clocks.OrderBy(c => c.Camera, StringComparer.Ordinal).Select(c => $"{c.Camera} {c.Basis} {c.Offset} {c.Zone} {c.Drift} {c.Anchors.Count}")
            .Concat(p.Library.OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => $"{m.Name} {m.Taken?.Instant} {m.Taken?.Basis} {m.Position?.Provenance} {m.Position?.Latitude:0.0000} {m.Position?.Longitude:0.0000} {m.Gps is not null}")));

    /// <summary>Writes the saved project into the fixture folder: text as text, assets byte for byte.</summary>
    internal static void Extract(string file, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFileSystemEntries(folder).Where(e => Path.GetFileName(e) != "README.md"))
        {
            if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
            else File.Delete(old);
        }
        using var archive = ZipFile.OpenRead(file);
        foreach (var entry in archive.Entries.Where(e => e.FullName != "mimetype" && !e.FullName.EndsWith('/')))
        {
            var target = Path.Combine(folder, entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }
}
