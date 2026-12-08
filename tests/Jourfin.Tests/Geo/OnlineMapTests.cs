using System.Net;
using System.Net.Http.Headers;
using Jourfin.Core.Abstractions;
using Jourfin.Infrastructure;
using Jourfin.Rendering.Maps;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using SkiaSharp;

namespace Jourfin.Tests.Geo;

/// <summary>The editors' online map (T07): the tile client as Jourfold's, the editing style, and outputs without tiles.</summary>
public sealed class OnlineMapTests
{
    private static readonly MapTileProvider Osm = BuiltInTemplates.TileProviderById("openstreetmap")!;

    /// <summary>A server that answers with a tiny PNG and the headers a test gives, counting requests and their overlap.</summary>
    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage>? answer = null) : HttpMessageHandler
    {
        private int running;
        public List<HttpRequestMessage> Requests { get; } = [];
        public int MostAtOnce { get; private set; }
        public bool Down { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request);
                MostAtOnce = Math.Max(MostAtOnce, ++running);
            }
            try
            {
                await Task.Delay(20, cancellationToken);
                if (Down) throw new HttpRequestException("unreachable");
                return answer?.Invoke(request) ?? Tile(TimeSpan.FromDays(1));
            }
            finally
            {
                lock (Requests) running--;
            }
        }
    }

    private static HttpResponseMessage Tile(TimeSpan maxAge, string? etag = "\"t1\"", int staleIfError = 0)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) };
        response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = maxAge };
        if (staleIfError > 0) response.Headers.CacheControl.Extensions.Add(new NameValueHeaderValue("stale-if-error", staleIfError.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (etag is not null) response.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        return response;
    }

    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public void TheProvidersAreTemplatesAndOnlyTheEditorsUseOpenStreetMap()
    {
        Assert.Equal((TileKind.Raster, true, false, false, 19), (Osm.Kind, Osm.ForEditors, Osm.ForOutputs, Osm.Printable, Osm.MaxZoom));
        Assert.Equal("https://tile.openstreetmap.org/{z}/{x}/{y}.png", Osm.UrlTemplate);
        var openFreeMap = BuiltInTemplates.TileProviderById("openfreemap")!;
        Assert.Equal((TileKind.Vector, false, true), (openFreeMap.Kind, openFreeMap.ForEditors, openFreeMap.ForOutputs));
        var editing = BuiltInTemplates.MapStyle("jourfin.maps.editing")!;
        Assert.Equal(("openstreetmap", false, false), (editing.Tiles, editing.ForOutputs, editing.Offline));
        // The street style is the only online one in outputs, and it draws OpenFreeMap's vector tiles, never OpenStreetMap's.
        var street = BuiltInTemplates.MapStyle("jourfin.maps.street")!;
        Assert.Equal(("openfreemap", true, false), (street.Tiles, street.ForOutputs, street.Offline));
        Assert.NotEmpty(street.Vector);
        Assert.All(BuiltInTemplates.MapStyles.Where(s => s.Id != editing.Id && s.Id != street.Id), s => Assert.True(s.ForOutputs && s.Tiles is null));
    }

    [Fact]
    public async Task TilesAreRequestedFromTheServerWithTheUserAgentAndAtMostTwoAtOnce()
    {
        using var temp = new TempFolder();
        var server = new Server();
        using var http = new HttpClient(server);
        var tiles = new MapTiles(temp.Path, http, Osm, new SemaphoreSlim(2, 2));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => tiles.GetAsync(12, 3600 + i, 1600, ct: TestContext.Current.CancellationToken)));
        Assert.Equal(8, server.Requests.Count);
        Assert.True(server.MostAtOnce <= 2, $"{server.MostAtOnce} at once");
        Assert.All(server.Requests, r => Assert.Equal("tile.openstreetmap.org", r.RequestUri!.Host));
        Assert.All(server.Requests, r => Assert.StartsWith("Jourfin/", r.Headers.UserAgent.ToString(), StringComparison.Ordinal));
        Assert.Contains("github.com/travelrepo-org/jourfin", server.Requests[0].Headers.UserAgent.ToString(), StringComparison.Ordinal);

        // Fresh tiles come from the cache; a tile that scrolled away is not requested.
        var (_, skipped) = await tiles.GetAsync(12, 3700, 1600, () => false, TestContext.Current.CancellationToken);
        Assert.True(skipped);
        await tiles.GetAsync(12, 3600, 1600, ct: TestContext.Current.CancellationToken);
        Assert.Equal(8, server.Requests.Count);
    }

    [Fact]
    public async Task ExpiredTilesAreRenewedConditionallyAndShownOfflineOnlyWithinStaleIfError()
    {
        using var temp = new TempFolder();
        var answers = new Queue<HttpResponseMessage>([Tile(TimeSpan.Zero, staleIfError: 3600), new HttpResponseMessage(HttpStatusCode.NotModified)]);
        var server = new Server(_ => answers.Dequeue());
        using var http = new HttpClient(server);
        var tiles = new MapTiles(temp.Path, http, Osm, new SemaphoreSlim(2, 2));
        Assert.NotNull((await tiles.GetAsync(14, 14550, 6450, ct: TestContext.Current.CancellationToken)).Bytes);
        Assert.NotNull((await tiles.GetAsync(14, 14550, 6450, ct: TestContext.Current.CancellationToken)).Bytes);
        Assert.Equal("\"t1\"", server.Requests[1].Headers.IfNoneMatch.Single().ToString());

        // Down: within stale-if-error the cached tile is shown.
        server.Down = true;
        Assert.NotNull((await tiles.GetAsync(14, 14550, 6450, ct: TestContext.Current.CancellationToken)).Bytes);
        // A tile without stale-if-error is not shown once it has expired.
        var other = new MapTiles(temp.Path, new HttpClient(new Server(_ => Tile(TimeSpan.Zero))), Osm with { UrlTemplate = "https://tiles.example.org/{z}/{x}/{y}.png" }, new SemaphoreSlim(2, 2));
        Assert.NotNull((await other.GetAsync(14, 1, 1, ct: TestContext.Current.CancellationToken)).Bytes);
        var down = new MapTiles(temp.Path, new HttpClient(new Server { Down = true }), Osm with { UrlTemplate = "https://tiles.example.org/{z}/{x}/{y}.png" }, new SemaphoreSlim(2, 2));
        Assert.Null((await down.GetAsync(14, 1, 1, ct: TestContext.Current.CancellationToken)).Bytes);
    }

    [Fact]
    public async Task TheCacheStaysUnderItsCapAndCanBeCleared()
    {
        using var temp = new TempFolder();
        using var http = new HttpClient(new Server());
        var tiles = new MapTiles(temp.Path, http, Osm, new SemaphoreSlim(2, 2));
        for (var i = 0; i < 20; i++) await tiles.GetAsync(10, i, 400, ct: TestContext.Current.CancellationToken);
        var size = MapTiles.CacheSize(temp.Path);
        Assert.True(size > 0);
        MapTiles.Prune(temp.Path, size / 2);
        Assert.True(MapTiles.CacheSize(temp.Path) <= size / 2);
        MapTiles.ClearCache(temp.Path);
        Assert.Equal(0, MapTiles.CacheSize(temp.Path));
    }

    [Fact]
    public void AServerFromSettingsIsUsedOnlyWhenItIsAValidHttpsAddress()
    {
        var store = new MemoryStore();
        Assert.Equal(Osm, EditorMap.Provider(store, Osm));
        store.Set(EditorMap.ServerKey, "https://tiles.example.org/osm/{z}/{x}/{y}.png");
        Assert.Equal("tiles.example.org", EditorMap.Host(EditorMap.Provider(store, Osm)));
        store.Set(EditorMap.ServerKey, "http://tiles.example.org/{z}/{x}/{y}.png");
        Assert.Equal(Osm, EditorMap.Provider(store, Osm));
        Assert.False(EditorMap.Enabled(store));
    }

    /// <summary>A source that has every tile, painted red, and counts what was asked.</summary>
    private sealed class RedTiles : IMapTileSource
    {
        private readonly SKImage image;

        public RedTiles()
        {
            using var bitmap = new SKBitmap(256, 256);
            bitmap.Erase(SKColors.Red);
            image = SKImage.FromBitmap(bitmap);
        }

        public int Asked { get; private set; }

        public string Attribution => "© OpenStreetMap contributors";

        public int MaxZoom => 19;

        public SKImage? Tile(int zoom, int x, int y)
        {
            Asked++;
            return image;
        }
    }

    [Fact]
    public void TheEditingStyleDrawsTilesUnderItsOverlaysAndWithoutASourceNoTileAtAll()
    {
        var style = BuiltInTemplates.MapStyle("jourfin.maps.editing")!;
        var theme = BuiltInTemplates.Theme("jourfin.themes.calm")!;
        var camera = new MapCamera(new Jourfin.Geo.GeoPoint(34.6851, 135.8430), 14);
        var source = new RedTiles();
        using var online = MapRenderer.Render(new MapScene(camera, 320, 200, style, theme) { Tiles = source });
        Assert.True(source.Asked > 0);
        Assert.Equal(SKColors.Red, online.GetPixel(100, 60));

        // Outputs never pass a source: the style then shows no tiles, only its background.
        using var output = MapRenderer.Render(new MapScene(camera, 320, 200, style, theme));
        Assert.NotEqual(SKColors.Red, output.GetPixel(100, 60));
    }

    [Fact]
    public void APagesMapCannotUseTheEditorsOnlineStyle()
    {
        var project = new Jourfin.Core.Commands.CreateProject(new Jourfin.Core.Id<Jourfin.Core.Model.Project>(new Guid("0195f36c-4d2c-7000-8000-0000000b0001")), "Spring in Japan", Jourfin.Core.Model.StorageMode.Portable,
            NodaTime.Instant.FromUtc(2027, 4, 20, 18, 0), "Jourfin 0.2.0", new Jourfin.Core.Id<Jourfin.Core.Model.MediaSource>(new Guid("0195f36c-4d2c-7000-8000-0000000b0002"))).Apply(Jourfin.Core.Commands.CreateProject.Blank).Document;
        var production = Jourfin.Desktop.Outputs.Create("photobook", "Spring in Japan");
        project = new Jourfin.Core.Commands.AddProduction(production).Apply(project).Document;
        var page = new Jourfin.Core.Model.Page { Id = new Jourfin.Core.Id<Jourfin.Core.Model.Page>(new Guid("0195f36c-4d2c-7000-8000-0000000b0003")), Template = "jourfin.pages.map" };
        project = new Jourfin.Core.Commands.AddPage(production.Id, page).Apply(project).Document;
        Jourfin.Core.Model.MapElement Map(string style) => new() { Id = new Jourfin.Core.Id<Jourfin.Core.Model.Element>(Guid.CreateVersion7()), Style = style, Frame = new Jourfin.Core.Rect(10, 10, 100, 80) };
        var refused = new Jourfin.Core.Commands.AddElement(page.Id, Map("jourfin.maps.editing")).Validate(project);
        Assert.Equal(Jourfin.Core.DiagnosticCodes.EditorOnlyStyle, Assert.Single(refused).Code);
        Assert.Empty(new Jourfin.Core.Commands.AddElement(page.Id, Map("jourfin.maps.outline")).Validate(project));
    }

    private sealed class MemoryStore : Jourfin.Application.IValueStore
    {
        private readonly Dictionary<string, string> values = [];

        public string? Get(string key) => values.GetValueOrDefault(key);

        public void Set(string key, string? value)
        {
            if (value is null) values.Remove(key);
            else values[key] = value;
        }
    }
}
