using Jourfin.Application.Media;
using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using Jourfin.Media;
using Jourfin.Templates;

namespace Jourfin.Mcp;

/// <summary>
/// Where the tools' commands go (mcp.md §2): the running app, which shows and undoes them, or the file itself when no
/// window has it open. The tools never see the difference except in <see cref="Mode"/>.
/// </summary>
public interface IProjectHost
{
    /// <summary><c>attached</c> or <c>headless</c>.</summary>
    string Mode { get; }

    /// <summary>The project file.</summary>
    string Path { get; }

    /// <summary>The document as it is now.</summary>
    Project Document { get; }

    /// <summary>Whether there are unsaved changes.</summary>
    bool Dirty { get; }

    /// <summary>The templates as the project sees them.</summary>
    TemplateCatalog Templates { get; }

    /// <summary>The outputs of the project.</summary>
    Exports Exports { get; }

    /// <summary>The local cache of thumbnails and stills.</summary>
    IMediaCache Cache { get; }

    /// <summary>The source catalogue.</summary>
    ICatalogStore Catalog { get; }

    /// <summary>What reads a source.</summary>
    IMediaSource ReaderFor(MediaSource source);

    /// <summary>ffmpeg, if there is one.</summary>
    FfmpegDecoder? Decoder { get; }

    /// <summary>Built tracks.</summary>
    BuiltTrack Built(Track track);

    /// <summary>Runs a command as the assistant's: validated, applied, shown, undoable; saved at once when headless outside a batch.</summary>
    Task<CommandResult> RunAsync(DocumentCommand command);

    /// <summary>Runs work that needs the workspace itself, such as an import, where the project lives.</summary>
    Task<T> OnWorkspaceAsync<T>(Func<ProjectWorkspace, Task<T>> work);

    /// <summary>Saves the project.</summary>
    Task SaveAsync();

    /// <summary>Starts one undo step for several calls.</summary>
    /// <param name="labelKey">Its label's string key.</param>
    void BeginChanges(string labelKey);

    /// <summary>Ends the step; headless, the project is saved.</summary>
    Task EndChangesAsync();
}

/// <summary>
/// The headless host: the server has the file to itself, applies commands in memory and saves atomically after each
/// writing call, or once at the end of a batch.
/// </summary>
public sealed class HeadlessHost : IProjectHost, IDisposable
{
    private readonly ProjectWorkspace workspace;
    private readonly Func<MediaSource, IMediaSource> readers;
    private readonly Dictionary<string, BuiltTrack> tracks = [];
    private IDisposable? batch;

    /// <summary>A host for an opened workspace.</summary>
    /// <param name="workspace">The project, opened by the server.</param>
    /// <param name="cache">The local cache.</param>
    /// <param name="catalog">The source catalogue.</param>
    /// <param name="templates">The templates without the project's.</param>
    /// <param name="readers">What reads each source.</param>
    /// <param name="decoder">ffmpeg, if found.</param>
    public HeadlessHost(ProjectWorkspace workspace, IMediaCache cache, ICatalogStore catalog, TemplateCatalog templates, Func<MediaSource, IMediaSource> readers, FfmpegDecoder? decoder)
    {
        this.workspace = workspace;
        this.readers = readers;
        Cache = cache;
        Catalog = catalog;
        Decoder = decoder;
        workspace.Templates = templates;
        TemplatesBase = templates;
        Exports = new Exports(workspace, cache, decoder, templates);
        workspace.OpenFromServer = async (source, reference, ct) =>
            Jourfin.Application.Media.ServerImport.Cached(cache.Downloads, source, reference) is { } copy ? File.OpenRead(copy)
            : readers(source) is IServerSource server ? await server.OpenAsync(source, reference, ct) : null;
    }

    private TemplateCatalog TemplatesBase { get; }

    /// <inheritdoc />
    public string Mode => "headless";

    /// <inheritdoc />
    public string Path => workspace.Path;

    /// <inheritdoc />
    public Project Document => workspace.Document;

    /// <inheritdoc />
    public bool Dirty => workspace.Dirty;

    /// <inheritdoc />
    public TemplateCatalog Templates => TemplatesBase.For(workspace.Document.Templates);

    /// <inheritdoc />
    public Exports Exports { get; }

    /// <inheritdoc />
    public IMediaCache Cache { get; }

    /// <inheritdoc />
    public ICatalogStore Catalog { get; }

    /// <inheritdoc />
    public FfmpegDecoder? Decoder { get; }

    /// <inheritdoc />
    public IMediaSource ReaderFor(MediaSource source) => readers(source);

    /// <inheritdoc />
    public BuiltTrack Built(Track track)
    {
        var key = TrackBuilder.Key(track, workspace.Document);
        return tracks.TryGetValue(key, out var b) ? b : tracks[key] = TrackBuilder.Instance.Build(track, workspace.Document);
    }

    /// <inheritdoc />
    public async Task<CommandResult> RunAsync(DocumentCommand command)
    {
        var result = workspace.Execute(command with { Origin = CommandOrigin.Assistant });
        if (result.Succeeded && batch is null) await workspace.SaveAsync();
        return result;
    }

    /// <inheritdoc />
    public async Task<T> OnWorkspaceAsync<T>(Func<ProjectWorkspace, Task<T>> work)
    {
        var result = await work(workspace);
        if (batch is null && workspace.Dirty) await workspace.SaveAsync();
        return result;
    }

    /// <inheritdoc />
    public Task SaveAsync() => workspace.SaveAsync();

    /// <inheritdoc />
    public void BeginChanges(string labelKey) => batch ??= workspace.Bus.BeginGroup(labelKey);

    /// <inheritdoc />
    public async Task EndChangesAsync()
    {
        batch?.Dispose();
        batch = null;
        if (workspace.Dirty) await workspace.SaveAsync();
    }

    /// <summary>Whether the file was handed to a Jourfin window; this host serves nothing more.</summary>
    public bool Released { get; private set; }

    /// <summary>
    /// Hands the file to a window that opens it (mcp.md §2): closes an open group of changes, saves what is not saved
    /// and lets go of the file and its lock. Afterwards the server forwards every call to the window.
    /// </summary>
    public async Task ReleaseAsync()
    {
        if (Released) return;
        batch?.Dispose();
        batch = null;
        if (workspace.Dirty && !workspace.ReadOnly) await workspace.SaveAsync();
        Released = true;
        Exports.Dispose();
        workspace.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Released) return;
        batch?.Dispose();
        Exports.Dispose();
        workspace.Dispose();
    }
}
