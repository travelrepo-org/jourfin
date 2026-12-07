using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using Jourfin.Outputs.PhotoBook;
using Jourfin.Rendering.Pages;
using Jourfin.Templates;

namespace Jourfin.Application.Outputs;

/// <summary>
/// The outputs of an open project (OUTPUTS.md §1, §5): the registry the export dialog, the CLI and the MCP server
/// enumerate, with the pictures, fonts and templates of the workspace.
/// </summary>
public sealed class Exports : IDisposable
{
    private readonly ProjectWorkspace workspace;
    private readonly MediaPictures pictures;
    private readonly TemplateCatalog templates;

    /// <summary>The outputs for a workspace.</summary>
    /// <param name="workspace">The open project.</param>
    /// <param name="cache">The local cache, for thumbnails and stills.</param>
    /// <param name="decoder">ffmpeg for stills, if there is one.</param>
    /// <param name="templates">The templates without the project's: built-in and the user's.</param>
    /// <param name="tiles">Vector tiles for street maps, or null for none.</param>
    public Exports(ProjectWorkspace workspace, IMediaCache cache, IVideoDecoder? decoder, TemplateCatalog templates, IOutputTiles? tiles = null)
    {
        this.workspace = workspace;
        this.templates = templates;
        Tiles = tiles;
        pictures = new MediaPictures(workspace, cache, decoder);
        Registry = new OutputRegistry(
        [
            new PhotoBookOutput(new PhotoBookServices
            {
                Templates = templates,
                Images = _ => pictures,
                OriginalAvailable = (_, item) => Available(item),
                Fonts = project => new FontLibrary(project.Fonts, hash => workspace.OpenAssetAsync(hash).GetAwaiter().GetResult()),
                VectorTiles = tiles,
            }),
        ]);
    }

    /// <summary>The pictures of the project's media, shared with the editor's canvas.</summary>
    public MediaPictures Pictures => pictures;

    /// <summary>The registered outputs.</summary>
    public OutputRegistry Registry { get; }

    /// <summary>The output a production exports with: the first that renders its kind.</summary>
    /// <param name="production">The production.</param>
    public IOutputFormat? For(Production production) => Registry.For(production.Kind).FirstOrDefault();

    /// <summary>What an export would report, cheap and without side effects.</summary>
    /// <param name="production">The production.</param>
    /// <param name="options">How it would be made.</param>
    public ValueList<Diagnostic> Prepare(Id<Production> production, OutputOptions options)
    {
        var p = workspace.Document.Productions.FirstOrDefault(x => x.Id == production);
        if (p is null || For(p) is not { } format) return [DiagnosticCodes.Error(DiagnosticCodes.NotFound, production.Value)];
        var found = format.Prepare(workspace.Document, production, options);
        // A changed original prints as it is now; the person should know before the export.
        var shown = p.Pages.SelectMany(x => x.Elements.OfType<MediaElement>()).Select(e => e.Media?.Value).ToHashSet();
        var changed = workspace.OriginalChecks.Where(d => d.Code == Originals.Changed && shown.Contains(d.Subject))
            .Select(d => Diagnostic.Warning("output.original-changed", d.Subject, "Diagnostic.Output.OriginalChanged", d.Arguments[0]));
        return [.. found, .. changed, .. StreetChecks(p)];
    }

    /// <summary>The vector tiles a production's street maps need, by map element.</summary>
    /// <param name="production">The production.</param>
    public IReadOnlyList<(Guid Map, IReadOnlyList<(int Zoom, int X, int Y)> Tiles)> StreetTiles(Production production)
    {
        var project = workspace.Document;
        var catalog = templates.For(project.Templates);
        var context = new PageRenderContext
        {
            Project = project,
            Production = production,
            Theme = catalog.ThemeFor(project, production),
            Templates = catalog,
            Images = pictures,
        };
        var maxZoom = Tiles?.MaxZoom ?? 14;
        var list = new List<(Guid, IReadOnlyList<(int, int, int)>)>();
        foreach (var page in production.Pages)
        {
            foreach (var map in page.Elements.OfType<MapElement>())
            {
                var tiles = PageRenderer.VectorTilesFor(context, page, map, maxZoom);
                if (tiles.Count > 0) list.Add((map.Id.Value, tiles));
            }
        }
        return list;
    }

    /// <summary>
    /// Street maps (T10): tiles missing while online maps for outputs are off (they print without streets), tiles that
    /// will be fetched, and an attribution another element covers.
    /// </summary>
    private IEnumerable<Diagnostic> StreetChecks(Production production)
    {
        var streets = StreetTiles(production);
        foreach (var (map, tiles) in streets)
        {
            var missing = tiles.Count(t => Tiles?.Has(t.Zoom, t.X, t.Y) != true);
            if (missing == 0) continue;
            var count = missing.ToString(System.Globalization.CultureInfo.InvariantCulture);
            yield return Tiles is { Allowed: true } on
                ? Diagnostic.Info("map.tiles-to-fetch", map, "Diagnostic.Map.TilesToFetch", count, on.Host)
                : Diagnostic.Warning("map.tiles-missing", map, "Diagnostic.Map.TilesMissing", count);
        }
        // The credit sits in the map's bottom right; whatever lies over it there hides it.
        var mapIds = streets.Select(x => x.Map).ToHashSet();
        foreach (var page in production.Pages)
        {
            for (var i = 0; i < page.Elements.Count; i++)
            {
                if (page.Elements[i] is not MapElement map || !mapIds.Contains(map.Id.Value)) continue;
                var mm = Jourfin.Templates.LayoutResolver.Millimetres(1, production.Unit);
                var (w, h) = (Math.Min(map.Frame.Width, 60 * mm), 4 * mm);
                var credit = new Rect(map.Frame.X + map.Frame.Width - w, map.Frame.Y + map.Frame.Height - h, w, h);
                if (page.Elements.Skip(i + 1).Any(e => e.Frame.X < credit.X + credit.Width && e.Frame.X + e.Frame.Width > credit.X && e.Frame.Y < credit.Y + credit.Height && e.Frame.Y + e.Frame.Height > credit.Y))
                {
                    yield return Diagnostic.Warning("map.attribution-covered", map.Id.Value, "Diagnostic.Map.AttributionCovered");
                }
            }
        }
    }

    /// <summary>The street map tiles, or null.</summary>
    public IOutputTiles? Tiles { get; }

    /// <summary>Exports a production; errors from <see cref="Prepare"/> stop it before anything is written.</summary>
    /// <param name="production">The production.</param>
    /// <param name="options">How it is made.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="progress">Pages done of how many.</param>
    /// <param name="force">Write even with errors.</param>
    /// <param name="cancellation">Stops it; no partial file is left.</param>
    public async Task<Outcome<IReadOnlyList<string>>> ExportAsync(Id<Production> production, OutputOptions options, string path, IProgress<OutputProgress>? progress = null, bool force = false, CancellationToken cancellation = default)
    {
        var found = Prepare(production, options);
        if (!force && found.Any(d => d.Severity == Severity.Error)) return new Outcome<IReadOnlyList<string>>(null, found);
        var target = workspace.Document.Productions.First(p => p.Id == production);
        var format = For(target)!;
        // Street maps: the tiles they need, fetched now if the person allowed it; otherwise they print without streets.
        if (Tiles is { Allowed: true } tiles)
        {
            var needed = StreetTiles(target).SelectMany(x => x.Tiles).Distinct().Where(t => !tiles.Has(t.Zoom, t.X, t.Y)).ToList();
            if (needed.Count > 0)
            {
                var failed = await tiles.FetchAsync(needed, null, cancellation);
                if (failed > 0) found = [.. found, Diagnostic.Warning("map.tiles-failed", production.Value, "Diagnostic.Map.TilesFailed", failed.ToString(System.Globalization.CultureInfo.InvariantCulture), tiles.Host)];
            }
        }
        var files = await format.RenderAsync(workspace.Document, production, options, new OutputTarget(Path.GetFullPath(path)), progress, cancellation);
        return new Outcome<IReadOnlyList<string>>(files, found);
    }

    private bool Available(MediaItem item)
    {
        if (item.Stored == StoredForm.Original) return true;
        using var stream = workspace.OpenOriginalAsync(item).GetAwaiter().GetResult();
        return stream is not null;
    }

    /// <inheritdoc />
    public void Dispose() => pictures.Dispose();
}
