using System.Net;
using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using Jourfin.Format.Documents;
using Jourfin.Format.Yaml;
using Jourfin.Geo;
using Jourfin.Infrastructure;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using NodaTime;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Geo;

/// <summary>Street maps in outputs (T10): nothing is asked of a server without the switch, and with it only the maps' tiles.</summary>
public sealed class OutputMapTests
{
    private const string TileJson = "https://tiles.openfreemap.org/planet";

    /// <summary>A server that answers the TileJSON and every tile, and remembers what it was asked.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request);
            var url = request.RequestUri!.ToString();
            if (url == TileJson)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"tiles\":[\"https://tiles.openfreemap.org/planet/20270101_001001_pt/{z}/{x}/{y}.pbf\"]}") });
            }
            var tile = new VectorTileWriter().Add("water", VectorGeometry.Polygon, new() { ["class"] = "lake" }, [(0, 0), (4096, 0), (4096, 2048), (0, 0)]).ToBytes();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tile) });
        }
    }

    private sealed class Values : Jourfin.Application.IValueStore
    {
        private readonly Dictionary<string, string> values = [];

        public string? Get(string key) => values.GetValueOrDefault(key);

        public void Set(string key, string? value)
        {
            if (value is null) values.Remove(key);
            else values[key] = value;
        }
    }

    [Fact]
    public async Task AStreetMapAsksNothingWithoutTheSwitchAndWithItOnlyTheTilesOfItsArea()
    {
        using var temp = new TempFolder();
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Nikko.jourfin"), "Nikko", StorageMode.Portable, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 4, 20, 18, 0)))).Value!;
        using var _ = workspace;
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        var book = new Production { Id = Id<Production>.New(), Kind = ProductionKind.PhotoBook, Title = "Nikko", Unit = PageUnit.Millimetres, PageSize = new Size(200, 150) };
        // Around Kegon Falls and Lake Chuzenji.
        var map = new MapElement { Id = Id<Element>.New(), Frame = new Rect(10, 10, 180, 130), Style = "jourfin.maps.street", Region = new MapRegion(false, 0, new Jourfin.Core.Model.GeoBounds(36.72, 139.46, 36.76, 139.52)) };
        Assert.True(workspace.Execute(new AddProduction(book)).Succeeded);
        Assert.True(workspace.Execute(new AddPage(book.Id, new Page { Id = Id<Page>.New(), Elements = [map] })).Succeeded);
        var server = new FakeServer();
        var settings = new Values();
        var tiles = new OutputTiles(temp.Path, settings, BuiltInTemplates.TileProviderById("openfreemap")!, new HttpClient(server));
        using var exports = new Exports(workspace, cache, null, TemplateCatalog.BuiltIn, tiles);

        // Off: the export warns that it prints without streets, and nothing is sent.
        Assert.Contains(exports.Prepare(book.Id, new OutputOptions()), d => d.Code == "map.tiles-missing" && d.Subject == map.Id.Value);
        var first = await exports.ExportAsync(book.Id, new OutputOptions(), temp.File("off.pdf"), cancellation: TestContext.Current.CancellationToken);
        Assert.NotNull(first.Value);
        Assert.Empty(server.Requests);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tiles.FetchAsync([(12, 3635, 1607)], cancellation: TestContext.Current.CancellationToken));
        Assert.Empty(server.Requests);

        // On: the export says what it will fetch and from where, then asks for the tile set and exactly the map's tiles.
        settings.Set(IOutputTiles.EnabledKey, "true");
        var needed = exports.StreetTiles(workspace.Document.Productions[0]).Single().Tiles;
        Assert.Contains(exports.Prepare(book.Id, new OutputOptions()), d => d.Code == "map.tiles-to-fetch" && d.Arguments[0] == needed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) && d.Arguments[1] == "tiles.openfreemap.org");
        var second = await exports.ExportAsync(book.Id, new OutputOptions(), temp.File("on.pdf"), cancellation: TestContext.Current.CancellationToken);
        Assert.NotNull(second.Value);
        Assert.Equal(TileJson, server.Requests[0].RequestUri!.ToString());
        var asked = server.Requests.Skip(1).Select(r => r.RequestUri!.AbsolutePath.Split('/')[^3..]).Select(p => (int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(p[2].Replace(".pbf", "", StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture))).ToHashSet();
        Assert.Equal(needed.ToHashSet(), asked);
        Assert.All(server.Requests, r => Assert.StartsWith("Jourfin/", r.Headers.UserAgent.ToString(), StringComparison.Ordinal));
        // Cached on this computer, not in the project: the next export asks nothing.
        var count = server.Requests.Count;
        Assert.DoesNotContain(exports.Prepare(book.Id, new OutputOptions()), d => d.Code.StartsWith("map.tiles", StringComparison.Ordinal));
        await exports.ExportAsync(book.Id, new OutputOptions(), temp.File("again.pdf"), cancellation: TestContext.Current.CancellationToken);
        Assert.Equal(count, server.Requests.Count);
        Assert.True(tiles.CacheBytes > 0);

        // Something over the credit in the map's bottom right is named.
        Assert.True(workspace.Execute(new AddElement(workspace.Document.Productions[0].Pages[0].Id, new ShapeElement { Id = Id<Element>.New(), Frame = new Rect(150, 132, 40, 10), Shape = "rect", Fill = "@accent" })).Succeeded);
        Assert.Contains(exports.Prepare(book.Id, new OutputOptions()), d => d.Code == "map.attribution-covered");
    }

    [Fact]
    public void ATiltedViewGoesThroughTheFileWithFieldsThisVersionDoesNotKnow()
    {
        var map = new MapElement { Id = IdOf<Element>(0x7101), Frame = new Rect(10, 10, 100, 80), Style = "jourfin.maps.outline", View = new MapPerspective(MapViewMode.Tilted, 35, 55, FitTrack: false, Lift: 2.5, Curtain: false) };
        var production = new Production { Id = IdOf<Production>(0x7100), Kind = ProductionKind.PhotoBook, Title = "Nikko", Unit = PageUnit.Millimetres, PageSize = new Size(200, 150), Pages = [new Page { Id = IdOf<Page>(0x7102), Elements = [map] }] };
        var text = YamlTree.Write(Codec.WriteProduction(production));
        Assert.Contains("mode: tilted", text, StringComparison.Ordinal);
        Assert.Empty(Schemas.Validate(new Dictionary<string, UnknownMapping> { [Layout.Production(production.Id)] = Codec.WriteProduction(production) }));
        // A later version adds keyframes; this one keeps them.
        var later = text.Replace("curtain: false", "curtain: false\n          keyframes: [{at: 0.0, bearing: 35}, {at: 1.0, bearing: 215}]", StringComparison.Ordinal);
        Assert.NotEqual(text, later);
        var read = Codec.ReadProduction(YamlTree.Parse(later), "p");
        Assert.Equal(map.View with { Extensions = read.Pages[0].Elements.OfType<MapElement>().Single().View!.Extensions }, read.Pages[0].Elements.OfType<MapElement>().Single().View);
        Assert.Contains("keyframes", YamlTree.Write(Codec.WriteProduction(read)), StringComparison.Ordinal);
    }

    [Fact]
    public void ACalendarKeepsFieldsOfItsBlockThisVersionDoesNotKnow()
    {
        var calendar = new Production
        {
            Id = IdOf<Production>(0x7200),
            Kind = ProductionKind.Calendar,
            Title = "Unser Jahr",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(210, 297),
            Calendar = new CalendarSettings(new YearMonth(2028, 1), 12, CalendarLayout.Week, IsoDayOfWeek.Monday, "de") { WeekNumbers = true },
        };
        var text = YamlTree.Write(Codec.WriteProduction(calendar));
        Assert.Contains("week_numbers: true", text, StringComparison.Ordinal);
        var later = text.Replace("week_numbers: true", "week_numbers: true\n  holidays: de-he", StringComparison.Ordinal);
        Assert.NotEqual(text, later);
        var read = Codec.ReadProduction(YamlTree.Parse(later), "p");
        Assert.True(read.Calendar!.WeekNumbers);
        Assert.Contains("holidays: de-he", YamlTree.Write(Codec.WriteProduction(read)), StringComparison.Ordinal);
    }
}
