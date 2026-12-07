using SkiaSharp;

namespace Jourfin.Rendering.Maps;

/// <summary>
/// Raster tiles for an online style (GEO.md §8): what the editors draw under their overlays. A source answers from what
/// it has; a tile it does not have yet it may fetch in the background and announce. Outputs never get one, so an output
/// never contains online tiles.
/// </summary>
public interface IMapTileSource
{
    /// <summary>The credit the server requires; drawn on every map that shows its tiles.</summary>
    string Attribution { get; }

    /// <summary>The highest zoom the server offers.</summary>
    int MaxZoom { get; }

    /// <summary>A tile if it is at hand, else null; the source may start fetching it.</summary>
    /// <param name="zoom">Zoom.</param>
    /// <param name="x">Column, already wrapped into the world.</param>
    /// <param name="y">Row.</param>
    SKImage? Tile(int zoom, int x, int y);
}

/// <summary>A tile source that says when a tile it was asked for has arrived, so a view can draw again.</summary>
public interface INotifyTiles
{
    /// <summary>Raised on any thread when a tile arrived.</summary>
    event EventHandler? Arrived;
}

/// <summary>
/// Vector tiles for a style drawn from them, such as <c>street</c> (T10): answered from what is at hand only (the local
/// cache), so drawing never waits for a server; fetching is the caller's business, after the person allowed it.
/// </summary>
public interface IVectorTileSource
{
    /// <summary>The highest zoom the server offers; closer views draw its tiles larger.</summary>
    int MaxZoom { get; }

    /// <summary>A tile if it is at hand, else null.</summary>
    /// <param name="zoom">Zoom.</param>
    /// <param name="x">Column, already wrapped into the world.</param>
    /// <param name="y">Row.</param>
    Jourfin.Geo.VectorTile? Tile(int zoom, int x, int y);
}
