using System.Globalization;
using Jourfin.Core;
using Jourfin.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Templates;

/// <summary>Where a template comes from; earlier wins (TEMPLATES.md §9).</summary>
public enum TemplateOrigin
{
    /// <summary>Copied into the open project, with its pinned version.</summary>
    Project,

    /// <summary>The user templates folder in the local app data.</summary>
    User,

    /// <summary>Shipped with Jourfin.</summary>
    BuiltIn,
}

/// <summary>A template package: its manifest and files, and where it was found.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind">Its kind: page, element, theme, map-style, map-tiles, preset, motion, transition.</param>
/// <param name="Version">Its version.</param>
/// <param name="Origin">Where it was found.</param>
/// <param name="Files">Its text files by path, <c>template.yaml</c> among them.</param>
public sealed record TemplatePackage(string Id, string Kind, int Version, TemplateOrigin Origin, IReadOnlyDictionary<string, string> Files)
{
    private YamlMappingNode? manifest;

    /// <summary>The parsed manifest.</summary>
    public YamlMappingNode Manifest => manifest ??= TemplateYaml.Parse(Files["template.yaml"]);

    /// <summary>The package as a project embeds it: everything but the gallery preview, which is made from the manifest.</summary>
    public EmbeddedTemplate ToEmbedded() => new(Id,
        Files.Where(f => f.Key != "preview.svg").OrderBy(f => f.Key == "template.yaml" ? 0 : 1).ThenBy(f => f.Key, StringComparer.Ordinal).Select(f => new TemplateFile(f.Key, f.Value)).ToValueList());

    /// <summary>A package from its files, or null when its manifest has no id or kind.</summary>
    /// <param name="files">The files by path.</param>
    /// <param name="origin">Where they come from.</param>
    public static TemplatePackage? From(IReadOnlyDictionary<string, string> files, TemplateOrigin origin)
    {
        if (!files.TryGetValue("template.yaml", out var text)) return null;
        YamlMappingNode root;
        try
        {
            root = TemplateYaml.Parse(text);
        }
        catch (YamlDotNet.Core.YamlException)
        {
            return null;
        }
        if (TemplateYaml.Text(root, "id") is not { } id || TemplateYaml.Text(root, "kind") is not { } kind) return null;
        var version = int.TryParse(TemplateYaml.Text(root, "version"), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;
        return new TemplatePackage(id, kind, version, origin, files) { manifest = root };
    }
}

/// <summary>
/// All templates Jourfin can use right now, in the order of TEMPLATES.md §9: the open project's copies, then the user
/// templates folder, then the built-in ones. Nothing else knows a template by name; renderer, editor and outputs ask
/// here.
/// </summary>
public sealed class TemplateCatalog
{
    private readonly IReadOnlyDictionary<string, TemplatePackage> project;
    private IReadOnlyDictionary<string, TemplatePackage> user;
    private readonly string? userFolder;

    /// <summary>A catalog.</summary>
    /// <param name="embedded">The open project's templates.</param>
    /// <param name="userFolder">The user templates folder, or null.</param>
    public TemplateCatalog(IEnumerable<EmbeddedTemplate>? embedded = null, string? userFolder = null)
    {
        project = (embedded ?? []).Select(e => TemplatePackage.From(e.Files.ToDictionary(f => f.Path, f => f.Text, StringComparer.Ordinal), TemplateOrigin.Project))
            .OfType<TemplatePackage>().GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        this.userFolder = userFolder;
        user = ReadFolder(userFolder);
    }

    /// <summary>Only the built-in templates.</summary>
    public static TemplateCatalog BuiltIn { get; } = new();

    /// <summary>The same catalog for another project's templates, sharing the user folder.</summary>
    /// <param name="embedded">That project's templates.</param>
    public TemplateCatalog For(IEnumerable<EmbeddedTemplate> embedded) => new(embedded, userFolder) { };

    /// <summary>Reads the user templates folder again, as when a file in it changed.</summary>
    public void Reload() => user = ReadFolder(userFolder);

    /// <summary>A template by id, from the first place that has it; null when none does.</summary>
    /// <param name="id">The id.</param>
    public TemplatePackage? Get(string id) =>
        project.GetValueOrDefault(id) ?? user.GetValueOrDefault(id) ?? BuiltInTemplates.Packages.GetValueOrDefault(id);

    /// <summary>A template by id, not counting the project's copy: what "Update template" would bring in.</summary>
    /// <param name="id">The id.</param>
    public TemplatePackage? Available(string id) => user.GetValueOrDefault(id) ?? BuiltInTemplates.Packages.GetValueOrDefault(id);

    /// <summary>Every template of a kind, each id once, by the precedence.</summary>
    /// <param name="kind">The kind, such as <c>page</c>.</param>
    public IReadOnlyList<TemplatePackage> All(string kind) =>
        [.. project.Values.Concat(user.Values).Concat(BuiltInTemplates.Packages.Values).Where(p => p.Kind == kind)
            .GroupBy(p => p.Id, StringComparer.Ordinal).Select(g => g.First()).OrderBy(p => p.Id, StringComparer.Ordinal)];

    /// <summary>A page or element template, parsed, or null.</summary>
    /// <param name="id">The id.</param>
    public PageTemplate? Page(string id) => Get(id) is { Kind: "page" or "element" } p ? PageTemplate.From(p) : null;

    /// <summary>A theme, or null.</summary>
    /// <param name="id">The id.</param>
    public Theme? Theme(string id) => Get(id) is { Kind: "theme" } p ? Templates.Theme.From(p.Manifest) : null;

    /// <summary>The theme a production uses, or the default theme.</summary>
    /// <param name="project">The project.</param>
    /// <param name="production">The production.</param>
    public Theme ThemeFor(Project project, Production production) =>
        (production.Theme is { } id && project.Themes.FirstOrDefault(t => t.Id == id)?.Template is { } template ? Theme(template) : null)
        ?? Theme("jourfin.themes.calm")!;

    /// <summary>A preset, or null.</summary>
    /// <param name="id">The id.</param>
    public Preset? Preset(string id) => Get(id) is { Kind: "preset" } p ? Templates.Preset.From(p.Manifest) : null;

    /// <summary>A map style, or null.</summary>
    /// <param name="id">The id.</param>
    public MapStyle? MapStyle(string id) => Get(id) is { Kind: "map-style" } p ? Templates.MapStyle.From(p.Manifest) : null;

    /// <summary>The packages in a folder of template folders, each with a <c>template.yaml</c>; text files only.</summary>
    /// <param name="folder">The folder, or null.</param>
    public static IReadOnlyDictionary<string, TemplatePackage> ReadFolder(string? folder)
    {
        var result = new Dictionary<string, TemplatePackage>(StringComparer.Ordinal);
        if (folder is null || !Directory.Exists(folder)) return result;
        foreach (var manifest in Directory.EnumerateFiles(folder, "template.yaml", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (ReadPackage(Path.GetDirectoryName(manifest)!, TemplateOrigin.User) is { } package) result.TryAdd(package.Id, package);
        }
        return result;
    }

    /// <summary>One package folder, or null when it is not one; files that are not text are left out.</summary>
    /// <param name="folder">The folder with <c>template.yaml</c>.</param>
    /// <param name="origin">Where it counts as coming from.</param>
    public static TemplatePackage? ReadPackage(string folder, TemplateOrigin origin)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                if (!TextExtensions.Contains(Path.GetExtension(file))) continue;
                files[Path.GetRelativePath(folder, file).Replace('\\', '/')] = File.ReadAllText(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return TemplatePackage.From(files, origin);
    }

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase) { ".yaml", ".yml", ".svg", ".md", ".txt" };
}

/// <summary>Small helpers over YamlDotNet's tree for manifests.</summary>
internal static class TemplateYaml
{
    public static YamlMappingNode Parse(string text)
    {
        var yaml = new YamlStream();
        using var reader = new StringReader(text);
        yaml.Load(reader);
        return yaml.Documents.Count > 0 && yaml.Documents[0].RootNode is YamlMappingNode root ? root : new YamlMappingNode();
    }

    public static YamlNode? Node(YamlMappingNode node, string key) => node.Children.TryGetValue(new YamlScalarNode(key), out var v) ? v : null;

    public static string? Text(YamlMappingNode node, string key) => Node(node, key) is YamlScalarNode s ? s.Value : null;

    public static double? Number(YamlMappingNode node, string key) =>
        Text(node, key) is { } t && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    public static bool? Bool(YamlMappingNode node, string key) => Text(node, key) switch { "true" => true, "false" => false, _ => null };

    public static YamlMappingNode? Map(YamlMappingNode node, string key) => Node(node, key) as YamlMappingNode;

    public static IReadOnlyList<YamlNode> List(YamlMappingNode node, string key) => Node(node, key) is YamlSequenceNode s ? [.. s.Children] : [];

    public static IReadOnlyDictionary<string, string> Names(YamlMappingNode node, string key) =>
        Map(node, key) is { } m ? m.Children.Where(c => c.Value is YamlScalarNode).ToDictionary(c => ((YamlScalarNode)c.Key).Value!, c => ((YamlScalarNode)c.Value).Value ?? "", StringComparer.Ordinal) : new Dictionary<string, string>();
}
