using System.Globalization;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Templates;

/// <summary>The templates bundled with Jourfin, from the repository's <c>templates/</c> folder (docs/TEMPLATES.md).</summary>
public static class BuiltInTemplates
{
    private const string Prefix = "Jourfin.Templates.BuiltIn.";

    private static readonly Lazy<IReadOnlyDictionary<string, YamlMappingNode>> Manifests = new(Load);

    /// <summary>The manifests of all built-in templates, by id.</summary>
    public static IReadOnlyDictionary<string, YamlMappingNode> All => Manifests.Value;

    /// <summary>A built-in map style by id, or null.</summary>
    /// <param name="id">Such as <c>jourfin.maps.outline</c>.</param>
    public static MapStyle? MapStyle(string id) => All.TryGetValue(id, out var m) && Text(m, "kind") == "map-style" ? Templates.MapStyle.From(m) : null;

    /// <summary>All built-in map styles.</summary>
    public static IReadOnlyList<MapStyle> MapStyles => [.. All.Values.Where(m => Text(m, "kind") == "map-style").Select(Templates.MapStyle.From).OrderBy(s => s.Id, StringComparer.Ordinal)];

    /// <summary>The online tile servers the templates describe (<c>kind: map-tiles</c>), by id.</summary>
    public static IReadOnlyList<Jourfin.Core.Abstractions.MapTileProvider> TileProviders =>
        [.. All.Values.Where(m => Text(m, "kind") == "map-tiles").Select(TileProvider).OrderBy(p => p.Id, StringComparer.Ordinal)];

    /// <summary>One tile server, or null.</summary>
    /// <param name="id">Its id, such as <c>openstreetmap</c>.</param>
    public static Jourfin.Core.Abstractions.MapTileProvider? TileProviderById(string id) => TileProviders.FirstOrDefault(p => p.Id == id);

    private static Jourfin.Core.Abstractions.MapTileProvider TileProvider(YamlMappingNode m) => new(
        Text(m, "id")!,
        Text(m, "tiles") == "vector" ? Jourfin.Core.Abstractions.TileKind.Vector : Jourfin.Core.Abstractions.TileKind.Raster,
        Text(m, "url") ?? "",
        Text(m, "attribution") ?? "",
        Text(m, "attribution_url") ?? "",
        Text(m, "terms_url"),
        (int)(Number(m, "max_zoom") ?? 19),
        Text(m, "printable") == "true",
        Text(m, "editors") == "true",
        Text(m, "outputs") == "true");

    /// <summary>A built-in theme by id, or null.</summary>
    /// <param name="id">Such as <c>jourfin.themes.calm</c>.</param>
    public static Theme? Theme(string id) => All.TryGetValue(id, out var m) && Text(m, "kind") == "theme" ? Templates.Theme.From(m) : null;

    private static IReadOnlyDictionary<string, YamlMappingNode> Load()
    {
        var assembly = typeof(BuiltInTemplates).Assembly;
        var result = new Dictionary<string, YamlMappingNode>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames())
        {
            var normalized = name.Replace('\\', '/');
            if (!normalized.StartsWith(Prefix, StringComparison.Ordinal) || !normalized.EndsWith("/template.yaml", StringComparison.Ordinal)) continue;
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            var yaml = new YamlStream();
            yaml.Load(reader);
            if (yaml.Documents[0].RootNode is YamlMappingNode root && Text(root, "id") is { } id) result[id] = root;
        }
        return result;
    }

    internal static string? Text(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var v) && v is YamlScalarNode s ? s.Value : null;

    internal static double? Number(YamlMappingNode node, string key) =>
        Text(node, key) is { } t && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}

/// <summary>A theme's colours, referenced as <c>@name</c> by styles and templates (docs/TEMPLATES.md §5).</summary>
/// <param name="Id">The theme's id.</param>
/// <param name="Colors">Colours by token, as <c>#RRGGBB</c> or <c>#AARRGGBB</c>.</param>
/// <param name="DarkVariant">The id of its dark variant, if any.</param>
public sealed record Theme(string Id, IReadOnlyDictionary<string, string> Colors, string? DarkVariant)
{
    /// <summary>A colour: a token such as <c>@map-land</c> resolved through the theme, or a literal colour; null for <c>none</c> or an unknown token.</summary>
    /// <param name="value">The value from a style.</param>
    public string? Resolve(string? value) => value switch
    {
        null or "none" => null,
        ['@', .. var token] => Colors.GetValueOrDefault(token),
        _ => value,
    };

    internal static Theme From(YamlMappingNode m)
    {
        var colors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (m.Children.TryGetValue(new YamlScalarNode("colors"), out var c) && c is YamlMappingNode map)
        {
            foreach (var (k, v) in map.Children) colors[((YamlScalarNode)k).Value!] = ((YamlScalarNode)v).Value!;
        }
        return new Theme(BuiltInTemplates.Text(m, "id")!, colors, BuiltInTemplates.Text(m, "dark_variant"));
    }
}

/// <summary>How a map style draws one layer (docs/TEMPLATES.md §7).</summary>
/// <param name="Fill">Fill colour or token.</param>
/// <param name="Stroke">Line colour or token.</param>
/// <param name="WidthPt">Line width in points.</param>
/// <param name="Dash">Dash pattern in multiples of the line width.</param>
/// <param name="Text">Label colour or token.</param>
/// <param name="Halo">Label halo colour or token.</param>
/// <param name="SizePt">Text or marker size in points.</param>
/// <param name="FromZoom">The zoom level from which the layer is drawn.</param>
/// <param name="UntilZoom">The zoom level from which it is no longer drawn.</param>
public sealed record LayerStyle(string? Fill, string? Stroke, double WidthPt, IReadOnlyList<double> Dash, string? Text, string? Halo, double SizePt, double FromZoom, double UntilZoom)
{
    /// <summary>Whether the layer is drawn at a zoom level.</summary>
    /// <param name="zoom">The zoom: the world is 256 × 2^zoom pixels wide.</param>
    public bool VisibleAt(double zoom) => zoom >= FromZoom && zoom < UntilZoom;
}

/// <summary>A declarative map style (docs/TEMPLATES.md §7): background and layers with theme tokens.</summary>
/// <param name="Id">The style's id.</param>
/// <param name="NameKey">The string key of its name.</param>
/// <param name="Offline">Whether it draws from bundled data only.</param>
/// <param name="Attribution">Attribution baked into its maps, or null.</param>
/// <param name="Projections">The projections it supports.</param>
/// <param name="Background">Background colour or token.</param>
/// <param name="Layers">Layer styles by layer name; a layer not listed is not drawn.</param>
public sealed record MapStyle(string Id, string NameKey, bool Offline, string? Attribution, IReadOnlyList<string> Projections, string Background, IReadOnlyDictionary<string, LayerStyle> Layers)
    : Jourfin.Core.Abstractions.IMapStyle
{
    /// <inheritdoc />
    public string? Tiles { get; init; }

    /// <inheritdoc />
    public bool ForOutputs { get; init; } = true;

    internal static MapStyle From(YamlMappingNode m)
    {
        var layers = new Dictionary<string, LayerStyle>(StringComparer.Ordinal);
        if (m.Children.TryGetValue(new YamlScalarNode("layers"), out var l) && l is YamlMappingNode map)
        {
            foreach (var (k, v) in map.Children)
            {
                if (v is not YamlMappingNode s) continue;
                var dash = s.Children.TryGetValue(new YamlScalarNode("dash"), out var d) && d is YamlSequenceNode seq
                    ? seq.Children.Select(x => double.Parse(((YamlScalarNode)x).Value!, CultureInfo.InvariantCulture)).ToArray()
                    : [];
                layers[((YamlScalarNode)k).Value!] = new LayerStyle(
                    BuiltInTemplates.Text(s, "fill"), BuiltInTemplates.Text(s, "stroke"), BuiltInTemplates.Number(s, "width_pt") ?? 1, dash,
                    BuiltInTemplates.Text(s, "text"), BuiltInTemplates.Text(s, "halo"), BuiltInTemplates.Number(s, "size_pt") ?? 8,
                    BuiltInTemplates.Number(s, "from_zoom") ?? double.NegativeInfinity, BuiltInTemplates.Number(s, "until_zoom") ?? double.PositiveInfinity);
            }
        }
        var projections = m.Children.TryGetValue(new YamlScalarNode("projections"), out var p) && p is YamlSequenceNode ps
            ? ps.Children.Select(x => ((YamlScalarNode)x).Value!).ToArray()
            : ["mercator"];
        return new MapStyle(BuiltInTemplates.Text(m, "id")!, BuiltInTemplates.Text(m, "name_key") ?? "", BuiltInTemplates.Text(m, "offline") != "false",
            BuiltInTemplates.Text(m, "attribution"), projections, BuiltInTemplates.Text(m, "background") ?? "@bg", layers)
        {
            Tiles = BuiltInTemplates.Text(m, "tiles"),
            ForOutputs = BuiltInTemplates.Text(m, "outputs") != "false",
        };
    }
}
