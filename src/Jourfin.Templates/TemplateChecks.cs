using System.Globalization;
using System.Text;
using Jourfin.Core;
using Jourfin.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Templates;

/// <summary>A problem in a template: a stable code, the slot it is in when there is one, and what is wrong.</summary>
/// <param name="Code">Such as <c>template.slot-duplicate</c>.</param>
/// <param name="Slot">The slot, or null.</param>
/// <param name="Message">What is wrong, in English, for authors.</param>
public sealed record TemplateProblem(string Code, string? Slot, string Message)
{
    /// <inheritdoc />
    public override string ToString() => Slot is null ? $"{Code}: {Message}" : $"{Code} [{Slot}]: {Message}";
}

/// <summary>
/// The semantic checks of a template (TEMPLATES.md §10), apart from its schema: unique slot ids, areas inside the grid,
/// parameters that exist, map styles that exist, valid aspects, expressions that parse, variants with as many photo
/// slots as they say, and a fallback for every text whose bindings may be empty.
/// </summary>
public static class TemplateChecks
{
    /// <summary>Checks a package.</summary>
    /// <param name="package">The package.</param>
    /// <param name="catalog">The catalog that resolves map styles.</param>
    public static IReadOnlyList<TemplateProblem> Check(TemplatePackage package, TemplateCatalog? catalog = null)
    {
        catalog ??= TemplateCatalog.BuiltIn;
        var problems = new List<TemplateProblem>();
        if (package.Kind is not ("page" or "element")) return problems;
        var template = PageTemplate.From(package);
        var declared = TemplateYaml.List(package.Manifest, "aspects").OfType<YamlScalarNode>().Count();
        if (declared != template.Aspects.Count) problems.Add(new("template.aspect", null, "an aspect is not width:height with positive numbers"));
        if (template.Names.Count == 0) problems.Add(new("template.name", null, "the template has no name"));

        foreach (var (photos, layout) in template.Variants)
        {
            if (layout.Photos != photos) problems.Add(new("template.variant", null, $"the variant for {photos} photos has {layout.Photos} photo slots"));
        }
        foreach (var layout in template.Layouts) CheckLayout(layout, template, catalog, problems);
        return problems.DistinctBy(p => p.ToString()).ToList();
    }

    private static void CheckLayout(LayoutTemplate layout, PageTemplate template, TemplateCatalog catalog, List<TemplateProblem> problems)
    {
        foreach (var duplicate in layout.Slots.GroupBy(s => s.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            problems.Add(new("template.slot-duplicate", duplicate.Key, "two slots have this id"));
        }
        var columns = Math.Max(1, layout.Columns.Count);
        var rows = Math.Max(1, layout.Rows.Count);
        foreach (var slot in layout.Slots)
        {
            if (slot.Area is { } a && (a.Column + a.ColumnSpan - 1 > columns || a.Row + a.RowSpan - 1 > rows))
            {
                problems.Add(new("template.area", slot.Id, $"the area reaches column {a.Column + a.ColumnSpan - 1}, row {a.Row + a.RowSpan - 1} of a {columns} × {rows} grid"));
            }
            if (slot.Area is not null && layout.Columns.Count == 0 && layout.Rows.Count == 0)
            {
                problems.Add(new("template.area", slot.Id, "the slot has an area but the layout has no grid"));
            }
            foreach (var text in Texts(slot.Properties).Append(slot.Visible).OfType<string>())
            {
                try
                {
                    foreach (var part in Parts(text)) Expressions.Evaluate(part, BindingScope.Empty);
                }
                catch (TemplateExpressionException e)
                {
                    problems.Add(new("template.expression", slot.Id, e.Message));
                }
                foreach (var name in Expressions.Names(text).Where(n => !Bindings.IsBinding(n) && !template.Parameters.ContainsKey(n)))
                {
                    problems.Add(new("template.parameter", slot.Id, $"{{{{{name}}}}} is neither a parameter nor a binding"));
                }
            }
            if (slot.Element == "map")
            {
                foreach (var style in MapStyles(slot, template).Where(id => catalog.MapStyle(id) is null))
                {
                    problems.Add(new("template.map-style", slot.Id, $"there is no map style {style}"));
                }
            }
            if (slot.Element == "text" && Texts(TemplateYaml.Node(slot.Properties, "text") ?? new YamlScalarNode("")).FirstOrDefault() is { } t && Expressions.Names(t).Any(n => n.StartsWith("trip.", StringComparison.Ordinal) || n.StartsWith("chapter.", StringComparison.Ordinal) || n.StartsWith("media.", StringComparison.Ordinal) || n.StartsWith("track.", StringComparison.Ordinal))
                && TemplateYaml.Node(slot.Properties, "fallback") is null)
            {
                problems.Add(new("template.fallback", slot.Id, "the text uses bindings that are empty without a trip, a chapter or a photo, and has no fallback"));
            }
        }
    }

    /// <summary>The map styles a map slot can show: its style, or every choice of the parameter it names.</summary>
    private static IEnumerable<string> MapStyles(SlotTemplate slot, PageTemplate template)
    {
        var style = slot.Text("style") ?? "jourfin.maps.outline";
        var names = Expressions.Names(style).ToList();
        if (names.Count == 0) return [style];
        return names.SelectMany(n => template.Parameters.TryGetValue(n, out var p) ? (p.Choices.Count > 0 ? p.Choices : [p.Default ?? ""]) : []).Where(s => s.Length > 0);
    }

    private static IEnumerable<string> Texts(YamlNode node) => node switch
    {
        YamlScalarNode { Value: { } v } when v.Contains("{{", StringComparison.Ordinal) => [v],
        YamlMappingNode m => m.Children.Values.SelectMany(Texts),
        YamlSequenceNode s => s.Children.SelectMany(Texts),
        _ => [],
    };

    private static IEnumerable<string> Parts(string text)
    {
        var i = 0;
        while ((i = text.IndexOf("{{", i, StringComparison.Ordinal)) >= 0)
        {
            var close = text.IndexOf("}}", i + 2, StringComparison.Ordinal);
            if (close < 0) throw new TemplateExpressionException($"'{{{{' without '}}}}' in \"{text}\"");
            yield return text[(i + 2)..close];
            i = close + 2;
        }
    }

    /// <summary>
    /// A gallery preview of a page template as SVG (TEMPLATES.md §1): the page at its first aspect with each slot drawn by
    /// kind, for <c>jourfin template preview</c>. Deterministic, so the checked-in file changes only with the template.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="width">The preview's width in pixels.</param>
    public static string Preview(PageTemplate template, int width = 240)
    {
        var (aw, ah) = template.Aspects.Count > 0 ? template.Aspects[0] : (3d, 2d);
        var height = Math.Round(width * ah / aw);
        var geometry = new PageGeometry(new Size(297, 297 * ah / aw), PageUnit.Millimetres);
        var slots = LayoutResolver.Resolve(template.LayoutFor(template.Variants.Count > 0 ? template.Variants.Max(v => v.Photos) : template.Layout.Photos), geometry,
            BindingScope.Empty.With(Bindings.Parameters(template, [])), TemplateCatalog.BuiltIn.Theme("jourfin.themes.calm"));
        var scale = width / 297.0;
        string N(double v) => Math.Round(v * scale, 1).ToString(CultureInfo.InvariantCulture);
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\">\n");
        svg.Append(CultureInfo.InvariantCulture, $"  <rect width=\"{width}\" height=\"{height}\" fill=\"#FFFFFF\" stroke=\"#A3B1B8\"/>\n");
        foreach (var (slot, frame) in slots)
        {
            var (fill, stroke) = slot.Element switch
            {
                "photo" => ("#E0F2F0", "#0F7B7A"),
                "map" => ("#EEF1EC", "#9DB3BC"),
                "text" => ("none", "#4D6170"),
                _ => ("#F3F5F6", "#A3B1B8"),
            };
            svg.Append(CultureInfo.InvariantCulture, $"  <rect x=\"{N(frame.X)}\" y=\"{N(frame.Y)}\" width=\"{N(frame.Width)}\" height=\"{N(frame.Height)}\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1\"/>\n");
            if (slot.Element == "text")
            {
                var lines = Math.Max(1, (int)(frame.Height * scale / 8));
                for (var l = 0; l < Math.Min(lines, 3); l++)
                {
                    svg.Append(CultureInfo.InvariantCulture, $"  <line x1=\"{N(frame.X + 2)}\" y1=\"{Math.Round(frame.Y * scale + 5 + 6 * l, 1).ToString(CultureInfo.InvariantCulture)}\" x2=\"{N(frame.X + frame.Width * (l == 0 ? 0.7 : 0.9))}\" y2=\"{Math.Round(frame.Y * scale + 5 + 6 * l, 1).ToString(CultureInfo.InvariantCulture)}\" stroke=\"#4D6170\" stroke-width=\"1.5\"/>\n");
                }
            }
        }
        svg.Append("</svg>\n");
        return svg.ToString();
    }
}
