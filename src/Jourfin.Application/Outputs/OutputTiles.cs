using Jourfin.Rendering.Maps;

namespace Jourfin.Application.Outputs;

/// <summary>
/// The tiles of street maps in outputs (T10, GEO.md §8): drawn from the local cache only, fetched only after the person
/// allowed online maps for outputs, and never stored in the project.
/// </summary>
public interface IOutputTiles : IVectorTileSource
{
    /// <summary>Settings key: whether online maps for outputs are on.</summary>
    const string EnabledKey = "outputmap.enabled";

    /// <summary>Whether the person allowed fetching tiles for outputs.</summary>
    bool Allowed { get; }

    /// <summary>The server tiles come from, for what the question and the diagnostics say.</summary>
    string Host { get; }

    /// <summary>Whether a tile is in the local cache.</summary>
    /// <param name="zoom">Zoom.</param>
    /// <param name="x">Column.</param>
    /// <param name="y">Row.</param>
    bool Has(int zoom, int x, int y);

    /// <summary>
    /// Fetches the tiles not in the cache yet, at most two at a time; refuses to send anything while not allowed.
    /// Returns how many could not be fetched.
    /// </summary>
    /// <param name="tiles">The tiles.</param>
    /// <param name="progress">Tiles done.</param>
    /// <param name="cancellation">Stops it.</param>
    Task<int> FetchAsync(IReadOnlyCollection<(int Zoom, int X, int Y)> tiles, IProgress<int>? progress = null, CancellationToken cancellation = default);
}
