using System.Globalization;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Templates;

/// <summary>The templates bundled with Jourfin, from the repository's <c>templates/</c> folder (docs/TEMPLATES.md).</summary>
public static class BuiltInTemplates
{
    private const string Prefix = "Jourfin.Templates.BuiltIn.";

    private static readonly Lazy<IReadOnlyDictionary<string, YamlMappingNode>> Manifests = new(Load);

    private static readonly Lazy<IReadOnlyDictionary<string, TemplatePackage>> Folders = new(LoadPackages);

    /// <summary>The built-in packages with all their text files, by id.</summary>
    public static IReadOnlyDictionary<string, TemplatePackage> Packages => Folders.Value;

    /// <summary>Each built-in template folder as a package: every resource under the folder of a <c>template.yaml</c>.</summary>
    private static IReadOnlyDictionary<string, TemplatePackage> LoadPackages()
    {
        var assembly = typeof(BuiltInTemplates).Assembly;
        var names = assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(n => (Resource: n, Path: n[Prefix.Length..].Replace('\\', '/'))).ToList();
        var result = new Dictionary<string, TemplatePackage>(StringComparer.Ordinal);
        foreach (var manifest in names.Where(n => n.Path.EndsWith("/template.yaml", StringComparison.Ordinal)))
        {
            var folder = manifest.Path[..^"template.yaml".Length];
            // Only the files of this folder, not of a package nested deeper.
            var files = names.Where(n => n.Path.StartsWith(folder, StringComparison.Ordinal)
                    && !names.Any(o => o.Path.EndsWith("/template.yaml", StringComparison.Ordinal) && o.Path != manifest.Path && o.Path.Length > manifest.Path.Length
                        && n.Path.StartsWith(o.Path[..^"template.yaml".Length], StringComparison.Ordinal) && o.Path[..^"template.yaml".Length].StartsWith(folder, StringComparison.Ordinal)))
                .ToDictionary(n => n.Path[folder.Length..], n =>
                {
                    using var stream = assembly.GetManifestResourceStream(n.Resource)!;
                    using var reader = new StreamReader(stream);
                    return reader.ReadToEnd();
                }, StringComparer.Ordinal);
            if (TemplatePackage.From(files, TemplateOrigin.BuiltIn) is { } package) result[package.Id] = package;
        }
        return result;
    }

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

/// <summary>A role of the type scale, such as <c>heading</c>.</summary>
/// <param name="Font">The font family.</param>
/// <param name="Weight">The weight, 100 to 900.</param>
/// <param name="SizePt">The size in points.</param>
/// <param name="Color">A colour or token, or null for the text colour.</param>
/// <param name="Tracking">Letter spacing in em.</param>
/// <param name="LineHeight">Line height as a multiple of the size.</param>
public sealed record TypeRole(string Font, int Weight, double SizePt, string? Color, double Tracking, double LineHeight);

/// <summary>A theme's colours, referenced as <c>@name</c> by styles and templates, and its type scale (docs/TEMPLATES.md §5).</summary>
/// <param name="Id">The theme's id.</param>
/// <param name="Colors">Colours by token, as <c>#RRGGBB</c> or <c>#AARRGGBB</c>.</param>
/// <param name="DarkVariant">The id of its dark variant, if any.</param>
public sealed record Theme(string Id, IReadOnlyDictionary<string, string> Colors, string? DarkVariant)
{
    /// <summary>The type roles by name: <c>heading</c>, <c>body</c>, <c>caption</c> and any the theme adds.</summary>
    public IReadOnlyDictionary<string, TypeRole> Type { get; init; } = new Dictionary<string, TypeRole>();

    /// <summary>The spacing unit in millimetres.</summary>
    public double SpacingMm { get; init; } = 4;

    /// <summary>The corner radius of photos in millimetres.</summary>
    public double PhotoRadiusMm { get; init; }

    /// <summary>The font families the theme needs.</summary>
    public IReadOnlyList<string> Fonts => [.. Type.Values.Select(t => t.Font).Distinct(StringComparer.Ordinal)];

    /// <summary>A type role, else <c>body</c>, else a plain default.</summary>
    /// <param name="role">The role's name.</param>
    public TypeRole Role(string? role) => Type.GetValueOrDefault(role ?? "body") ?? Type.GetValueOrDefault("body") ?? new TypeRole("Plus Jakarta Sans", 400, 10.5, null, 0, 1.35);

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
        var type = new Dictionary<string, TypeRole>(StringComparer.Ordinal);
        if (m.Children.TryGetValue(new YamlScalarNode("type"), out var t) && t is YamlMappingNode roles)
        {
            foreach (var (k, v) in roles.Children)
            {
                if (v is not YamlMappingNode r) continue;
                type[((YamlScalarNode)k).Value!] = new TypeRole(BuiltInTemplates.Text(r, "font") ?? "Plus Jakarta Sans", (int)(BuiltInTemplates.Number(r, "weight") ?? 400),
                    BuiltInTemplates.Number(r, "size_pt") ?? 10.5, BuiltInTemplates.Text(r, "color"), BuiltInTemplates.Number(r, "tracking") ?? 0, BuiltInTemplates.Number(r, "line_height") ?? 1.35);
            }
        }
        var spacing = m.Children.TryGetValue(new YamlScalarNode("spacing"), out var sp) && sp is YamlMappingNode spm ? BuiltInTemplates.Number(spm, "unit_mm") : null;
        var radius = m.Children.TryGetValue(new YamlScalarNode("radii"), out var ra) && ra is YamlMappingNode ram ? BuiltInTemplates.Number(ram, "photo_mm") : null;
        return new Theme(BuiltInTemplates.Text(m, "id")!, colors, BuiltInTemplates.Text(m, "dark_variant")) { Type = type, SpacingMm = spacing ?? 4, PhotoRadiusMm = radius ?? 0 };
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
            Vector = m.Children.TryGetValue(new YamlScalarNode("vector"), out var vector) && vector is YamlSequenceNode vs
                ? [.. vs.Children.OfType<YamlMappingNode>().Select(VectorLayerStyle.From)]
                : [],
        };
    }

    /// <summary>
    /// The layers drawn from vector tiles, in order (a subset of the MapLibre style language): areas, lines and names
    /// by source layer and class. Empty for a style without vector tiles.
    /// </summary>
    public IReadOnlyList<VectorLayerStyle> Vector { get; init; } = [];
}

/// <summary>
/// One layer of a vector style (TEMPLATES.md §7): which features of a tile layer it draws (all, or those whose property
/// has one of the listed values) and how: <c>fill</c> for areas, <c>line</c> for lines (and area outlines), <c>symbol</c>
/// for names. Widths are points at the zoom <c>width_zoom</c> and grow or shrink by <c>width_growth</c> per zoom level.
/// </summary>
/// <param name="Id">The layer's id.</param>
/// <param name="SourceLayer">The tile layer, such as <c>transportation</c>.</param>
/// <param name="Type">fill, line or symbol.</param>
/// <param name="Filter">Property values a feature must have, by property; empty for all.</param>
/// <param name="Fill">Fill colour or token.</param>
/// <param name="Stroke">Line colour or token.</param>
/// <param name="WidthPt">Line width in points.</param>
/// <param name="Dash">Dash pattern in multiples of the width.</param>
/// <param name="Text">Text colour or token of a symbol layer.</param>
/// <param name="Halo">Halo colour or token around names.</param>
/// <param name="SizePt">Text size in points.</param>
/// <param name="Field">The property a name comes from; <c>name:{lang}</c> is tried first.</param>
/// <param name="FromZoom">The first zoom it is drawn at.</param>
/// <param name="UntilZoom">The zoom it stops at.</param>
public sealed record VectorLayerStyle(string Id, string SourceLayer, string Type, IReadOnlyDictionary<string, IReadOnlyList<string>> Filter, string? Fill, string? Stroke,
    double WidthPt, IReadOnlyList<double> Dash, string? Text, string? Halo, double SizePt, string Field, double FromZoom, double UntilZoom)
{
    /// <summary>How much wider a line gets per zoom level above <see cref="WidthZoom"/> (1.0 keeps it).</summary>
    public double WidthGrowth { get; init; } = 1;

    /// <summary>The zoom at which a line is <see cref="WidthPt"/> wide.</summary>
    public double WidthZoom { get; init; } = 14;

    /// <summary>Whether a feature's properties pass the filter.</summary>
    /// <param name="value">Reads a property as text.</param>
    public bool Accepts(Func<string, string?> value) =>
        Filter.All(f => value(f.Key) is { } v && f.Value.Contains(v));

    /// <summary>Whether the layer is drawn at a zoom.</summary>
    /// <param name="zoom">The zoom.</param>
    public bool VisibleAt(double zoom) => zoom >= FromZoom && zoom < UntilZoom;

    /// <summary>A line's width at a zoom, in points.</summary>
    /// <param name="zoom">The zoom.</param>
    public double WidthAt(double zoom) => WidthPt * Math.Pow(WidthGrowth, zoom - WidthZoom);

    internal static VectorLayerStyle From(YamlMappingNode s)
    {
        var filter = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (s.Children.TryGetValue(new YamlScalarNode("filter"), out var f) && f is YamlMappingNode fm)
        {
            foreach (var (k, v) in fm.Children)
            {
                filter[((YamlScalarNode)k).Value!] = v switch
                {
                    YamlSequenceNode seq => [.. seq.Children.Select(x => ((YamlScalarNode)x).Value!)],
                    YamlScalarNode one => [one.Value!],
                    _ => [],
                };
            }
        }
        var dash = s.Children.TryGetValue(new YamlScalarNode("dash"), out var d) && d is YamlSequenceNode ds
            ? ds.Children.Select(x => double.Parse(((YamlScalarNode)x).Value!, CultureInfo.InvariantCulture)).ToArray()
            : [];
        return new VectorLayerStyle(
            BuiltInTemplates.Text(s, "id") ?? "", BuiltInTemplates.Text(s, "source_layer") ?? "", BuiltInTemplates.Text(s, "type") ?? "fill", filter,
            BuiltInTemplates.Text(s, "fill"), BuiltInTemplates.Text(s, "stroke"), BuiltInTemplates.Number(s, "width_pt") ?? 1, dash,
            BuiltInTemplates.Text(s, "text"), BuiltInTemplates.Text(s, "halo"), BuiltInTemplates.Number(s, "size_pt") ?? 8, BuiltInTemplates.Text(s, "field") ?? "name",
            BuiltInTemplates.Number(s, "from_zoom") ?? double.NegativeInfinity, BuiltInTemplates.Number(s, "until_zoom") ?? double.PositiveInfinity)
        {
            WidthGrowth = BuiltInTemplates.Number(s, "width_growth") ?? 1,
            WidthZoom = BuiltInTemplates.Number(s, "width_zoom") ?? 14,
        };
    }
}
