using System.Security.Cryptography;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Model;

namespace Jourfin.Application.Media;

/// <summary>How a linked original stands against what was imported.</summary>
public enum OriginalState
{
    /// <summary>The same bytes as at import.</summary>
    Same,

    /// <summary>The file is there but its bytes changed (edited, cropped, painted on).</summary>
    Changed,

    /// <summary>The file is gone or its folder cannot be reached.</summary>
    Missing,

    /// <summary>Not checked: stored in the project, or on a server.</summary>
    Unknown,
}

/// <summary>
/// The originals of a linked project, checked against the hash each item was imported with (gap round after T09):
/// when the project opens, in the background, cheaply because the cache remembers the hash of a file whose size and
/// time did not change. A changed or missing original becomes a check in the bell, with "use the new version" and
/// "re-link" on the item; nothing changes in the project by itself.
/// </summary>
public static class Originals
{
    /// <summary>The code of a changed original.</summary>
    public const string Changed = "original.changed";

    /// <summary>The code of a missing original.</summary>
    public const string Missing = "original.missing";

    /// <summary>Where an item's original is expected now, for a folder source; null otherwise.</summary>
    /// <param name="project">The project.</param>
    /// <param name="item">The item.</param>
    public static string? PathOf(Project project, MediaItem item) =>
        item.Stored != StoredForm.Original && project.Sources.FirstOrDefault(s => s.Id == item.Source) is { Root: { } root, Kind: var kind } && kind == SourceKind.Folder && item.SourceRef is { } relative
            ? Path.GetFullPath(Path.Combine(root, relative)) : null;

    /// <summary>The state of one item's original.</summary>
    /// <param name="project">The project.</param>
    /// <param name="item">The item.</param>
    /// <param name="cache">The cache of known hashes.</param>
    /// <param name="cancellation">Stops it.</param>
    public static async Task<OriginalState> CheckAsync(Project project, MediaItem item, IMediaCache cache, CancellationToken cancellation = default)
    {
        if (PathOf(project, item) is not { } path) return OriginalState.Unknown;
        var file = new FileInfo(path);
        if (!file.Exists) return OriginalState.Missing;
        var modified = file.LastWriteTimeUtc.Ticks;
        var hash = cache.KnownHash(path, file.Length, modified);
        if (hash is null)
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
            hash = ContentHash.Sha256(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellation)));
            cache.RememberHash(path, file.Length, modified, hash);
        }
        return hash == item.Hash ? OriginalState.Same : OriginalState.Changed;
    }

    /// <summary>Checks every linked original and returns the checks for the bell.</summary>
    /// <param name="project">The project.</param>
    /// <param name="cache">The cache of known hashes.</param>
    /// <param name="cancellation">Stops it.</param>
    public static async Task<ValueList<Diagnostic>> CheckAllAsync(Project project, IMediaCache cache, CancellationToken cancellation = default)
    {
        var found = new List<Diagnostic>();
        foreach (var item in project.Library)
        {
            cancellation.ThrowIfCancellationRequested();
            OriginalState state;
            try
            {
                state = await CheckAsync(project, item, cache, cancellation);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                state = OriginalState.Missing;
            }
            var pages = project.UsedIn(item.Id).Count;
            if (state == OriginalState.Changed) found.Add(Diagnostic.Warning(Changed, item.Id.Value, "Diagnostic.OriginalChanged", item.Name, pages.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            if (state == OriginalState.Missing) found.Add(Diagnostic.Warning(Missing, item.Id.Value, "Diagnostic.OriginalMissing", item.Name, pages.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        return found.ToValueList();
    }

    /// <summary>
    /// "Use the new version": reads the changed original again and puts it in place, one undo step. False when it
    /// cannot be read.
    /// </summary>
    /// <param name="workspace">The project.</param>
    /// <param name="cache">The cache.</param>
    /// <param name="item">The item.</param>
    /// <param name="cancellation">Stops it.</param>
    public static async Task<bool> UseNewVersionAsync(ProjectWorkspace workspace, IMediaCache cache, MediaItem item, CancellationToken cancellation = default)
    {
        if (PathOf(workspace.Document, item) is not { } path || !File.Exists(path)) return false;
        if (await new MediaImport(workspace, cache).ReadAgainAsync(item, path, cancellation) is not { } fresh) return false;
        return workspace.Execute(new Core.Commands.ReplaceMediaContent(fresh)).Succeeded;
    }

    /// <summary>
    /// "Re-link": the item's original is this file now. It must lie in one of the project's folder sources; a file
    /// outside them brings its folder in as a new source. The new file's bytes are checked like any other.
    /// </summary>
    /// <param name="workspace">The project.</param>
    /// <param name="item">The item.</param>
    /// <param name="file">The file.</param>
    public static bool Relink(ProjectWorkspace workspace, MediaItem item, string file)
    {
        file = Path.GetFullPath(file);
        var source = workspace.Document.Sources.Where(s => s.Kind == SourceKind.Folder && s.Root is not null)
            .FirstOrDefault(s => file.StartsWith(Path.GetFullPath(s.Root!).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        var commands = new List<Core.Commands.DocumentCommand>();
        if (source is null)
        {
            var folder = Path.GetDirectoryName(file)!;
            source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Folder, Name = Path.GetFileName(folder), Root = folder };
            commands.Add(new Core.Commands.AddSource(source));
        }
        commands.Add(new Core.Commands.RelinkMedia(item.Id, source.Id, Path.GetRelativePath(source.Root!, file).Replace('\\', '/')));
        return workspace.Execute(commands.Count == 1 ? commands[0] : new Core.Commands.CommandGroup("Command.RelinkMedia", commands.ToValueList())).Succeeded;
    }
}
