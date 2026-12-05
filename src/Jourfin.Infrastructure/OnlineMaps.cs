using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jourfin.Application;
using Jourfin.Core.Abstractions;

namespace Jourfin.Infrastructure;

/// <summary>
/// The editors' online map (T07, GEO.md §8): off until the person turns it on, and then requested from one tile
/// server, by default OpenStreetMap's, which Settings can change so Jourfin and Jourfold can move together.
/// </summary>
public static class EditorMap
{
    /// <summary>Settings key: whether the editors' online map is on.</summary>
    public const string EnabledKey = "editormap.enabled";

    /// <summary>Settings key: the tile address for the editors, when not the default.</summary>
    public const string ServerKey = "editormap.server";

    /// <summary>Whether the person turned the online map on.</summary>
    public static bool Enabled(IValueStore store) => store.Get(EnabledKey) == "true";

    /// <summary>
    /// The provider the editors use: the template's (OpenStreetMap), with the server from Settings when it is a valid
    /// HTTPS address with <c>{z}</c>, <c>{x}</c> and <c>{y}</c>.
    /// </summary>
    /// <param name="store">The settings.</param>
    /// <param name="template">The template's provider.</param>
    public static MapTileProvider Provider(IValueStore store, MapTileProvider template)
    {
        if (store.Get(ServerKey) is not { Length: > 0 } server) return template;
        var own = template with { UrlTemplate = server.Trim() };
        return own.IsValid ? own : template;
    }

    /// <summary>The host the editors' tiles come from, for what the switch says.</summary>
    public static string Host(MapTileProvider provider) =>
        Uri.TryCreate(provider.UrlTemplate.Replace("{z}", "0", StringComparison.Ordinal).Replace("{x}", "0", StringComparison.Ordinal).Replace("{y}", "0", StringComparison.Ordinal), UriKind.Absolute, out var uri) ? uri.Host : provider.UrlTemplate;
}

/// <summary>Identifies Jourfin to map servers with its version and its repository, as their usage policies ask.</summary>
public static class OnlineIdentity
{
    /// <summary>The User-Agent, such as <c>Jourfin/0.2.0 (+https://github.com/travelrepo-org/jourfin)</c>.</summary>
    public static string UserAgent { get; } = Create();

    /// <summary>Adds the User-Agent to a request.</summary>
    /// <param name="request">The request.</param>
    public static void Apply(HttpRequestMessage request) => request.Headers.UserAgent.ParseAdd(UserAgent);

    private static string Create()
    {
        var assembly = typeof(OnlineIdentity).Assembly;
        var version = (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0").Split('+')[0];
        var contact = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "RepositoryUrl")?.Value;
        return "Jourfin/" + version + (string.IsNullOrEmpty(contact) ? " (travel photo books)" : " (+" + contact + ")");
    }
}

/// <summary>
/// Raster tiles with a local disk cache, following the OpenStreetMap tile usage policy, copied from Jourfold's
/// <c>MapTiles</c> and kept in step with it: an identifying User-Agent, at most two parallel requests, only tiles that
/// are on screen, caching as long as the server's headers allow (Cache-Control max-age minus Age, or seven days when it
/// sends none), conditional requests to renew expired tiles, stale tiles only within the server's stale-if-error
/// window, and no bulk download for offline use. The cache is capped; the oldest tiles are removed first. The viewed map
/// area is the only information sent.
/// </summary>
public sealed class MapTiles
{
    /// <summary>The cache's cap.</summary>
    public const long MaxCacheBytes = 250L * 1024 * 1024;

    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(7);
    private readonly SemaphoreSlim connections;
    private readonly HttpClient http;
    private readonly string cache;

    /// <summary>A tile client for a provider, caching under the app's state folder.</summary>
    /// <param name="stateRoot">The app's local state folder.</param>
    /// <param name="http">The HTTP client.</param>
    /// <param name="provider">The tile server.</param>
    /// <param name="connections">The shared limit of parallel requests; two by default for all clients.</param>
    public MapTiles(string stateRoot, HttpClient http, IMapTileProvider provider, SemaphoreSlim? connections = null)
    {
        this.http = http;
        Provider = provider;
        this.connections = connections ?? Shared;
        // Each server gets its own folder, so switching servers never mixes their tiles.
        cache = Path.Combine(CacheRoot(stateRoot), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(provider.UrlTemplate)))[..12].ToLowerInvariant());
    }

    /// <summary>At most two requests at once, for all tile clients of the app.</summary>
    public static SemaphoreSlim Shared { get; } = new(2, 2);

    /// <summary>The tile server.</summary>
    public IMapTileProvider Provider { get; }

    /// <summary>Where the tile cache lives.</summary>
    /// <param name="stateRoot">The app's local state folder.</param>
    public static string CacheRoot(string stateRoot) => Path.Combine(stateRoot, "cache", "tiles");

    /// <param name="StaleIfError">How long after <paramref name="Expires"/> the server allows showing the tile when it cannot be reached.</param>
    private sealed record Meta(DateTimeOffset Expires, string? ETag, DateTimeOffset? LastModified, TimeSpan StaleIfError = default);

    /// <summary>
    /// The tile, or null when there is none. <paramref name="stillWanted"/> is asked just before a download; when it
    /// returns false (the person has moved on), nothing is requested and <c>Skipped</c> is true.
    /// </summary>
    public async Task<(byte[]? Bytes, bool Skipped)> GetAsync(int zoom, int x, int y, Func<bool>? stillWanted = null, CancellationToken ct = default)
    {
        var max = 1 << Math.Clamp(zoom, 0, 30);
        if (zoom < 0 || zoom > Provider.MaxZoom || y < 0 || y >= max) return (null, false);
        x = ((x % max) + max) % max;
        var file = Path.Combine(cache, zoom.ToString(CultureInfo.InvariantCulture), x.ToString(CultureInfo.InvariantCulture), y.ToString(CultureInfo.InvariantCulture) + ".png");
        var meta = ReadMeta(file);
        if (meta is not null && File.Exists(file) && meta.Expires > DateTimeOffset.UtcNow) return (await File.ReadAllBytesAsync(file, ct), false);
        await connections.WaitAsync(ct);
        try
        {
            if (stillWanted?.Invoke() == false) return (null, true);
            var url = Provider.UrlTemplate.Replace("{z}", zoom.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{x}", x.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{y}", y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            OnlineIdentity.Apply(request);
            if (File.Exists(file) && meta is not null)
            {
                if (meta.ETag is { } etag && EntityTagHeaderValue.TryParse(etag, out var tag)) request.Headers.IfNoneMatch.Add(tag);
                if (meta.LastModified is { } modified) request.Headers.IfModifiedSince = modified;
            }
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotModified && File.Exists(file))
            {
                WriteMeta(file, Renewed(response, meta));
                return (await File.ReadAllBytesAsync(file, ct), false);
            }
            if (!response.IsSuccessStatusCode) return (await StaleAsync(file, meta, ct), false);
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, bytes, ct);
            WriteMeta(file, Renewed(response, null));
            return (bytes, false);
        }
        catch (HttpRequestException)
        {
            return (await StaleAsync(file, meta, ct), false);
        }
        finally
        {
            connections.Release();
        }
    }

    // When the server cannot be reached, a tile already on this computer is shown only as long as the server's
    // stale-if-error allows; nothing is downloaded for offline use.
    private static async Task<byte[]?> StaleAsync(string file, Meta? meta, CancellationToken ct) =>
        meta is not null && File.Exists(file) && DateTimeOffset.UtcNow <= meta.Expires + meta.StaleIfError ? await File.ReadAllBytesAsync(file, ct) : null;

    private static Meta Renewed(HttpResponseMessage response, Meta? previous)
    {
        var now = DateTimeOffset.UtcNow;
        var control = response.Headers.CacheControl;
        // Freshness is max-age minus the time the response already spent in caches on the way (Age).
        var expires = control?.MaxAge is { } maxAge ? now + (maxAge - (response.Headers.Age ?? TimeSpan.Zero))
            : response.Content.Headers.Expires is { } at && at > now ? at
            : now + DefaultLifetime;
        if (control is { NoCache: true }) expires = now; // ask again (conditionally) next time
        var staleIfError = control?.Extensions.FirstOrDefault(e => e.Name == "stale-if-error")?.Value is { } seconds && int.TryParse(seconds, CultureInfo.InvariantCulture, out var s) ? TimeSpan.FromSeconds(s) : TimeSpan.Zero;
        return new(expires, response.Headers.ETag?.ToString() ?? previous?.ETag, response.Content.Headers.LastModified ?? previous?.LastModified, staleIfError);
    }

    private static Meta? ReadMeta(string file)
    {
        try
        {
            return File.Exists(file + ".json") ? JsonSerializer.Deserialize<Meta>(File.ReadAllText(file + ".json")) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private static void WriteMeta(string file, Meta meta)
    {
        try
        {
            File.WriteAllText(file + ".json", JsonSerializer.Serialize(meta));
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Bytes the tile cache uses on this computer.</summary>
    /// <param name="stateRoot">The app's local state folder.</param>
    public static long CacheSize(string stateRoot) =>
        Directory.Exists(CacheRoot(stateRoot)) ? new DirectoryInfo(CacheRoot(stateRoot)).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;

    /// <summary>Keeps the cache below <paramref name="maxBytes"/> by deleting the tiles downloaded longest ago.</summary>
    /// <param name="stateRoot">The app's local state folder.</param>
    /// <param name="maxBytes">The cap.</param>
    public static void Prune(string stateRoot, long maxBytes = MaxCacheBytes)
    {
        var root = CacheRoot(stateRoot);
        if (!Directory.Exists(root)) return;
        var tiles = new DirectoryInfo(root).EnumerateFiles("*.png", SearchOption.AllDirectories).OrderBy(f => f.LastWriteTimeUtc).ToList();
        long Size(FileInfo tile) => tile.Length + (File.Exists(tile.FullName + ".json") ? new FileInfo(tile.FullName + ".json").Length : 0);
        var total = tiles.Sum(Size);
        if (total <= maxBytes) return;
        foreach (var tile in tiles)
        {
            if (total <= maxBytes * 8 / 10) break;
            try
            {
                total -= Size(tile);
                tile.Delete();
                File.Delete(tile.FullName + ".json");
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Deletes every cached tile.</summary>
    /// <param name="stateRoot">The app's local state folder.</param>
    public static void ClearCache(string stateRoot)
    {
        var path = CacheRoot(stateRoot);
        if (Directory.Exists(path)) Directory.Delete(path, true);
    }
}
