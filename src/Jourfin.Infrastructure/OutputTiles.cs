using System.Collections.Concurrent;
using System.Text.Json;
using Jourfin.Application;
using Jourfin.Application.Outputs;
using Jourfin.Core.Abstractions;
using Jourfin.Geo;

namespace Jourfin.Infrastructure;

/// <summary>
/// Vector tiles for street maps in outputs (T10): OpenFreeMap's, cached in the local app data (never in the project),
/// fetched only after the person turned online maps for outputs on, with Jourfin's User-Agent, two requests at a time and
/// only the tiles of the maps on the pages. OpenFreeMap names its current tile set in a TileJSON document; that is read
/// first, once per session.
/// </summary>
public sealed class OutputTiles : IOutputTiles
{
    private const int MemoryTiles = 256;
    private readonly string folder;
    private readonly IValueStore settings;
    private readonly MapTileProvider provider;
    private readonly HttpClient http;
    private readonly ConcurrentDictionary<(int, int, int), VectorTile?> memory = new();
    private string? template;

    /// <summary>A tile store.</summary>
    /// <param name="root">The local app data folder.</param>
    /// <param name="settings">The settings, for the switch.</param>
    /// <param name="provider">The tile server.</param>
    /// <param name="http">The HTTP client; tests pass one that records or refuses every request.</param>
    public OutputTiles(string root, IValueStore settings, MapTileProvider provider, HttpClient http)
    {
        folder = Path.Combine(root, "cache", "vector-tiles", provider.Id);
        (this.settings, this.provider, this.http) = (settings, provider, http);
    }

    /// <inheritdoc />
    public bool Allowed => settings.Get(IOutputTiles.EnabledKey) == "true";

    /// <inheritdoc />
    public string Host => Uri.TryCreate(provider.UrlTemplate.Replace("{z}", "0", StringComparison.Ordinal).Replace("{x}", "0", StringComparison.Ordinal).Replace("{y}", "0", StringComparison.Ordinal), UriKind.Absolute, out var uri) ? uri.Host : provider.UrlTemplate;

    /// <inheritdoc />
    public int MaxZoom => provider.MaxZoom;

    /// <summary>Bytes the cache uses.</summary>
    public long CacheBytes => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;

    /// <summary>Removes every cached tile.</summary>
    public void Clear()
    {
        memory.Clear();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private string PathOf(int zoom, int x, int y) => Path.Combine(folder, zoom.ToString(System.Globalization.CultureInfo.InvariantCulture), x.ToString(System.Globalization.CultureInfo.InvariantCulture), y.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".pbf");

    /// <inheritdoc />
    public bool Has(int zoom, int x, int y) => File.Exists(PathOf(zoom, x, y));

    /// <inheritdoc />
    public VectorTile? Tile(int zoom, int x, int y)
    {
        if (memory.TryGetValue((zoom, x, y), out var known) && known is not null) return known;
        var path = PathOf(zoom, x, y);
        if (!File.Exists(path)) return null;
        VectorTile tile;
        try
        {
            tile = VectorTile.Read(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            return null;
        }
        if (memory.Count >= MemoryTiles) memory.Clear();
        memory[(zoom, x, y)] = tile;
        return tile;
    }

    /// <inheritdoc />
    public async Task<int> FetchAsync(IReadOnlyCollection<(int Zoom, int X, int Y)> tiles, IProgress<int>? progress = null, CancellationToken cancellation = default)
    {
        if (!Allowed) throw new InvalidOperationException("Online maps for outputs are off; nothing is sent.");
        var missing = tiles.Distinct().Where(t => !Has(t.Zoom, t.X, t.Y)).ToList();
        if (missing.Count == 0) return 0;
        var address = await TemplateAsync(cancellation);
        if (address is null) return missing.Count;
        var failed = 0;
        var done = 0;
        await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancellation }, async (t, ct) =>
        {
            var url = address.Replace("{z}", t.Zoom.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{x}", t.X.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{y}", t.Y.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                OnlineIdentity.Apply(request);
                using var response = await http.SendAsync(request, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.NoContent || response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    // An empty tile (open sea): kept as one with no layers.
                    await Save(t, [], ct);
                }
                else if (response.IsSuccessStatusCode)
                {
                    await Save(t, await response.Content.ReadAsByteArrayAsync(ct), ct);
                }
                else Interlocked.Increment(ref failed);
            }
            catch (HttpRequestException)
            {
                Interlocked.Increment(ref failed);
            }
            progress?.Report(Interlocked.Increment(ref done));
        });
        return failed;
    }

    private async Task Save((int Zoom, int X, int Y) t, byte[] bytes, CancellationToken cancellation)
    {
        var path = PathOf(t.Zoom, t.X, t.Y);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        await File.WriteAllBytesAsync(part, bytes, cancellation);
        File.Move(part, path, overwrite: true);
        memory.TryRemove((t.Zoom, t.X, t.Y), out _);
    }

    /// <summary>The tile address: the provider's when it has the placeholders, else the first of its TileJSON's tiles.</summary>
    private async Task<string?> TemplateAsync(CancellationToken cancellation)
    {
        if (template is not null) return template;
        if (provider.UrlTemplate.Contains("{z}", StringComparison.Ordinal)) return template = provider.UrlTemplate;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, provider.UrlTemplate);
            OnlineIdentity.Apply(request);
            using var response = await http.SendAsync(request, cancellation);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
            var first = json.RootElement.GetProperty("tiles")[0].GetString();
            return template = first is not null && first.StartsWith("https://", StringComparison.Ordinal) && first.Contains("{z}", StringComparison.Ordinal) ? first : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            return null;
        }
    }
}
