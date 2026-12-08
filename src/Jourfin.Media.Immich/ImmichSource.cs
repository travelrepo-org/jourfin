using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using NodaTime;
using NodaTime.Text;

namespace Jourfin.Media.Immich;

/// <summary>
/// An Immich server as a media source (MEDIA_SOURCES.md §3, OPEN_QUESTIONS #50): read-only, with the API key from the
/// operating system's secret store and sent only in the <c>x-api-key</c> header. Albums and time ranges are asked of
/// the server; place is filtered on this computer, so no location goes to the server. Nothing is ever written to it.
/// Against the Immich 2.x REST API (<see cref="PinnedMajor"/>); an older server is accepted with a note.
/// </summary>
/// <param name="secrets">Where the key is kept.</param>
/// <param name="handler">The HTTP handler, a fake in tests; null for the system's.</param>
public sealed class ImmichSource(ISecretStore secrets, HttpMessageHandler? handler = null) : IServerSource
{
    /// <summary>The major API version Jourfin is built against.</summary>
    public const int PinnedMajor = 2;

    /// <summary>The rights a key needs, by Immich's names: reading assets, viewing thumbnails, downloading originals, reading albums.</summary>
    public static readonly IReadOnlyList<string> Rights = ["asset.read", "asset.view", "asset.download", "album.read"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }, disposeHandler: handler is null) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>The secret store's name of a source's key.</summary>
    /// <param name="source">The source.</param>
    public static string KeyName(Id<MediaSource> source) => "immich/" + source.Value.ToString("D");

    /// <inheritdoc />
    public SourceKind Kind => SourceKind.Immich;

    /// <inheritdoc />
    public SourceCapabilities Capabilities => SourceCapabilities.Albums | SourceCapabilities.TimeSearch | SourceCapabilities.Thumbnails;

    private async Task<HttpRequestMessage> Request(MediaSource source, HttpMethod method, string path, CancellationToken cancellation)
    {
        var server = source.Server ?? throw new InvalidOperationException("The Immich source has no server address.");
        var key = await secrets.ReadAsync(KeyName(source.Id), cancellation) ?? throw new UnauthorizedAccessException("No key for this Immich server.");
        var request = new HttpRequestMessage(method, new Uri(new Uri(server.TrimEnd('/') + "/"), "api/" + path));
        request.Headers.Add("x-api-key", key);
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    private async Task<T> Get<T>(MediaSource source, string path, CancellationToken cancellation)
    {
        using var request = await Request(source, HttpMethod.Get, path, cancellation);
        using var response = await http.SendAsync(request, cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Json, cancellation))!;
    }

    /// <inheritdoc />
    public async Task<SourceHealth> CheckAsync(MediaSource source, CancellationToken cancellation)
    {
        var notes = new List<string>();
        string? version = null;
        try
        {
            var v = await Get<ServerVersion>(source, "server/version", cancellation);
            version = $"{v.Major}.{v.Minor}.{v.Patch}";
            if (v.Major < PinnedMajor) notes.Add("Immich.OlderServer");
            else if (v.Major > PinnedMajor) notes.Add("Immich.NewerServer");
            using var me = await Request(source, HttpMethod.Get, "users/me", cancellation);
            using var answer = await http.SendAsync(me, cancellation);
            if (answer.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                // A scoped key may not read users; the key's own record says what it may do.
                if (!await KeyKnown(source, cancellation)) return new SourceHealth(false, version, [], ["Immich.KeyRefused"]);
            }
            var missing = new List<string>();
            using var key = await Request(source, HttpMethod.Get, "api-keys/me", cancellation);
            using var keyAnswer = await http.SendAsync(key, cancellation);
            if (keyAnswer.IsSuccessStatusCode && await keyAnswer.Content.ReadFromJsonAsync<ApiKey>(Json, cancellation) is { } k)
            {
                if (!k.Permissions.Contains("all")) missing.AddRange(Rights.Where(r => !k.Permissions.Contains(r)));
                else notes.Add("Immich.AllRights");
            }
            else notes.Add("Immich.RightsUnknown");
            return new SourceHealth(true, version, missing.ToValueList(), notes.ToValueList());
        }
        catch (HttpRequestException e)
        {
            return new SourceHealth(false, version, [], [e.StatusCode is HttpStatusCode.Unauthorized ? "Immich.KeyRefused" : "Immich.Unreachable"]);
        }
        catch (Exception e) when (e is UnauthorizedAccessException)
        {
            return new SourceHealth(false, version, [], ["Immich.NoKey"]);
        }
        catch (Exception e) when (e is TaskCanceledException or JsonException or UriFormatException or InvalidOperationException)
        {
            if (cancellation.IsCancellationRequested) throw;
            return new SourceHealth(false, version, [], ["Immich.Unreachable"]);
        }
    }

    private async Task<bool> KeyKnown(MediaSource source, CancellationToken cancellation)
    {
        using var request = await Request(source, HttpMethod.Get, "api-keys/me", cancellation);
        using var response = await http.SendAsync(request, cancellation);
        return response.IsSuccessStatusCode;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SourceAlbum>> AlbumsAsync(MediaSource source, CancellationToken cancellation) =>
        [.. (await Get<List<Album>>(source, "albums", cancellation)).Select(a => new SourceAlbum(a.Id, a.AlbumName, a.AssetCount)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <inheritdoc />
    public IAsyncEnumerable<SourceEntry> ListAsync(MediaSource source, CancellationToken cancellation) => ListAsync(source, SourceQuery.All, cancellation);

    /// <inheritdoc />
    public async IAsyncEnumerable<SourceEntry> ListAsync(MediaSource source, SourceQuery query, [EnumeratorCancellation] CancellationToken cancellation)
    {
        var albums = query.Albums.Count == 0 ? [null] : query.Albums.Select(a => (string?)a).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var album in albums)
        {
            for (var page = 1; page > 0;)
            {
                var body = new Dictionary<string, object?>
                {
                    ["page"] = page,
                    ["size"] = 250,
                    ["withExif"] = true,
                    ["takenAfter"] = query.From is { } f ? InstantPattern.ExtendedIso.Format(f) : null,
                    ["takenBefore"] = query.To is { } t ? InstantPattern.ExtendedIso.Format(t) : null,
                    ["albumIds"] = album is null ? null : new[] { album },
                };
                using var request = await Request(source, HttpMethod.Post, "search/metadata", cancellation);
                request.Content = JsonContent.Create(body.Where(p => p.Value is not null).ToDictionary(), options: Json);
                using var response = await http.SendAsync(request, cancellation);
                response.EnsureSuccessStatusCode();
                var result = (await response.Content.ReadFromJsonAsync<SearchResult>(Json, cancellation))!;
                foreach (var asset in result.Assets.Items.Where(a => !a.IsTrashed))
                {
                    if (seen.Add(asset.Id)) yield return Entry(asset);
                }
                page = int.TryParse(result.Assets.NextPage, NumberStyles.None, CultureInfo.InvariantCulture, out var next) ? next : 0;
            }
        }
    }

    /// <summary>An asset as an entry: its EXIF as the server reports it.</summary>
    internal static SourceEntry Entry(Asset a)
    {
        var x = a.ExifInfo;
        Instant? taken = x?.DateTimeOriginal is { } original ? Instant.FromDateTimeOffset(original) : a.FileCreatedAt is { } created ? Instant.FromDateTimeOffset(created) : null;
        // Immich keeps the local time as if it were UTC.
        LocalDateTime? wall = a.LocalDateTime is { } local ? LocalDateTime.FromDateTime(local.UtcDateTime) : null;
        var camera = string.Join(" ", new[] { x?.Make, x?.Model }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var place = string.Join(", ", new[] { x?.City, x?.Country }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var mediaType = a.OriginalMimeType ?? (a.Type == "VIDEO" ? "video/mp4" : "image/jpeg");
        var details = new SourceDetails(taken, wall, x?.Latitude, x?.Longitude, camera.Length == 0 ? null : camera, x?.ExifImageWidth ?? 0, x?.ExifImageHeight ?? 0,
            string.Equals(x?.ProjectionType, "EQUIRECTANGULAR", StringComparison.OrdinalIgnoreCase), place.Length == 0 ? null : place, a.LivePhotoVideoId,
            x?.Rating is { } r ? Math.Clamp(r, 0, 5) : 0, a.IsFavorite);
        return new SourceEntry(a.Id, a.OriginalFileName, mediaType, x?.FileSizeInByte ?? 0, a.FileModifiedAt is { } m ? Instant.FromDateTimeOffset(m) : null, details);
    }

    /// <inheritdoc />
    public async Task<byte[]?> ThumbnailAsync(MediaSource source, string sourceRef, CancellationToken cancellation)
    {
        using var request = await Request(source, HttpMethod.Get, $"assets/{Uri.EscapeDataString(sourceRef)}/thumbnail?size=thumbnail", cancellation);
        request.Headers.Accept.Clear();
        using var response = await http.SendAsync(request, cancellation);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(cancellation) : null;
    }

    /// <inheritdoc />
    public async Task<Stream> OpenAsync(MediaSource source, string sourceRef, CancellationToken cancellation)
    {
        using var request = await Request(source, HttpMethod.Get, $"assets/{Uri.EscapeDataString(sourceRef)}/original", cancellation);
        request.Headers.Accept.Clear();
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            response.Dispose();
            throw new UnauthorizedAccessException("The key may not download originals (asset.download).");
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStreamAsync(cancellation);
    }

    // ---- the API's shapes, as far as Jourfin reads them ----

    internal sealed record ServerVersion(int Major, int Minor, int Patch);

    internal sealed record ApiKey(string Name, List<string> Permissions);

    internal sealed record Album(string Id, string AlbumName, int AssetCount);

    internal sealed record SearchResult(SearchPage Assets);

    internal sealed record SearchPage(List<Asset> Items, string? NextPage);

    internal sealed record Asset(
        string Id, string Type, string OriginalFileName, string? OriginalMimeType, DateTimeOffset? FileCreatedAt, DateTimeOffset? FileModifiedAt,
        DateTimeOffset? LocalDateTime, Exif? ExifInfo, string? LivePhotoVideoId, bool IsTrashed, bool IsFavorite = false);

    internal sealed record Exif(
        DateTimeOffset? DateTimeOriginal, string? TimeZone, double? Latitude, double? Longitude, string? Make, string? Model,
        int? ExifImageWidth, int? ExifImageHeight, long? FileSizeInByte, string? ProjectionType, string? City, string? State, string? Country, int? Rating = null);
}
