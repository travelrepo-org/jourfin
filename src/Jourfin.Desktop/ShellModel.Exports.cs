using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>
/// One export as the dialog shows it (JOURFIN_UX §9, OUTPUTS.md §5): the production, its options, the problems
/// <c>Prepare</c> finds for them, the estimated size, the target, and the run with progress and cancel.
/// </summary>
public sealed class ExportSession
{
    private readonly Exports exports;

    internal ExportSession(Exports exports, Production production, IOutputFormat format, string target, string language, IClock clock)
    {
        this.exports = exports;
        Production = production;
        Format = format;
        Target = target;
        Options = new OutputOptions { Language = language, Timestamp = clock.GetCurrentInstant() };
        Diagnostics = exports.Prepare(production.Id, Options);
    }

    /// <summary>The production.</summary>
    public Production Production { get; }

    /// <summary>The output that writes it.</summary>
    public IOutputFormat Format { get; }

    /// <summary>The options; changing them prepares again.</summary>
    public OutputOptions Options { get; private set; }

    /// <summary>The file to write.</summary>
    public string Target { get; set; }

    /// <summary>What <c>Prepare</c> found for the current options, errors first.</summary>
    public ValueList<Diagnostic> Diagnostics { get; private set; }

    /// <summary>Whether nothing blocks the export.</summary>
    public bool CanStart => Diagnostics.All(d => d.Severity != Severity.Error);

    /// <summary>Sets the options and prepares again.</summary>
    /// <param name="options">The options.</param>
    public void Change(OutputOptions options)
    {
        Options = options;
        Diagnostics = exports.Prepare(Production.Id, options);
    }

    /// <summary>
    /// A rough size: each photo's visible part at the output's resolution as a JPEG of about 0.25 bytes per pixel, plus
    /// fonts and vectors. Good enough to tell 20 MB from 2 GB.
    /// </summary>
    public long EstimatedBytes
    {
        get
        {
            var mmPerUnit = Production.Unit == PageUnit.Pixels ? 25.4 / 96 : 1;
            var inches = Production.Pages.SelectMany(p => p.Elements).OfType<MediaElement>().Where(e => e.Media is not null)
                .Sum(e => e.Frame.Width * mmPerUnit / 25.4 * (e.Frame.Height * mmPerUnit / 25.4));
            return (long)(inches * Options.Dpi * Options.Dpi * 0.25) + 200_000 + Production.Pages.Count * 20_000;
        }
    }

    /// <summary>Writes the export; a cancel leaves no file behind.</summary>
    /// <param name="progress">Pages done.</param>
    /// <param name="cancellation">Stops it.</param>
    public async Task<IReadOnlyList<string>> RunAsync(IProgress<OutputProgress>? progress, CancellationToken cancellation)
    {
        var outcome = await exports.ExportAsync(Production.Id, Options, Target, progress, force: false, cancellation);
        Diagnostics = outcome.Diagnostics;
        return outcome.Value ?? [];
    }
}

/// <summary>Exporting productions (T04): the outputs of the open project and the export dialog's session.</summary>
public sealed partial class ShellModel
{
    private Exports? exports;
    private ProjectWorkspace? exportsFor;

    /// <summary>The outputs of the open project, made when first needed and again for another project.</summary>
    public Exports? Exports
    {
        get
        {
            if (Workspace is not { } w) return null;
            if (exports is not null && exportsFor == w) return exports;
            exports?.Dispose();
            exports = new Exports(w, Cache, Decoder, Templates, OutputTiles);
            exportsFor = w;
            return exports;
        }
    }

    /// <summary>The production the export button exports: the one open in Pages, the selected one, else the first that can be exported.</summary>
    public Production? ExportableOutput
    {
        get
        {
            if (Workspace?.Document is not { } d || Exports is not { } e) return null;
            var preferred = CurrentOutput ?? (Selection is { Kind: "output" } s ? s.Id : null);
            return d.Productions.Where(p => e.For(p) is not null).OrderBy(p => p.Id.Value == preferred ? 0 : 1).FirstOrDefault();
        }
    }

    /// <summary>A new export session for a production, with the target next to the project file.</summary>
    /// <param name="production">The production.</param>
    public ExportSession? StartExport(Guid production)
    {
        if (Workspace is not { } w || Exports is not { } e || w.Document.Productions.FirstOrDefault(p => p.Id.Value == production) is not { } p || e.For(p) is not { } format) return null;
        var name = string.Concat(p.Title.Split(Path.GetInvalidFileNameChars())).Trim();
        var target = Path.Combine(Path.GetDirectoryName(w.Path) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), (name.Length == 0 ? "Jourfin" : name) + ".pdf");
        return new ExportSession(e, p, format, target, Strings.Language, Clock);
    }

    /// <summary>Opens the export dialog for a production, or the one <see cref="ExportableOutput"/> names.</summary>
    /// <param name="production">The production, or null.</param>
    public async Task ExportAsync(Guid? production = null)
    {
        if ((production ?? ExportableOutput?.Id.Value) is not { } id || StartExport(id) is not { } session) return;
        await SaveAsync();
        await Interaction.ExportAsync(session);
    }

    /// <summary>The preset editor (JOURFIN_UX §5).</summary>
    public Task PresetsAsync() => Interaction.PresetsAsync(this);

    private void DisposeExports()
    {
        exports?.Dispose();
        exports = null;
        exportsFor = null;
    }
}
