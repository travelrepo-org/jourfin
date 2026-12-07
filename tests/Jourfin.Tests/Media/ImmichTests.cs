using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Infrastructure;
using Jourfin.Media.Immich;
using Jourfin.Tests.Format;
using NodaTime;
using SkiaSharp;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Media;

/// <summary>A secret store in memory, for tests.</summary>
public sealed class MemorySecrets : ISecretStore
{
    public Dictionary<string, string> Values { get; } = [];

    public bool SessionOnly => false;

    public Task<string?> ReadAsync(string key, CancellationToken cancellation = default) => Task.FromResult(Values.GetValueOrDefault(key));

    public Task WriteAsync(string key, string value, CancellationToken cancellation = default)
    {
        Values[key] = value;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken cancellation = default)
    {
        Values.Remove(key);
        return Task.CompletedTask;
    }
}

/// <summary>
/// A fake Immich server (2.x API as Jourfin reads it): 600 assets in three albums of 200, the sample trip's days and
/// places in one, a weekend in Hamburg in another, an Auckland album; one Live Photo with its video. It counts the
/// originals it hands out and accepts only its key, with the rights it was given.
/// </summary>
public sealed class FakeImmich : HttpMessageHandler
{
    public const string Key = "test-key-6d1f0c9e2b";
    public ConcurrentBag<string> Originals { get; } = [];
    public ConcurrentBag<string> Bodies { get; } = [];
    public List<string> Rights { get; set; } = ["asset.read", "asset.view", "asset.download", "album.read"];
    public string Version { get; set; } = "2.1.0";

    public sealed record Fake(string Id, string Album, string Name, Instant Taken, string Zone, double Lat, double Lon, string? Live = null, bool Video = false, int? Rating = null, bool Favorite = false);

    public List<Fake> Assets { get; } = [];

    public static readonly (string Id, string Name)[] Albums = [("a-japan", "Spring in Japan"), ("a-hamburg", "Weekend in Hamburg"), ("a-auckland", "Auckland")];

    public FakeImmich()
    {
        var tokyo = DateTimeZoneProviders.Tzdb["Asia/Tokyo"];
        (string Name, double Lat, double Lon)[] japan = [("Tokyo", 35.6812, 139.7671), ("Nikko", 36.7581, 139.5989), ("Kyoto", 34.9858, 135.7588), ("Nara", 34.6851, 135.8430), ("Osaka", 34.6687, 135.5013)];
        for (var i = 0; i < 200; i++)
        {
            // Three in four on the trip's days, the rest the week after; all in Japan.
            var day = i % 4 == 3 ? 12 + i % 3 : 3 + i % 6;
            var spot = japan[i % 5];
            var taken = new LocalDateTime(2027, 4, day, 8 + i % 11, i % 60).InZoneLeniently(tokyo).ToInstant();
            Assets.Add(new Fake($"j{i:000}", "a-japan", $"DSC{i:00000}.JPG", taken, "Asia/Tokyo", spot.Lat + i % 9 * 0.001, spot.Lon));
        }
        for (var i = 0; i < 200; i++) Assets.Add(new Fake($"h{i:000}", "a-hamburg", $"IMG_{i:0000}.JPG", Instant.FromUtc(2026, 6, 6 + i % 2, 10, i % 60), "Europe/Berlin", 53.5511, 9.9937));
        for (var i = 0; i < 199; i++) Assets.Add(new Fake($"n{i:000}", "a-auckland", $"PXL_{i:0000}.JPG", Instant.FromUtc(2026, 12, 20 + i % 5, 1, i % 60), "Pacific/Auckland", -36.8485, 174.7633));
        // A Live Photo in Kyoto on the trip, its video a separate asset.
        Assets.Add(new Fake("j-live", "a-japan", "IMG_5001.HEIC", new LocalDateTime(2027, 4, 5, 15, 0).InZoneLeniently(tokyo).ToInstant(), "Asia/Tokyo", 34.9671, 135.7727, Live: "j-live-mov"));
    }

    private static HttpResponseMessage JsonAnswer(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/api/server/version")
        {
            var v = Version.Split('.').Select(int.Parse).ToArray();
            return JsonAnswer(new { major = v[0], minor = v[1], patch = v[2] });
        }
        if (!request.Headers.TryGetValues("x-api-key", out var keys) || keys.Single() != Key) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        if (path == "/api/api-keys/me") return Version.StartsWith('1') ? new HttpResponseMessage(HttpStatusCode.NotFound) : JsonAnswer(new { name = "Jourfin", permissions = Rights });
        if (path == "/api/users/me") return Rights.Contains("all") ? JsonAnswer(new { id = "u1" }) : new HttpResponseMessage(HttpStatusCode.Forbidden);
        bool May(string right) => Rights.Contains("all") || Rights.Contains(right);
        if (path == "/api/albums" && request.Method == HttpMethod.Get)
        {
            if (!May("album.read")) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            return JsonAnswer(Albums.Select(a => new { id = a.Id, albumName = a.Name, assetCount = Assets.Count(x => x.Album == a.Id) }));
        }
        if (path == "/api/search/metadata" && request.Method == HttpMethod.Post)
        {
            if (!May("asset.read")) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            Bodies.Add(body.ToJsonString());
            var page = body["page"]?.GetValue<int>() ?? 1;
            var size = body["size"]?.GetValue<int>() ?? 250;
            var albums = body["albumIds"]?.AsArray().Select(x => x!.GetValue<string>()).ToHashSet();
            var after = body["takenAfter"]?.GetValue<string>() is { } a ? NodaTime.Text.InstantPattern.ExtendedIso.Parse(a).Value : Instant.MinValue;
            var before = body["takenBefore"]?.GetValue<string>() is { } b ? NodaTime.Text.InstantPattern.ExtendedIso.Parse(b).Value : Instant.MaxValue;
            var matching = Assets.Where(x => (albums is null || albums.Contains(x.Album)) && x.Taken >= after && x.Taken < before).ToList();
            var items = matching.Skip((page - 1) * size).Take(size).Select(x => new
            {
                id = x.Id,
                type = "IMAGE",
                originalFileName = x.Name,
                originalMimeType = x.Name.EndsWith(".HEIC", StringComparison.Ordinal) ? "image/heic" : "image/jpeg",
                fileCreatedAt = x.Taken.ToString(),
                fileModifiedAt = x.Taken.ToString(),
                localDateTime = x.Taken.InZone(DateTimeZoneProviders.Tzdb[x.Zone]).LocalDateTime.ToDateTimeUnspecified().ToString("yyyy-MM-ddTHH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + "Z",
                livePhotoVideoId = x.Live,
                isTrashed = false,
                isFavorite = x.Favorite,
                exifInfo = new { rating = x.Rating, dateTimeOriginal = x.Taken.ToString(), timeZone = x.Zone, latitude = x.Lat, longitude = x.Lon, make = "SONY", model = "ILCE-7M4", exifImageWidth = 64, exifImageHeight = 48, fileSizeInByte = 4000, city = "Somewhere", country = "Elsewhere" },
            }).ToList();
            var next = page * size < matching.Count ? (page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            return JsonAnswer(new { assets = new { items, nextPage = next } });
        }
        if (path.StartsWith("/api/assets/", StringComparison.Ordinal))
        {
            var id = path.Split('/')[3];
            if (path.EndsWith("/thumbnail", StringComparison.Ordinal))
            {
                if (!May("asset.view")) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(SyntheticPhoto.Jpeg(32, 24, SKColors.Teal)) };
            }
            if (path.EndsWith("/original", StringComparison.Ordinal))
            {
                if (!May("asset.download")) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                Originals.Add(id);
                if (id == "j-live-mov") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0, 0, 0, 24, .. "ftypqt  "u8.ToArray(), 0, 0, 2, 0, .. "qt  qt  "u8.ToArray(), .. new byte[64]]) };
                var fake = Assets.First(x => x.Id == id);
                var local = fake.Taken.InZone(DateTimeZoneProviders.Tzdb[fake.Zone]);
                var stable = id.Aggregate(17u, (h, c) => h * 31 + c);
                var color = new SKColor((byte)stable, (byte)(stable >> 8), (byte)(stable >> 16));
                var exif = new SyntheticPhoto.Exif(local.LocalDateTime.ToDateTimeUnspecified(), local.Offset.ToString("m", System.Globalization.CultureInfo.InvariantCulture), "SONY", "ILCE-7M4", 1, fake.Lat, fake.Lon);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(SyntheticPhoto.Jpeg(64, 48, color, exif)) };
            }
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}

/// <summary>The Immich source (T08) against the fake server: health, albums, the trip's filter, downloads and the key.</summary>
public sealed class ImmichTests
{
    private static MediaSource Server(Guid id) => new() { Id = new Id<MediaSource>(id), Kind = SourceKind.Immich, Name = "Home server", Server = "https://photos.example.org" };

    [Fact]
    public async Task AnAlbumLimitedToTheTripsDaysAndPlacesImportsExactlyTheChosenOriginals()
    {
        using var temp = new TempFolder();
        var fake = new FakeImmich();
        var secrets = new MemorySecrets();
        var immich = new ImmichSource(secrets, fake);
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 4, 20, 18, 0)))).Value!;
        using var _ = workspace;
        var source = Server(IdOf<MediaSource>(0x8000).Value);
        await secrets.WriteAsync(ImmichSource.KeyName(source.Id), FakeImmich.Key, TestContext.Current.CancellationToken);
        Assert.True(workspace.Execute(new AddSource(source)).Succeeded);

        var health = await immich.CheckAsync(source, TestContext.Current.CancellationToken);
        Assert.True(health.Reachable);
        Assert.Equal("2.1.0", health.Version);
        Assert.Empty(health.Missing);
        var albums = await immich.AlbumsAsync(source, TestContext.Current.CancellationToken);
        Assert.Equal([("Auckland", 199), ("Spring in Japan", 201), ("Weekend in Hamburg", 200)], albums.Select(a => (a.Name, a.Count)));

        // The album and the trip's days go to the server; the places are filtered here.
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        var tokyo = DateTimeZoneProviders.Tzdb["Asia/Tokyo"];
        var query = new SourceQuery(["a-japan"], new LocalDate(2027, 4, 2).AtStartOfDayInZone(tokyo).ToInstant(), new LocalDate(2027, 4, 10).AtStartOfDayInZone(tokyo).ToInstant());
        var listed = await SourceCatalog.ScanAsync(source, immich, cache, null, TestContext.Current.CancellationToken, query);
        Assert.Equal(151, listed.Count);
        Assert.Empty(fake.Originals);
        Assert.All(fake.Bodies, b => Assert.DoesNotContain("latitude", b, StringComparison.OrdinalIgnoreCase));
        var project = workspace.Document;
        var nara = SourceCatalog.Filter(listed, new CatalogFilter(Places: [(new GeoPoint(34.6851, 135.8430), 5)]), project);
        Assert.InRange(nara.Count, 25, 35);
        Assert.All(nara, i => Assert.InRange(i.Latitude!.Value, 34.68, 34.70));

        // Fifty chosen, fifty downloaded: nothing else, and each keeps its asset id.
        var chosen = listed.Where(i => i.Linked is null).Take(50).ToList();
        var result = await ServerImport.ImportAsync(new MediaImport(workspace, cache), immich, source, chosen, Path.Combine(temp.Path, "cache", "downloads"), cancellation: TestContext.Current.CancellationToken);
        Assert.Equal(50, result.Added);
        Assert.Equal(chosen.Select(i => i.Ref).Order(), fake.Originals.Order());
        Assert.Equal(chosen.Select(i => i.Ref).Order(), workspace.Document.Library.Select(m => m.SourceRef!).Order());
        Assert.All(workspace.Document.Library, m => Assert.Equal(source.Id, m.Source));
        Assert.All(workspace.Document.Library, m => Assert.Equal(Provenance.Measured, m.Position!.Provenance));

        // The Live Photo comes with its video as one item.
        var live = listed.Single(i => i.Linked is not null);
        var paired = await ServerImport.ImportAsync(new MediaImport(workspace, cache), immich, source, [live], Path.Combine(temp.Path, "cache", "downloads"), cancellation: TestContext.Current.CancellationToken);
        Assert.Contains("j-live-mov", fake.Originals);
        Assert.Equal(1, paired.Added);
        var item = workspace.Document.Library.Single(m => m.SourceRef == "j-live");
        Assert.NotNull(item.Motion);
    }

    [Fact]
    public async Task AKeyWithoutTheRightToDownloadIsNamedBeforeAnImportFailsAndAnOlderServerIsANote()
    {
        using var temp = new TempFolder();
        var fake = new FakeImmich { Rights = ["asset.read", "asset.view", "album.read"] };
        var secrets = new MemorySecrets();
        var immich = new ImmichSource(secrets, fake);
        var source = Server(IdOf<MediaSource>(0x8001).Value);
        await secrets.WriteAsync(ImmichSource.KeyName(source.Id), FakeImmich.Key, TestContext.Current.CancellationToken);
        var health = await immich.CheckAsync(source, TestContext.Current.CancellationToken);
        Assert.True(health.Reachable);
        Assert.Equal(["asset.download"], health.Missing);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => immich.OpenAsync(source, "j000", TestContext.Current.CancellationToken));

        // A wrong key is refused, a missing one says so, and a server of the 1.x line is accepted with a note.
        await secrets.WriteAsync(ImmichSource.KeyName(source.Id), "not-the-key", TestContext.Current.CancellationToken);
        Assert.False((await immich.CheckAsync(source, TestContext.Current.CancellationToken)).Reachable);
        await secrets.DeleteAsync(ImmichSource.KeyName(source.Id), TestContext.Current.CancellationToken);
        Assert.Equal(["Immich.NoKey"], (await immich.CheckAsync(source, TestContext.Current.CancellationToken)).Notes);
        var older = new ImmichSource(secrets, new FakeImmich { Version = "1.120.0", Rights = ["all"] });
        await secrets.WriteAsync(ImmichSource.KeyName(source.Id), FakeImmich.Key, TestContext.Current.CancellationToken);
        var old = await older.CheckAsync(source, TestContext.Current.CancellationToken);
        Assert.True(old.Reachable);
        Assert.Contains("Immich.OlderServer", old.Notes);
        Assert.Contains("Immich.RightsUnknown", old.Notes);
    }

    [Fact]
    public async Task TheKeyNeverAppearsInTheProjectTheCacheOrAnyFileJourfinWrites()
    {
        using var temp = new TempFolder();
        var fake = new FakeImmich();
        var secrets = new MemorySecrets();
        var immich = new ImmichSource(secrets, fake);
        var file = temp.File("Spring in Japan.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Spring in Japan", StorageMode.Linked, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 4, 20, 18, 0)))).Value!;
        var source = Server(IdOf<MediaSource>(0x8002).Value);
        await secrets.WriteAsync(ImmichSource.KeyName(source.Id), FakeImmich.Key, TestContext.Current.CancellationToken);
        workspace.OpenFromServer = (s, r, ct) => immich.OpenAsync(s, r, ct)!;
        using (workspace)
        {
            Assert.True(workspace.Execute(new AddSource(source)).Succeeded);
            using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
            var listed = await SourceCatalog.ScanAsync(source, immich, cache, null, TestContext.Current.CancellationToken, new SourceQuery(["a-hamburg"]));
            await ServerImport.ImportAsync(new MediaImport(workspace, cache), immich, source, [.. listed.Take(3)], Path.Combine(temp.Path, "cache", "downloads"), cancellation: TestContext.Current.CancellationToken);
            // Linked: the original stays on the server and comes back when needed.
            var item = workspace.Document.Library[0];
            Assert.Equal(StoredForm.None, item.Stored);
            await using (var original = await workspace.OpenOriginalAsync(item, TestContext.Current.CancellationToken)) Assert.NotNull(original);
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
        }
        foreach (var path in Directory.EnumerateFiles(temp.Path, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(FakeImmich.Key, Encoding.Latin1.GetString(File.ReadAllBytes(path)), StringComparison.Ordinal);
        }
        foreach (var (name, bytes) in FormatSupport.Entries(file))
        {
            Assert.DoesNotContain(FakeImmich.Key, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        }
        Assert.Contains("photos.example.org", Encoding.UTF8.GetString(FormatSupport.Entries(file)["document/project.yaml"]), StringComparison.Ordinal);
    }
}
