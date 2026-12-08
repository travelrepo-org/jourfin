using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Jourfin.Core;

namespace Jourfin.Templates;

/// <summary>
/// Preset files as the preset editor writes them (TEMPLATES.md §6, JOURFIN_UX §5): one package folder with a
/// <c>template.yaml</c> in the user templates folder, offered in every project. Importing copies a preset file in after
/// checking it; exporting writes the file to share.
/// </summary>
public static partial class PresetFiles
{
    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotId();

    /// <summary>An id for a preset someone names, such as <c>user.presets.my-print-shop-a4</c>.</summary>
    /// <param name="name">The name.</param>
    public static string IdFor(string name)
    {
        var slug = NotId().Replace(name.ToLowerInvariant().Replace("ß", "ss", StringComparison.Ordinal).Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).Aggregate("", (a, c) => a + c), "-").Trim('-');
        return "user.presets." + (slug.Length == 0 ? "preset" : slug);
    }

    /// <summary>The preset as a <c>template.yaml</c>.</summary>
    /// <param name="preset">The preset.</param>
    public static string Yaml(Preset preset)
    {
        static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        static string Q(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        static string Map(IReadOnlyDictionary<string, string> m) => "{" + string.Join(", ", m.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}: {Q(p.Value)}")) + "}";
        var b = new StringBuilder();
        b.Append("# Made with Jourfin's preset editor (docs/TEMPLATES.md §6).\n");
        b.Append(CultureInfo.InvariantCulture, $"id: {preset.Id}\nkind: preset\nversion: 1\noutput: {preset.Output}\n");
        b.Append(CultureInfo.InvariantCulture, $"name: {Map(preset.Names)}\n");
        b.Append(CultureInfo.InvariantCulture, $"unit: {(preset.Unit == PageUnit.Pixels ? "px" : "mm")}\n");
        b.Append(CultureInfo.InvariantCulture, $"page_size: {{width: {N(preset.PageSize.Width)}, height: {N(preset.PageSize.Height)}}}\n");
        b.Append(CultureInfo.InvariantCulture, $"bleed_mm: {N(preset.BleedMm)}\nsafe_margin_mm: {N(preset.SafeMarginMm)}\nspreads: {(preset.Spreads ? "true" : "false")}\n");
        if (preset.SpineBaseMm > 0 || preset.SpinePerPageMm > 0) b.Append(CultureInfo.InvariantCulture, $"spine_mm: {{base: {N(preset.SpineBaseMm)}, per_page: {N(preset.SpinePerPageMm)}}}\n");
        if (preset.CoverTemplate is not null || preset.CoverWrapMm > 0)
        {
            b.Append(CultureInfo.InvariantCulture, $"cover: {{wrap_mm: {N(preset.CoverWrapMm)}{(preset.CoverTemplate is { } t ? ", template: " + t : "")}}}\n");
        }
        if (preset.Notes.Count > 0) b.Append(CultureInfo.InvariantCulture, $"notes: {Map(preset.Notes)}\n");
        return b.ToString();
    }

    /// <summary>What is wrong with a preset before it is saved: a stable code per problem, empty when it is fine.</summary>
    /// <param name="preset">The preset.</param>
    public static IReadOnlyList<string> Check(Preset preset)
    {
        var found = new List<string>();
        if (preset.Names.Values.All(string.IsNullOrWhiteSpace)) found.Add("preset.name");
        if (preset.PageSize.Width is < 50 or > 2000 || preset.PageSize.Height is < 50 or > 2000) found.Add("preset.size");
        if (preset.BleedMm is < 0 or > 20) found.Add("preset.bleed");
        if (preset.SafeMarginMm < 0 || preset.SafeMarginMm * 2 >= Math.Min(preset.PageSize.Width, preset.PageSize.Height)) found.Add("preset.safe-margin");
        if (preset.SpineBaseMm is < 0 or > 100 || preset.SpinePerPageMm is < 0 or > 2) found.Add("preset.spine");
        if (preset.CoverWrapMm is < 0 or > 50) found.Add("preset.wrap");
        return found;
    }

    /// <summary>Saves a preset into the user templates folder, replacing one with its id.</summary>
    /// <param name="folder">The user templates folder.</param>
    /// <param name="preset">The preset.</param>
    /// <returns>The file written.</returns>
    public static string Save(string folder, Preset preset)
    {
        var dir = Path.Combine(folder, preset.Id);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "template.yaml");
        var temp = file + ".tmp";
        File.WriteAllText(temp, Yaml(preset), new UTF8Encoding(false));
        File.Move(temp, file, overwrite: true);
        return file;
    }

    /// <summary>Removes a preset the person made; built-in ones cannot be removed.</summary>
    /// <param name="folder">The user templates folder.</param>
    /// <param name="id">The preset's id.</param>
    public static bool Remove(string folder, string id)
    {
        var dir = Path.Combine(folder, id);
        if (!id.StartsWith("user.", StringComparison.Ordinal) || !File.Exists(Path.Combine(dir, "template.yaml"))) return false;
        Directory.Delete(dir, recursive: true);
        return true;
    }

    /// <summary>Reads a shared preset file and saves it into the user templates folder; null with the problem when it is not a preset.</summary>
    /// <param name="folder">The user templates folder.</param>
    /// <param name="file">A <c>template.yaml</c> or another YAML file of a preset.</param>
    public static (Preset? Preset, string? Problem) Import(string folder, string file)
    {
        string text;
        try
        {
            text = File.ReadAllText(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, "preset.unreadable");
        }
        if (TemplatePackage.From(new Dictionary<string, string> { ["template.yaml"] = text }, TemplateOrigin.User) is not { Kind: "preset" } package) return (null, "preset.not-a-preset");
        var preset = Preset.From(package.Manifest);
        if (preset.Id.StartsWith("jourfin.", StringComparison.Ordinal)) preset = preset with { Id = IdFor(preset.Name("en")) };
        if (Check(preset).Count > 0) return (null, Check(preset)[0]);
        Save(folder, preset);
        return (preset, null);
    }
}
