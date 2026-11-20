using System.Collections.Concurrent;
using System.Security.Cryptography;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Media;

namespace Jourfin.Application.Media;

/// <summary>A file Jourfin was asked to import and has not finished, so an import continues after a restart.</summary>
/// <param name="Project">The project file.</param>
/// <param name="Path">The file to import.</param>
/// <param name="Source">The source it belongs to.</param>
public sealed record PendingImport(string Project, string Path, Guid Source);

/// <summary>The local media cache as the import needs it; <c>MediaCache</c> in Jourfin.Infrastructure implements it.</summary>
public interface IMediaCache
{
    /// <summary>Where a thumbnail lives.</summary>
    /// <param name="hash">The original's hash.</param>
    /// <param name="size">Its longest side.</param>
    string ThumbnailPath(ContentHash hash, int size);

    /// <summary>Whether a thumbnail exists.</summary>
    /// <param name="hash">The original's hash.</param>
    /// <param name="size">Its longest side.</param>
    bool HasThumbnail(ContentHash hash, int size);

    /// <summary>Stores a thumbnail.</summary>
    /// <param name="hash">The original's hash.</param>
    /// <param name="size">Its longest side.</param>
    /// <param name="jpeg">The JPEG.</param>
    void PutThumbnail(ContentHash hash, int size, byte[] jpeg);

    /// <summary>The hash of an unchanged file read before.</summary>
    /// <param name="path">The file.</param>
    /// <param name="size">Its size.</param>
    /// <param name="modified">Its time in ticks.</param>
    ContentHash? KnownHash(string path, long size, long modified);

    /// <summary>Remembers a file's hash.</summary>
    /// <param name="path">The file.</param>
    /// <param name="size">Its size.</param>
    /// <param name="modified">Its time in ticks.</param>
    /// <param name="hash">Its hash.</param>
    void RememberHash(string path, long size, long modified, ContentHash hash);

    /// <summary>Records files still to import.</summary>
    /// <param name="items">The files.</param>
    void AddPending(IEnumerable<PendingImport> items);

    /// <summary>Marks files as done.</summary>
    /// <param name="project">The project.</param>
    /// <param name="paths">The files.</param>
    void RemovePending(string project, IEnumerable<string> paths);

    /// <summary>Files of a project still to import.</summary>
    /// <param name="project">The project.</param>
    IReadOnlyList<PendingImport> Pending(string project);
}

/// <summary>How an import is going.</summary>
/// <param name="Done">Files handled.</param>
/// <param name="Total">Files to handle.</param>
public readonly record struct ImportProgress(int Done, int Total);

/// <summary>What an import did.</summary>
/// <param name="Added">Items added to the library.</param>
/// <param name="Duplicates">Files whose bytes were already in the library or the import.</param>
/// <param name="Skipped">Files that are no photo or video.</param>
/// <param name="RawHints">Raw 360° files that need exporting from the camera's app first.</param>
/// <param name="Failed">Files that could not be read, with the reason.</param>
public sealed record ImportResult(int Added, int Duplicates, int Skipped, IReadOnlyList<string> RawHints, IReadOnlyList<(string Path, string Reason)> Failed);

/// <summary>
/// Brings photos and videos into a project (docs/tasks/0.2/T02): reads each file once, hashes it, reads its
/// metadata, makes its thumbnails, and adds what is new as one undoable step. The same bytes twice are one item.
/// Portable projects store originals in the file; linked projects reference a folder source's files and store
/// only what was added by hand (OPEN_QUESTIONS #23). Runs in parallel, cancellable, and continues after a restart.
/// </summary>
/// <param name="workspace">The open project.</param>
/// <param name="cache">The local cache.</param>
public sealed class MediaImport(ProjectWorkspace workspace, IMediaCache cache)
{
    /// <summary>
    /// Imports files and folders (whose photos and videos are taken recursively) into a source; files that were
    /// pending from an earlier, interrupted import of this project are taken along.
    /// </summary>
    /// <param name="paths">Files or folders.</param>
    /// <param name="source">The source they belong to; "Added files" when null.</param>
    /// <param name="progress">Progress.</param>
    /// <param name="cancellation">Stops the import; what was read stays in the cache and continues next time.</param>
    public async Task<ImportResult> ImportAsync(IEnumerable<string> paths, Id<MediaSource>? source = null, IProgress<ImportProgress>? progress = null, CancellationToken cancellation = default)
    {
        var document = workspace.Document;
        var target = source is { } s ? document.Sources.First(x => x.Id == s) : document.Sources.First(x => x.Kind == SourceKind.Added);
        var files = new List<string>();
        var raw = new List<string>();
        var skipped = 0;
        foreach (var path in paths.Select(Path.GetFullPath))
        {
            IEnumerable<string> found = Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }).Order(StringComparer.Ordinal)
                : File.Exists(path) ? [path] : [];
            foreach (var file in found)
            {
                if (MediaTypes.IsMedia(file)) files.Add(file);
                else if (MediaTypes.Raw360.Contains(Path.GetExtension(file))) raw.Add(file);
                else skipped++;
            }
        }
        cache.AddPending(files.Select(f => new PendingImport(workspace.Path, f, target.Id.Value)));
        var pending = cache.Pending(workspace.Path).Where(p => p.Source == target.Id.Value).Select(p => p.Path).Except(files).Where(File.Exists);
        files = [.. files.Concat(pending).Distinct()];

        var known = document.Library.Select(m => m.Hash).ToHashSet();
        var read = new ConcurrentDictionary<string, MediaItem>();
        var failed = new ConcurrentBag<(string, string)>();
        var done = 0;
        await Parallel.ForEachAsync(files, new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, (file, ct) =>
        {
            try
            {
                if (Read(file, target, ct) is { } item) read[file] = item;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                failed.Add((file, e.Message));
            }
            progress?.Report(new ImportProgress(Interlocked.Increment(ref done), files.Count));
            return ValueTask.CompletedTask;
        });

        var added = new List<MediaItem>();
        var duplicates = 0;
        foreach (var file in files)
        {
            if (!read.TryGetValue(file, out var item)) continue;
            if (!known.Add(item.Hash))
            {
                duplicates++;
                continue;
            }
            added.Add(item);
            if (item.Stored == StoredForm.Original) workspace.RegisterAsset(item.Hash, file);
        }
        if (added.Count > 0)
        {
            var result = workspace.Execute(new ImportMedia(added.ToValueList()));
            if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Diagnostics.Select(d => d.Code)));
        }
        cache.RemovePending(workspace.Path, files.Where(f => read.ContainsKey(f) || failed.Any(x => x.Item1 == f)));
        return new ImportResult(added.Count, duplicates, skipped, raw, [.. failed]);
    }

    /// <summary>Thumbnails for items whose cache entry is missing, from the original wherever it is now.</summary>
    /// <param name="items">The items.</param>
    /// <param name="cancellation">Stops it.</param>
    public async Task EnsureThumbnailsAsync(IEnumerable<MediaItem> items, CancellationToken cancellation = default)
    {
        await Parallel.ForEachAsync(items.Where(i => i.Kind == MediaKind.Photo && !cache.HasThumbnail(i.Hash, Thumbnails.Sizes[0])), cancellation, async (item, ct) =>
        {
            await using var stream = await workspace.OpenOriginalAsync(item, ct);
            if (stream is null) return;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            MakeThumbnails(item.Hash, buffer, MediaMetadata.Read(new MemoryStream(buffer.ToArray())).Orientation);
        });
    }

    private MediaItem? Read(string file, MediaSource source, CancellationToken cancellation)
    {
        var (mediaType, kind) = MediaTypes.Of(file)!.Value;
        var info = new FileInfo(file);
        var bytes = File.ReadAllBytes(file);
        cancellation.ThrowIfCancellationRequested();
        var hash = cache.KnownHash(file, info.Length, info.LastWriteTimeUtc.Ticks) ?? ContentHash.Sha256(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        cache.RememberHash(file, info.Length, info.LastWriteTimeUtc.Ticks, hash);
        var meta = MediaMetadata.Read(new MemoryStream(bytes, writable: false));
        if (kind == MediaKind.Photo) MakeThumbnails(hash, new MemoryStream(bytes, writable: false), meta.Orientation);
        var linked = workspace.Document.Mode == StorageMode.Linked && source.Kind != SourceKind.Added;
        return new MediaItem
        {
            Id = Id<MediaItem>.New(),
            Kind = kind,
            Hash = hash,
            Stored = linked ? StoredForm.None : StoredForm.Original,
            Name = info.Name,
            MediaType = mediaType,
            Source = source.Id,
            SourceRef = source.Root is { } root ? Path.GetRelativePath(root, file).Replace('\\', '/') : null,
            Width = meta.Width,
            Height = meta.Height,
            Camera = meta.Camera,
            Taken = meta.Taken,
            Position = meta.Position,
            Rating = meta.Rating,
            Tags = meta.Keywords.ToValueList(),
            Caption = meta.Caption,
            Projection = meta.Panorama
                ? Suggested<Projection>.Of(new Suggestion<Projection>(Projection.Equirectangular, SuggestionBasis.Metadata, 1, "Suggestion.PanoramaMetadata"))
                : new Suggested<Projection>(Projection.Flat),
        };
    }

    private void MakeThumbnails(ContentHash hash, MemoryStream original, int orientation)
    {
        foreach (var size in Thumbnails.Sizes)
        {
            if (cache.HasThumbnail(hash, size)) continue;
            original.Position = 0;
            if (Thumbnails.Make(original, size, orientation) is { } jpeg) cache.PutThumbnail(hash, size, jpeg);
        }
    }
}
