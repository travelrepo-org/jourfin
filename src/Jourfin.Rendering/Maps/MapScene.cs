using Jourfin.Geo;
using Jourfin.Templates;

namespace Jourfin.Rendering.Maps;

/// <summary>Where a map looks: its centre and zoom. At zoom z the whole world is 256 × 2^z pixels wide.</summary>
/// <param name="Center">The centre.</param>
/// <param name="Zoom">The zoom level.</param>
public readonly record struct MapCamera(GeoPoint Center, double Zoom)
{
    /// <summary>The smallest zoom: the whole world in about 256 pixels.</summary>
    public const double MinZoom = 0;

    /// <summary>The largest zoom of the offline data, about a street.</summary>
    public const double MaxZoom = 18;
}

/// <summary>How a line was made, which decides how it is drawn (docs/GEO.md §8: provenance stays visible).</summary>
public enum MapLineKind
{
    /// <summary>Recorded: solid.</summary>
    Measured,

    /// <summary>Between recorded sections: dotted.</summary>
    Interpolated,

    /// <summary>From the trip: dashed.</summary>
    Inferred,

    /// <summary>Drawn by a person: dashed in the drawn colour.</summary>
    Manual,

    /// <summary>A journey such as a flight: dashed, along a great circle.</summary>
    Leg,
}

/// <summary>A line on the map.</summary>
/// <param name="Points">Its points in order; longitudes need not be unwrapped.</param>
/// <param name="Kind">How it was made.</param>
/// <param name="Color">A colour or theme token overriding the style's, or null.</param>
public sealed record MapLine(IReadOnlyList<GeoPoint> Points, MapLineKind Kind, string? Color = null);

/// <summary>A marker on the map, such as a photo's position.</summary>
/// <param name="At">Where.</param>
/// <param name="Inferred">Whether the position is not measured; drawn as an open ring.</param>
/// <param name="Thumbnail">A small picture shown above the point, such as the photo, or null for the dot alone.</param>
public sealed record MapMarker(GeoPoint At, bool Inferred = false, SkiaSharp.SKImage? Thumbnail = null);

/// <summary>Everything a map render needs.</summary>
/// <param name="Camera">Where it looks.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Style">The map style.</param>
/// <param name="Theme">The theme that resolves the style's tokens.</param>
public sealed record MapScene(MapCamera Camera, int Width, int Height, MapStyle Style, Theme Theme)
{
    /// <summary>The projection; Mercator unless a whole-world style asks for another.</summary>
    public IProjection Projection { get; init; } = Projections.Mercator;

    /// <summary>Lines, drawn in order above the map.</summary>
    public IReadOnlyList<MapLine> Lines { get; init; } = [];

    /// <summary>Markers, drawn above the lines.</summary>
    public IReadOnlyList<MapMarker> Markers { get; init; } = [];

    /// <summary>The language of labels: <c>en</c> or <c>de</c>.</summary>
    public string Language { get; init; } = "en";

    /// <summary>Pixels per point: 96/72 on a normal screen, more for print or a high-density screen.</summary>
    public double PixelsPerPoint { get; init; } = 96.0 / 72.0;

    /// <summary>Whether place and country names are drawn.</summary>
    public bool Labels { get; init; } = true;

    /// <summary>
    /// Tiles for a style that draws them, such as the editors' online background. Null in outputs: then such a style
    /// draws nothing but its background and overlays.
    /// </summary>
    public IMapTileSource? Tiles { get; init; }

    /// <summary>Vector tiles for a style drawn from them (<c>street</c>); null draws its background and overlays only.</summary>
    public IVectorTileSource? VectorTiles { get; init; }

    /// <summary>Whether the credit is drawn in the bottom right; a tilted map draws it over the plane instead.</summary>
    public bool Credit { get; init; } = true;

    /// <summary>
    /// The zoom that decides detail: the camera's, less what a denser output adds, so a map shows the same streets on
    /// screen and in print.
    /// </summary>
    public double DetailZoom => Camera.Zoom - Math.Log2(PixelsPerPoint / (96.0 / 72.0));
}
