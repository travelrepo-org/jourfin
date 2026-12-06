using Jourfin.Core;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Templates;

/// <summary>
/// An output preset (TEMPLATES.md §6): page size, unit, bleed, safe margin, spreads, the spine formula and the cover
/// wrap. The one kind people are expected to make themselves, for a print service's book size.
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Output">The output it is for: photobook, calendar, slideshow, video.</param>
/// <param name="Names">Its name by language.</param>
/// <param name="Unit">mm or px.</param>
/// <param name="PageSize">The page size in the unit, without bleed.</param>
/// <param name="BleedMm">Bleed on every edge.</param>
/// <param name="SafeMarginMm">How far text should stay from the trimmed edge.</param>
/// <param name="Spreads">Whether pages face each other in pairs.</param>
/// <param name="SpineBaseMm">Spine width without pages.</param>
/// <param name="SpinePerPageMm">Spine width added per page.</param>
/// <param name="CoverWrapMm">How far the cover wraps around the board.</param>
/// <param name="CoverTemplate">The cover's page template.</param>
/// <param name="Notes">Notes for people by language, such as how to upload.</param>
public sealed record Preset(string Id, string Output, IReadOnlyDictionary<string, string> Names, PageUnit Unit, Size PageSize, double BleedMm, double SafeMarginMm, bool Spreads,
    double SpineBaseMm, double SpinePerPageMm, double CoverWrapMm, string? CoverTemplate, IReadOnlyDictionary<string, string> Notes)
{
    /// <summary>Its name in a language, else English, else its id.</summary>
    /// <param name="language">Such as <c>de</c>.</param>
    public string Name(string language) => Names.GetValueOrDefault(language) ?? Names.GetValueOrDefault("en") ?? Id;

    /// <summary>The spine width for a number of pages.</summary>
    /// <param name="pages">The pages of the book block.</param>
    public double SpineMm(int pages) => SpineBaseMm + SpinePerPageMm * pages;

    internal static Preset From(YamlMappingNode m)
    {
        var size = TemplateYaml.Map(m, "page_size");
        var spine = TemplateYaml.Map(m, "spine_mm");
        var cover = TemplateYaml.Map(m, "cover");
        return new Preset(
            TemplateYaml.Text(m, "id")!, TemplateYaml.Text(m, "output") ?? "photobook", TemplateYaml.Names(m, "name"),
            TemplateYaml.Text(m, "unit") == "px" ? PageUnit.Pixels : PageUnit.Millimetres,
            new Size(size is null ? 297 : TemplateYaml.Number(size, "width") ?? 297, size is null ? 210 : TemplateYaml.Number(size, "height") ?? 210),
            TemplateYaml.Number(m, "bleed_mm") ?? 0, TemplateYaml.Number(m, "safe_margin_mm") ?? 0, TemplateYaml.Bool(m, "spreads") ?? false,
            spine is null ? 0 : TemplateYaml.Number(spine, "base") ?? 0,
            spine is null ? cover is null ? 0 : TemplateYaml.Number(cover, "spine_mm_per_page") ?? 0 : TemplateYaml.Number(spine, "per_page") ?? 0,
            cover is null ? 0 : TemplateYaml.Number(cover, "wrap_mm") ?? 0, cover is null ? null : TemplateYaml.Text(cover, "template"), TemplateYaml.Names(m, "notes"));
    }
}
