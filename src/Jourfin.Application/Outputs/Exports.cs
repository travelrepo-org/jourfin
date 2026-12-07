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

    /// <summary>The outputs for a workspace.</summary>
    /// <param name="workspace">The open project.</param>
    /// <param name="cache">The local cache, for thumbnails and stills.</param>
    /// <param name="decoder">ffmpeg for stills, if there is one.</param>
    /// <param name="templates">The templates without the project's: built-in and the user's.</param>
    public Exports(ProjectWorkspace workspace, IMediaCache cache, IVideoDecoder? decoder, TemplateCatalog templates)
    {
        this.workspace = workspace;
        pictures = new MediaPictures(workspace, cache, decoder);
        Registry = new OutputRegistry(
        [
            new PhotoBookOutput(new PhotoBookServices
            {
                Templates = templates,
                Images = _ => pictures,
                OriginalAvailable = (_, item) => Available(item),
                Fonts = project => new FontLibrary(project.Fonts, hash => workspace.OpenAssetAsync(hash).GetAwaiter().GetResult()),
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
        return [.. found, .. changed];
    }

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
        var format = For(workspace.Document.Productions.First(p => p.Id == production))!;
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
