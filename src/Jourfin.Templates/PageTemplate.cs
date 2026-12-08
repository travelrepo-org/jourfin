using System.Globalization;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Templates;

/// <summary>A parameter a template offers (TEMPLATES.md §3).</summary>
/// <param name="Name">Its key.</param>
/// <param name="Type">length, number, boolean, color, choice or text.</param>
/// <param name="Default">Its default value as written.</param>
/// <param name="Min">The least value, for lengths and numbers.</param>
/// <param name="Max">The greatest value.</param>
/// <param name="Choices">The values a choice may take.</param>
/// <param name="Names">Its label by language.</param>
public sealed record TemplateParameter(string Name, string Type, string? Default, string? Min, string? Max, IReadOnlyList<string> Choices, IReadOnlyDictionary<string, string> Names);

/// <summary>Where a slot sits: an area of the grid or a free frame.</summary>
/// <param name="Column">First column, from 1.</param>
/// <param name="Row">First row, from 1.</param>
/// <param name="ColumnSpan">Columns it spans.</param>
/// <param name="RowSpan">Rows it spans.</param>
public sealed record GridArea(int Column, int Row, int ColumnSpan, int RowSpan);

/// <summary>A free frame in lengths or percentages of the page.</summary>
public sealed record FreeFrame(string X, string Y, string Width, string Height);

/// <summary>
/// A slot: one element of the layout with its kind, place and the defaults the element gets. Everything that is not a
/// placement key is kept in <see cref="Properties"/> and may hold <c>{{ }}</c> expressions.
/// </summary>
/// <param name="Id">The slot id, unique in the layout.</param>
/// <param name="Element">photo, text, map, shape, statistics, elevation_profile, calendar_grid or group.</param>
/// <param name="Area">Its grid area, or null.</param>
/// <param name="Frame">Its free frame, or null.</param>
/// <param name="Visible">An expression; the slot is left out when it is false.</param>
/// <param name="Properties">The element's defaults, such as <c>text</c>, <c>style</c>, <c>fit</c>, <c>mask</c>, <c>prefer</c>.</param>
public sealed record SlotTemplate(string Id, string Element, GridArea? Area, FreeFrame? Frame, string? Visible, YamlMappingNode Properties)
{
    /// <summary>A property as text, or null.</summary>
    /// <param name="key">The key.</param>
    public string? Text(string key) => TemplateYaml.Text(Properties, key);

    /// <summary>
    /// A text a person reads, in a language: either one text, or a map by language (<c>{en: "Day", de: "Tag"}</c>) from which
    /// the language's, else the English one is taken.
    /// </summary>
    /// <param name="key">The key, such as <c>text</c> or <c>fallback</c>.</param>
    /// <param name="language">Such as <c>de</c>.</param>
    public string? Text(string key, string language) => TemplateYaml.Node(Properties, key) switch
    {
        YamlScalarNode s => s.Value,
        YamlMappingNode m => TemplateYaml.Text(m, language) ?? TemplateYaml.Text(m, "en"),
        _ => null,
    };

    /// <summary>A nested property map, or null.</summary>
    /// <param name="key">The key.</param>
    public YamlMappingNode? Map(string key) => TemplateYaml.Map(Properties, key);
}

/// <summary>A layout: a grid with tracks, or free frames, and the slots in it.</summary>
/// <param name="Columns">Column tracks: <c>1fr</c>, <c>auto</c> or lengths.</param>
/// <param name="Rows">Row tracks.</param>
/// <param name="Gap">The gap between tracks.</param>
/// <param name="Margin">The margin around the grid or the frames.</param>
/// <param name="GutterSafe">Extra margin on the binding side of a spread's page.</param>
/// <param name="Slots">The slots in order, which is also the reading order.</param>
public sealed record LayoutTemplate(IReadOnlyList<string> Columns, IReadOnlyList<string> Rows, string Gap, string Margin, string? GutterSafe, IReadOnlyList<SlotTemplate> Slots)
{
    /// <summary>How many photo slots it has.</summary>
    public int Photos => Slots.Count(s => s.Element == "photo");
}

/// <summary>A page or element template (TEMPLATES.md §§2–4), parsed from its package.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Version">Its version.</param>
/// <param name="Kind">page or element.</param>
/// <param name="Names">Its name by language.</param>
/// <param name="Aspects">The page aspects it supports as width:height, or empty for any.</param>
/// <param name="Time">none, optional or required.</param>
/// <param name="Tags">Its tags, such as <c>chapter-opener</c>.</param>
/// <param name="Parameters">Its parameters by key.</param>
/// <param name="Layout">Its single layout, or the first variant's.</param>
/// <param name="Variants">Layouts by photo count, when it has variants.</param>
/// <param name="FillFrom">chapter, selection or none.</param>
/// <param name="FillOrder">time, rating or manual.</param>
public sealed record PageTemplate(
    string Id, int Version, string Kind, IReadOnlyDictionary<string, string> Names, IReadOnlyList<(double Width, double Height)> Aspects, string Time,
    IReadOnlyList<string> Tags, IReadOnlyDictionary<string, TemplateParameter> Parameters, LayoutTemplate Layout,
    IReadOnlyList<(int Photos, LayoutTemplate Layout)> Variants, string FillFrom, string FillOrder)
{
    /// <summary>Its name in a language, else in English, else its id.</summary>
    /// <param name="language">Such as <c>de</c>.</param>
    public string Name(string language) => Names.GetValueOrDefault(language) ?? Names.GetValueOrDefault("en") ?? Id;

    /// <summary>Whether it fits a page of a size: its aspects contain the page's within 2 %, or it takes any.</summary>
    /// <param name="width">Page width.</param>
    /// <param name="height">Page height.</param>
    public bool Fits(double width, double height) =>
        Aspects.Count == 0 || Aspects.Any(a => Math.Abs(a.Width / a.Height - width / height) <= 0.02 * (width / height));

    /// <summary>The layout for a number of photos: the variant with that many, else the nearest with more, else the largest.</summary>
    /// <param name="photos">How many photos there are.</param>
    public LayoutTemplate LayoutFor(int photos) =>
        Variants.Count == 0 ? Layout
        : Variants.FirstOrDefault(v => v.Photos == photos).Layout
          ?? Variants.Where(v => v.Photos > photos).OrderBy(v => v.Photos).Select(v => v.Layout).FirstOrDefault()
          ?? Variants.MaxBy(v => v.Photos).Layout;

    /// <summary>Every layout it has.</summary>
    public IEnumerable<LayoutTemplate> Layouts => Variants.Count == 0 ? [Layout] : Variants.Select(v => v.Layout);

    /// <summary>Parses a package's manifest.</summary>
    /// <param name="package">A package of kind page or element.</param>
    public static PageTemplate From(TemplatePackage package)
    {
        var m = package.Manifest;
        var aspects = TemplateYaml.Node(m, "aspects") switch
        {
            YamlSequenceNode s => s.Children.OfType<YamlScalarNode>().Select(x => Aspect(x.Value!)).OfType<(double, double)>().ToList(),
            _ => [],
        };
        var parameters = new Dictionary<string, TemplateParameter>(StringComparer.Ordinal);
        if (TemplateYaml.Map(m, "parameters") is { } ps)
        {
            foreach (var (key, value) in ps.Children)
            {
                if (value is not YamlMappingNode p) continue;
                var name = ((YamlScalarNode)key).Value!;
                parameters[name] = new TemplateParameter(name, TemplateYaml.Text(p, "type") ?? "text", TemplateYaml.Text(p, "default"), TemplateYaml.Text(p, "min"), TemplateYaml.Text(p, "max"),
                    [.. TemplateYaml.List(p, "choices").OfType<YamlScalarNode>().Select(c => c.Value!)], TemplateYaml.Names(p, "name"));
            }
        }
        var variants = TemplateYaml.List(m, "variants").OfType<YamlMappingNode>()
            .Select(v => (int.Parse(TemplateYaml.Text(v, "photos") ?? "0", CultureInfo.InvariantCulture), ParseLayout(TemplateYaml.Map(v, "layout") ?? new YamlMappingNode()))).ToList();
        var layout = TemplateYaml.Map(m, "layout") is { } l ? ParseLayout(l) : variants.Count > 0 ? variants[0].Item2 : new LayoutTemplate([], [], "0", "0", null, []);
        var fill = TemplateYaml.Map(m, "fill");
        return new PageTemplate(package.Id, package.Version, package.Kind, TemplateYaml.Names(m, "name"), aspects, TemplateYaml.Text(m, "time") ?? "none",
            [.. TemplateYaml.List(m, "tags").OfType<YamlScalarNode>().Select(t => t.Value!)], parameters, layout, variants,
            fill is null ? "chapter" : TemplateYaml.Text(fill, "from") ?? "chapter", fill is null ? "time" : TemplateYaml.Text(fill, "order") ?? "time");
    }

    private static (double, double)? Aspect(string text)
    {
        var parts = text.Split(':');
        return parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && w > 0 && h > 0
            ? (w, h) : null;
    }

    private static readonly HashSet<string> Placement = new(StringComparer.Ordinal) { "id", "element", "area", "frame", "visible" };

    private static LayoutTemplate ParseLayout(YamlMappingNode l)
    {
        var grid = TemplateYaml.Map(l, "grid");
        IReadOnlyList<string> Tracks(string key) => grid is null ? [] : [.. TemplateYaml.List(grid, key).OfType<YamlScalarNode>().Select(x => x.Value!)];
        var slots = new List<SlotTemplate>();
        foreach (var s in TemplateYaml.List(l, "slots").OfType<YamlMappingNode>())
        {
            GridArea? area = TemplateYaml.Map(s, "area") is { } a
                ? new GridArea(Int(a, "column", 1), Int(a, "row", 1), Int(a, "column_span", 1), Int(a, "row_span", 1)) : null;
            FreeFrame? frame = TemplateYaml.Map(s, "frame") is { } f
                ? new FreeFrame(TemplateYaml.Text(f, "x") ?? "0", TemplateYaml.Text(f, "y") ?? "0", TemplateYaml.Text(f, "width") ?? "100%", TemplateYaml.Text(f, "height") ?? "100%") : null;
            var properties = new YamlMappingNode();
            foreach (var (k, v) in s.Children) if (!Placement.Contains(((YamlScalarNode)k).Value!)) properties.Add(k, v);
            slots.Add(new SlotTemplate(TemplateYaml.Text(s, "id") ?? "", TemplateYaml.Text(s, "element") ?? "shape", area, frame, TemplateYaml.Text(s, "visible"), properties));
        }
        return new LayoutTemplate(Tracks("columns"), Tracks("rows"), grid is null ? "0" : TemplateYaml.Text(grid, "gap") ?? "0",
            (grid is null ? null : TemplateYaml.Text(grid, "margin")) ?? TemplateYaml.Text(l, "margin") ?? "0", TemplateYaml.Text(l, "gutter_safe"), slots);
    }

    private static int Int(YamlMappingNode node, string key, int fallback) =>
        int.TryParse(TemplateYaml.Text(node, key), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : fallback;
}
