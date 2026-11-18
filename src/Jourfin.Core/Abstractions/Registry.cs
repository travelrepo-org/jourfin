using Jourfin.Core.Model;

namespace Jourfin.Core.Abstractions;

/// <summary>
/// The implementations a client has. Composition roots (desktop, command line, MCP server) fill it; Core and
/// the libraries look things up here and never construct implementations themselves.
/// </summary>
public sealed class Registry
{
    private readonly List<IOutputFormat> _outputs = [];
    private readonly List<IMediaSource> _sources = [];
    private readonly List<IMapStyle> _mapStyles = [];
    private readonly List<ITemplateCatalog> _templates = [];

    /// <summary>Output formats, in the order they were added.</summary>
    public IReadOnlyList<IOutputFormat> OutputFormats => _outputs;

    /// <summary>Media sources.</summary>
    public IReadOnlyList<IMediaSource> MediaSources => _sources;

    /// <summary>Map styles.</summary>
    public IReadOnlyList<IMapStyle> MapStyles => _mapStyles;

    /// <summary>Template catalogues, searched in order: project, user, built in.</summary>
    public IReadOnlyList<ITemplateCatalog> TemplateCatalogs => _templates;

    /// <summary>The trip reader, when the client has one.</summary>
    public ITripSource? Trips { get; set; }

    /// <summary>People on photos, when a provider is configured.</summary>
    public IPeopleProvider? People { get; set; }

    /// <summary>Offline place names, when bundled.</summary>
    public IGazetteer? Gazetteer { get; set; }

    /// <summary>The video decoder, when available.</summary>
    public IVideoDecoder? VideoDecoder { get; set; }

    /// <summary>The video encoder, when available.</summary>
    public IVideoEncoder? VideoEncoder { get; set; }

    /// <summary>Adds an output format. Ids are unique.</summary>
    /// <param name="format">The format.</param>
    public Registry Add(IOutputFormat format) => Unique(_outputs, format, f => f.Id);

    /// <summary>Adds a media source. Kinds are unique.</summary>
    /// <param name="source">The source.</param>
    public Registry Add(IMediaSource source) => Unique(_sources, source, s => s.Kind.Value);

    /// <summary>Adds a map style. Ids are unique.</summary>
    /// <param name="style">The style.</param>
    public Registry Add(IMapStyle style) => Unique(_mapStyles, style, s => s.Id);

    /// <summary>Adds a template catalogue after the ones already added.</summary>
    /// <param name="catalog">The catalogue.</param>
    public Registry Add(ITemplateCatalog catalog)
    {
        _templates.Add(catalog);
        return this;
    }

    /// <summary>The formats that render a production kind.</summary>
    /// <param name="kind">The kind.</param>
    public IEnumerable<IOutputFormat> FormatsFor(ProductionKind kind) => _outputs.Where(f => f.Kinds.Contains(kind));

    /// <summary>The source for a kind, or null.</summary>
    /// <param name="kind">The kind.</param>
    public IMediaSource? SourceFor(SourceKind kind) => _sources.FirstOrDefault(s => s.Kind == kind);

    /// <summary>A template by id from the first catalogue that has it, or null.</summary>
    /// <param name="id">The template's id.</param>
    public TemplateInfo? FindTemplate(string id) => _templates.Select(c => c.Find(id)).FirstOrDefault(t => t is not null);

    private Registry Unique<T>(List<T> list, T item, Func<T, string> key)
    {
        if (list.Any(x => key(x) == key(item))) throw new ArgumentException($"'{key(item)}' is registered already.", nameof(item));
        list.Add(item);
        return this;
    }
}
