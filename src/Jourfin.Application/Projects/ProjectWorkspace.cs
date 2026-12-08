using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using NodaTime;

namespace Jourfin.Application.Projects;

/// <summary>
/// An open project: the file, its lock, the command bus with undo and redo, and whether everything is saved. The
/// window, the command line and later the MCP server use it; it has no Avalonia. Every change goes through
/// <see cref="Bus"/>; <see cref="SaveAsync"/> writes the file atomically and keeps untouched documents as they were.
/// </summary>
public sealed class ProjectWorkspace : IDisposable
{
    private readonly IClock clock;
    private ProjectLock? held;
    private ProjectOrigin? origin;
    private Project saved;
    private readonly SemaphoreSlim saving = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ContentHash, string> assetFiles = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ContentHash, byte[]> assetBytes = new();

    private ProjectWorkspace(string path, Project document, ProjectOrigin? origin, ProjectLock? held, LockOwner? heldBy, bool readOnly, ValueList<Diagnostic> fileDiagnostics, IClock clock)
    {
        Path = path;
        // Fusion follows every change that touches times, tracks, trips or positions (GEO.md §5), and the templates the
        // productions use are copied into the project (PROJECT_FORMAT §5); both in the same undo step as the change.
        Bus = new CommandBus(document) { Follow = FollowChange };
        saved = document;
        this.origin = origin;
        this.held = held;
        HeldBy = heldBy;
        ReadOnly = readOnly || held is null;
        FileDiagnostics = fileDiagnostics;
        this.clock = clock;
        LastSaved = document.Manifest.Modified;
        Bus.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The project file.</summary>
    public string Path { get; }

    /// <summary>The command bus; every change goes through it.</summary>
    public CommandBus Bus { get; }

    /// <summary>Fusion of this workspace: its clocks, times and places, and the trip path for maps.</summary>
    public Jourfin.Application.Timeline.Fusion Fusion { get; } = new();

    /// <summary>The templates outside the project: the user templates folder and the built-in ones. The host sets the folder.</summary>
    public Jourfin.Templates.TemplateCatalog Templates { get; set; } = Jourfin.Templates.TemplateCatalog.BuiltIn;

    /// <summary>The templates as this project sees them: its own copies first.</summary>
    public Jourfin.Templates.TemplateCatalog ProjectTemplates => Templates.For(Document.Templates);

    private DocumentCommand? FollowChange(Project before, Project after)
    {
        var fused = Fusion.Follow(before, after);
        var then = fused is null ? after : fused.Apply(after).Document;
        var embedded = Jourfin.Application.Templates.PageLayouts.Embedding(Templates, then);
        return (fused, embedded) switch
        {
            (null, null) => null,
            ({ } f, null) => f,
            (null, { } e) => e,
            var (f, e) => new CommandGroup(f!.LabelKey, [f!, e!]) { Origin = CommandOrigin.Rebuild },
        };
    }

    /// <summary>The current document.</summary>
    public Project Document => Bus.Document;

    /// <summary>Whether this window may not write the file: another Jourfin has it open, or it needs a newer Jourfin.</summary>
    public bool ReadOnly { get; }

    /// <summary>Who holds the file open for writing, when that is why it is read-only.</summary>
    public LockOwner? HeldBy { get; }

    /// <summary>What reading the file reported, such as features of a newer Jourfin.</summary>
    public ValueList<Diagnostic> FileDiagnostics { get; }

    /// <summary>Whether there are changes not saved yet.</summary>
    public bool Dirty => !ReferenceEquals(Bus.Document, saved) && Bus.Document != saved;

    /// <summary>Whether a save is running.</summary>
    public bool Saving { get; private set; }

    /// <summary>When the file was last saved.</summary>
    public Instant LastSaved { get; private set; }

    /// <summary>The file's size in bytes, as last saved.</summary>
    public long FileSize => File.Exists(Path) ? new FileInfo(Path).Length : 0;

    /// <summary>Raised after a change, an undo, a redo or a save.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// What to check in the project: reading problems and the semantic checks of the current document. Assets are
    /// checked by <c>jourfin validate</c> and on export; here the document's own references count.
    /// </summary>
    public ValueList<Diagnostic> Problems()
    {
        var present = Document.Library.Select(m => m.Hash)
            .Concat(Document.Library.Where(m => m.Motion is not null).Select(m => m.Motion!.Hash))
            .Concat(Document.Recordings.Where(r => r.Original is not null).Select(r => r.Original!))
            .Concat(Document.Fonts.Select(f => f.File)).ToHashSet();
        return [.. FileDiagnostics, .. Semantics.Check(Document, present), .. Timeline.Fusion.Checks(Document), .. OriginalChecks.Where(d => Document.Library.Any(m => m.Id.Value == d.Subject))];
    }

    /// <summary>What the last check of linked originals found (<see cref="Media.Originals"/>); set by the host.</summary>
    public ValueList<Diagnostic> OriginalChecks { get; set; } = [];

    /// <summary>Opens a project. A file another Jourfin has open is opened read-only with the owner named.</summary>
    /// <param name="path">The file.</param>
    /// <param name="clock">The clock for the lock.</param>
    /// <param name="takeOverStale">Whether to take over a lock whose process is gone.</param>
    /// <param name="cancellation">Stops the read.</param>
    public static async Task<Outcome<ProjectWorkspace>> OpenAsync(string path, IClock clock, bool takeOverStale = false, CancellationToken cancellation = default)
    {
        path = System.IO.Path.GetFullPath(path);
        OpenedProject opened;
        try
        {
            opened = await ProjectFile.OpenAsync(path, cancellation);
        }
        catch (ProjectFileException e)
        {
            return Outcome<ProjectWorkspace>.Fail(e.Diagnostic);
        }
        var (lockHandle, heldBy, _) = opened.ReadOnly ? (null, null, false) : ProjectLock.TryAcquire(path, clock.GetCurrentInstant(), takeOverStale);
        var diagnostics = opened.Diagnostics;
        if (lockHandle is null && heldBy is not null)
        {
            diagnostics = diagnostics.Add(Diagnostic.Warning(ProjectCodes.Locked, opened.Document.Id.Value, ProjectCodes.Key(ProjectCodes.Locked),
                System.IO.Path.GetFileName(path), heldBy.Host, heldBy.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        return Outcome<ProjectWorkspace>.Ok(new ProjectWorkspace(path, opened.Document, opened.Origin, lockHandle, heldBy, opened.ReadOnly, diagnostics, clock));
    }

    /// <summary>Creates a project file and opens it.</summary>
    /// <param name="path">The new file; nothing is overwritten.</param>
    /// <param name="title">The project's name.</param>
    /// <param name="mode">The storage mode the user chose.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="cancellation">Stops the creation.</param>
    public static async Task<Outcome<ProjectWorkspace>> CreateAsync(string path, string title, StorageMode mode, IClock clock, CancellationToken cancellation = default)
    {
        var created = await new CreateProjectUseCase(clock).RunAsync(path, title, mode, cancellation);
        if (!created.Succeeded) return new Outcome<ProjectWorkspace>(null, created.Diagnostics);
        return await OpenAsync(path, clock, cancellation: cancellation);
    }

    /// <summary>Runs a command. A read-only workspace refuses every change.</summary>
    /// <param name="command">The command.</param>
    public CommandResult Execute(DocumentCommand command) =>
        ReadOnly ? new CommandResult(false, [Diagnostic.Error(ProjectCodes.ReadOnly, Document.Id.Value, ProjectCodes.Key(ProjectCodes.ReadOnly))]) : Bus.Execute(command);

    /// <summary>Saves the current document atomically. Does nothing when read-only or when nothing changed.</summary>
    /// <param name="cancellation">Stops the save; the previous file stays.</param>
    public async Task SaveAsync(CancellationToken cancellation = default)
    {
        if (ReadOnly) return;
        await saving.WaitAsync(cancellation);
        try
        {
            var document = Bus.Document;
            if (ReferenceEquals(document, saved) || document == saved) return;
            Saving = true;
            Changed?.Invoke(this, EventArgs.Empty);
            var result = await ProjectFile.SaveAsync(document, Path, new SaveOptions { Origin = origin, Now = clock.GetCurrentInstant(), Assets = new FileAssets(assetFiles, assetBytes) }, cancellation);
            origin = result.Origin;
            saved = document;
            LastSaved = result.Document.Manifest.Modified;
        }
        finally
        {
            Saving = false;
            saving.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Tells the next save where the bytes of a new asset are, such as an imported photo's file.</summary>
    /// <param name="hash">The asset's hash.</param>
    /// <param name="path">A file with exactly those bytes.</param>
    public void RegisterAsset(ContentHash hash, string path) => assetFiles[hash] = path;

    /// <summary>
    /// Tells the next save the bytes of a new asset that exists only in memory, such as the GPX written for the range
    /// taken from a long history. Kept until the project is closed.
    /// </summary>
    /// <param name="hash">The asset's hash.</param>
    /// <param name="bytes">Exactly those bytes.</param>
    public void RegisterAsset(ContentHash hash, byte[] bytes) => assetBytes[hash] = bytes;

    /// <summary>
    /// Opens an item's original wherever it is: a file just imported, the project file (portable), or the source's
    /// folder (linked). Null when it cannot be found, such as a linked folder that moved.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="cancellation">Stops it.</param>
    public Task<Stream?> OpenOriginalAsync(MediaItem item, CancellationToken cancellation = default) => Task.Run<Stream?>(() =>
    {
        if (assetFiles.TryGetValue(item.Hash, out var file) && File.Exists(file)) return File.OpenRead(file);
        if (item.Stored == StoredForm.Original && File.Exists(Path) && ProjectFile.OpenAsset(Path, item.Hash) is { } stored) return stored;
        if (Document.Sources.FirstOrDefault(s => s.Id == item.Source) is { } source && item.SourceRef is { } relative)
        {
            if (source.Root is { } root)
            {
                var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relative));
                if (File.Exists(path)) return File.OpenRead(path);
            }
            else if (OpenFromServer is { } open)
            {
                // A linked item on a server: its original is downloaded when it is needed, such as for print.
                try
                {
                    return open(source, relative, cancellation).GetAwaiter().GetResult();
                }
                catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }
        }
        return null;
    }, cancellation);

    /// <summary>Opens an original on a server source (Immich) by its reference; set by the host, null without servers.</summary>
    public Func<MediaSource, string, CancellationToken, Task<Stream?>>? OpenFromServer { get; set; }

    /// <summary>Opens an asset by its hash: registered just now, or stored in the project file. Null when it is in neither.</summary>
    /// <param name="hash">The asset's hash.</param>
    /// <param name="cancellation">Stops it.</param>
    public Task<Stream?> OpenAssetAsync(ContentHash hash, CancellationToken cancellation = default) => Task.Run<Stream?>(() =>
        assetBytes.TryGetValue(hash, out var bytes) ? new MemoryStream(bytes, writable: false)
        : assetFiles.TryGetValue(hash, out var file) && File.Exists(file) ? File.OpenRead(file)
        : File.Exists(Path) ? ProjectFile.OpenAsset(Path, hash) : null, cancellation);

    private sealed class FileAssets(System.Collections.Concurrent.ConcurrentDictionary<ContentHash, string> files, System.Collections.Concurrent.ConcurrentDictionary<ContentHash, byte[]> bytes) : IAssetProvider
    {
        public Stream? Open(ContentHash hash) =>
            bytes.TryGetValue(hash, out var b) ? new MemoryStream(b, writable: false)
            : files.TryGetValue(hash, out var path) && File.Exists(path) ? File.OpenRead(path) : null;
    }

    /// <summary>Releases the lock. Save first; unsaved changes are lost.</summary>
    public void Dispose()
    {
        held?.Dispose();
        held = null;
        saving.Dispose();
    }
}
