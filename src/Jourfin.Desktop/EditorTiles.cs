using Jourfin.Core.Abstractions;
using Jourfin.Infrastructure;
using Jourfin.Rendering.Maps;
using SkiaSharp;

namespace Jourfin.Desktop;

/// <summary>
/// The editors' online tiles for a map view (T07): what is at hand is drawn at once; what is missing is fetched through
/// <see cref="MapTiles"/>, only while it is still on screen, and announced when it arrives. Exists only after the person
/// turned the online map on.
/// </summary>
public sealed class EditorTiles : IMapTileSource, INotifyTiles, IDisposable
{
    private const int MemoryTiles = 384;
    private static readonly TimeSpan Wanted = TimeSpan.FromSeconds(2);
    private readonly MapTiles client;
    private readonly string stateRoot;
    private readonly Dictionary<(int, int, int), SKImage> images = [];
    private readonly LinkedList<(int, int, int)> order = new();
    private readonly Dictionary<(int, int, int), DateTime> asked = [];
    private readonly HashSet<(int, int, int)> loading = [];
    private readonly CancellationTokenSource stop = new();
    private readonly Lock gate = new();
    private int downloads;

    /// <summary>Tiles from a provider, through an HTTP client, cached under the app's state folder.</summary>
    public EditorTiles(string stateRoot, HttpClient http, MapTileProvider provider)
    {
        this.stateRoot = stateRoot;
        client = new MapTiles(stateRoot, http, provider);
        Provider = provider;
    }

    /// <summary>The tile server.</summary>
    public MapTileProvider Provider { get; }

    /// <inheritdoc />
    public event EventHandler? Arrived;

    /// <inheritdoc />
    public string Attribution => Provider.Attribution;

    /// <inheritdoc />
    public int MaxZoom => Provider.MaxZoom;

    /// <inheritdoc />
    public SKImage? Tile(int zoom, int x, int y)
    {
        var key = (zoom, x, y);
        lock (gate)
        {
            asked[key] = DateTime.UtcNow;
            if (images.TryGetValue(key, out var image)) return image;
            if (!loading.Add(key)) return null;
        }
        _ = LoadAsync(key);
        return null;
    }

    private async Task LoadAsync((int Z, int X, int Y) key)
    {
        try
        {
            var (bytes, _) = await client.GetAsync(key.Z, key.X, key.Y, StillWanted, stop.Token);
            if (bytes is null || SKImage.FromEncodedData(bytes) is not { } image) return;
            lock (gate)
            {
                images[key] = image;
                order.AddLast(key);
                while (order.Count > MemoryTiles)
                {
                    var oldest = order.First!.Value;
                    order.RemoveFirst();
                    if (images.Remove(oldest, out var gone)) gone.Dispose();
                }
            }
            if (Interlocked.Increment(ref downloads) % 64 == 0) MapTiles.Prune(stateRoot);
            Arrived?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            // A tile that cannot be fetched stays missing; the view keeps the coarser one.
        }
        finally
        {
            lock (gate) loading.Remove(key);
        }

        bool StillWanted()
        {
            lock (gate) return asked.TryGetValue(key, out var at) && DateTime.UtcNow - at < Wanted;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        stop.Cancel();
        lock (gate)
        {
            foreach (var image in images.Values) image.Dispose();
            images.Clear();
        }
    }
}
