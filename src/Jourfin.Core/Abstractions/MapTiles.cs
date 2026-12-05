namespace Jourfin.Core.Abstractions;

/// <summary>Whether a tile server sends pictures or data Jourfin draws itself.</summary>
public enum TileKind
{
    /// <summary>Pictures, such as OpenStreetMap's standard tiles.</summary>
    Raster,

    /// <summary>Vector data Jourfin draws, such as OpenFreeMap's.</summary>
    Vector,
}

/// <summary>
/// An online map tile server (GEO.md §8, OPEN_QUESTIONS #48): what it sends, where it is, the credit it requires and what
/// it may be used for. Editors and outputs ask different providers; nothing is requested before the person turns
/// online maps on.
/// </summary>
public interface IMapTileProvider
{
    /// <summary>Its id, such as <c>openstreetmap</c>.</summary>
    string Id { get; }

    /// <summary>Raster or vector.</summary>
    TileKind Kind { get; }

    /// <summary>The address with <c>{z}</c>, <c>{x}</c> and <c>{y}</c>.</summary>
    string UrlTemplate { get; }

    /// <summary>The credit shown on every map that uses it.</summary>
    string Attribution { get; }

    /// <summary>Where the credit links to.</summary>
    string AttributionUrl { get; }

    /// <summary>The server's usage terms.</summary>
    string? TermsUrl { get; }

    /// <summary>The highest zoom it offers.</summary>
    int MaxZoom { get; }

    /// <summary>Whether its tiles may be printed, such as in a photo book.</summary>
    bool Printable { get; }

    /// <summary>Whether it may be used behind the editors (track editor, Timeline, Map page).</summary>
    bool ForEditors { get; }

    /// <summary>Whether it may be used in outputs.</summary>
    bool ForOutputs { get; }
}

/// <summary>A tile server as a template describes it (<c>kind: map-tiles</c>).</summary>
public sealed record MapTileProvider(
    string Id, TileKind Kind, string UrlTemplate, string Attribution, string AttributionUrl, string? TermsUrl, int MaxZoom, bool Printable, bool ForEditors, bool ForOutputs) : IMapTileProvider
{
    /// <summary>Whether the address is HTTPS and has the three placeholders, and the credit is there.</summary>
    public bool IsValid =>
        Uri.TryCreate(UrlTemplate.Replace("{z}", "0", StringComparison.Ordinal).Replace("{x}", "0", StringComparison.Ordinal).Replace("{y}", "0", StringComparison.Ordinal), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && (Kind == TileKind.Vector || UrlTemplate.Contains("{z}", StringComparison.Ordinal) && UrlTemplate.Contains("{x}", StringComparison.Ordinal) && UrlTemplate.Contains("{y}", StringComparison.Ordinal))
        && !string.IsNullOrWhiteSpace(Attribution) && MaxZoom is >= 1 and <= 22;
}
