using System.Collections.Concurrent;
using System.Security.Cryptography;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Media;
using NodaTime;

namespace Jourfin.Application.Media;

/// <summary>A file Jourfin was asked to import and has not finished, so an import continues after a restart.</summary>
/// <param name="Project">The project file.</param>
/// <param name="Path">The file to import.</param>
/// <param name="Source">The source it belongs to.</param>
public sealed record PendingImport(string Project, string Path, Guid Source);

/// <summary>The local media cache as the import needs it; <c>MediaCache</c> in Jourfin.Infrastructure implements it.</summary>
public interface IMediaCache
{
    /// <summary>Where originals downloaded from server sources are kept.</summary>
    string Downloads { get; }

    /// <summary>Where a thumbnail lives.</summary>
    /// <param name="hash">The original's hash.</param>
    /// <param name="size">Its longest side.</param>
    string ThumbnailPath(ContentHash hash, int size);

    /// <summary>Where the clip of a motion photo is kept after it was taken out of the photo.</summary>
    /// <param name="hash">The clip's hash.</param>
    string ClipPath(ContentHash hash);

    /// <summary>Where the frame of a video or motion clip at a time is kept, decoded for a page (T03).</summary>
    /// <param name="hash">The video's or clip's hash.</param>
    /// <param name="at">The time in it.</param>
    /// <param name="size">The longest side.</param>
    string StillPath(ContentHash hash, Duration at, int size);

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
/// <param name="decoder">ffmpeg for videos, HEIC and motion photo clips; without it those import with what their metadata says.</param>
public sealed class MediaImport(ProjectWorkspace workspace, IMediaCache cache, FfmpegDecoder? decoder = null)
{
    /// <summary>
    /// Imports files and folders (whose photos and videos are taken recursively) into a source; files that were
    /// pending from an earlier, interrupted import of this project are taken along.
    /// </summary>
    /// <param name="paths">Files or folders.</param>
    /// <param name="source">The source they belong to; "Added files" when null.</param>
    /// <param name="progress">Progress.</param>
    /// <param name="cancellation">Stops the import; what was read stays in the cache and continues next time.</param>
    /// <param name="refs">For files downloaded from a server: the server's reference of each file, kept as its <c>source_ref</c>.</param>
    /// <param name="pairs">Videos the source says belong to a photo (a Live Photo's video → the photo's file), paired whatever their length.</param>
    public async Task<ImportResult> ImportAsync(IEnumerable<string> paths, Id<MediaSource>? source = null, IProgress<ImportProgress>? progress = null, CancellationToken cancellation = default,
        IReadOnlyDictionary<string, string>? refs = null, IReadOnlyDictionary<string, string>? pairs = null)
    {
        this.refs = refs;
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
        var clips = new ConcurrentDictionary<ContentHash, string>();
        var failed = new ConcurrentBag<(string, string)>();
        var done = 0;
        await Parallel.ForEachAsync(files, new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, async (file, ct) =>
        {
            try
            {
                var (item, clip) = await ReadAsync(file, target, ct);
                read[file] = item;
                if (clip is { } c && item.Motion is { } motion) clips[motion.Hash] = c;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
            {
                failed.Add((file, e.Message));
            }
            progress?.Report(new ImportProgress(Interlocked.Increment(ref done), files.Count));
        });
        PairLivePhotos(read, clips, pairs);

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
            if (item.Stored == StoredForm.Original && item.Motion is { } motion && clips.TryGetValue(motion.Hash, out var clipFile)) workspace.RegisterAsset(motion.Hash, clipFile);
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
        await Parallel.ForEachAsync(items.Where(i => !cache.HasThumbnail(i.Hash, Thumbnails.Sizes[0])), cancellation, async (item, ct) =>
        {
            await using var stream = await workspace.OpenOriginalAsync(item, ct);
            if (stream is null) return;
            if (item.Kind == MediaKind.Photo)
            {
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                if (MakeThumbnails(item.Hash, buffer, MediaMetadata.Read(new MemoryStream(buffer.ToArray())).Orientation) || decoder is null) return;
            }
            if (decoder is null) return;
            // Videos and HEIC need ffmpeg, which reads a file: copy the original out of the project once.
            var temp = Path.Combine(Path.GetTempPath(), "jourfin-poster-" + item.Hash.Value[..16] + Path.GetExtension(item.Name));
            try
            {
                await using (var file = File.Create(temp)) await stream.CopyToAsync(file, ct);
                var at = item.Duration is { } d ? Duration.FromMilliseconds(Math.Min(1000, d.TotalMilliseconds / 10)) : Duration.Zero;
                MakeThumbnails(item.Hash, new MemoryStream(await decoder.FramePngAsync(temp, at, Thumbnails.Sizes[^1], ct)), 1);
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
            }
            finally
            {
                File.Delete(temp);
            }
        });
    }

    /// <summary>The longest a video next to a photo of the same name may be to count as its Live Photo clip.</summary>
    public static readonly Duration LivePhotoLimit = Duration.FromSeconds(5);

    /// <summary>
    /// Reads a library item's original again after it changed (T09 gap round): new hash, size, time, GPS and
    /// thumbnails from the file, while what the person wrote (caption, alt, rating, tags), the projection they set
    /// and the item's identity stay. Null when the file cannot be read.
    /// </summary>
    /// <param name="item">The item as it is.</param>
    /// <param name="file">Its original now.</param>
    /// <param name="cancellation">Stops it.</param>
    public async Task<MediaItem?> ReadAgainAsync(MediaItem item, string file, CancellationToken cancellation = default)
    {
        var source = workspace.Document.Sources.FirstOrDefault(s => s.Id == item.Source) ?? MediaSource.Added(item.Source);
        try
        {
            var (fresh, _) = await ReadAsync(file, source, cancellation);
            return item with
            {
                Hash = fresh.Hash,
                Width = fresh.Width,
                Height = fresh.Height,
                Duration = fresh.Duration,
                Camera = fresh.Camera,
                Taken = fresh.Taken,
                Position = item.Position is { Provenance: Provenance.Manual } ? item.Position : fresh.Position,
                Gps = item.Position is { Provenance: Provenance.Manual } ? fresh.Position : null,
                Projection = item.Projection.IsOverridden ? item.Projection : fresh.Projection,
                Motion = fresh.Motion ?? item.Motion,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private IReadOnlyDictionary<string, string>? refs;

    private async Task<(MediaItem Item, string? Clip)> ReadAsync(string file, MediaSource source, CancellationToken cancellation)
    {
        var (mediaType, kind) = MediaTypes.Of(file)!.Value;
        var info = new FileInfo(file);
        var hash = cache.KnownHash(file, info.Length, info.LastWriteTimeUtc.Ticks) ?? await HashAsync(file, cancellation);
        cache.RememberHash(file, info.Length, info.LastWriteTimeUtc.Ticks, hash);
        var linked = workspace.Document.Mode == StorageMode.Linked && source.Kind != SourceKind.Added;
        var item = new MediaItem
        {
            Id = Id<MediaItem>.New(),
            Kind = kind,
            Hash = hash,
            Stored = linked ? StoredForm.None : StoredForm.Original,
            Name = info.Name,
            MediaType = mediaType,
            Source = source.Id,
            SourceRef = refs?.GetValueOrDefault(file) ?? (source.Root is { } root ? Path.GetRelativePath(root, file).Replace('\\', '/') : null),
        };
        return kind == MediaKind.Video ? (await ReadVideoAsync(item, file, cancellation), null) : await ReadPhotoAsync(item, file, cancellation);
    }

    private async Task<(MediaItem, string?)> ReadPhotoAsync(MediaItem item, string file, CancellationToken cancellation)
    {
        var bytes = await File.ReadAllBytesAsync(file, cancellation);
        var meta = MediaMetadata.Read(new MemoryStream(bytes, writable: false));
        item = item with
        {
            Width = meta.Width,
            Height = meta.Height,
            Camera = meta.Camera,
            Taken = meta.Taken,
            Position = meta.Position,
            Rating = meta.Rating,
            Tags = meta.Keywords.ToValueList(),
            Caption = meta.Caption,
            Projection = ProjectionFor(meta.Panorama, meta.Width, meta.Height),
        };
        if (!MakeThumbnails(item.Hash, new MemoryStream(bytes, writable: false), meta.Orientation) && decoder is not null)
        {
            // HEIC and other formats Skia cannot read on every system come through ffmpeg (ADR-005).
            var png = await decoder.FramePngAsync(file, Duration.Zero, Thumbnails.Sizes[^1], cancellation);
            MakeThumbnails(item.Hash, new MemoryStream(png), 1);
            if (item.Width == 0 && SkiaSharp.SKBitmap.DecodeBounds(png) is { Width: > 0 } bounds) item = item with { Width = bounds.Width, Height = bounds.Height };
        }
        // A motion photo carries its clip; the photo stays as it is, the clip is kept beside it (VIDEO_AND_360.md §1).
        if (MotionPhotos.Find(bytes) is not { } motion) return (item, null);
        var clip = bytes.AsSpan(motion.Offset, motion.Length).ToArray();
        var clipHash = ContentHash.Sha256(Convert.ToHexStringLower(SHA256.HashData(clip)));
        var clipFile = cache.ClipPath(clipHash);
        if (!File.Exists(clipFile))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(clipFile)!);
            await File.WriteAllBytesAsync(clipFile, clip, cancellation);
        }
        var length = decoder is not null ? (await decoder.ProbeAsync(clipFile, cancellation)).Duration ?? Duration.Zero : Duration.Zero;
        var still = MotionPhotos.StillTime(bytes) ?? length;
        return (item with { Motion = new MotionClip(clipHash, "video/mp4", length, still < length ? still : length) }, clipFile);
    }

    private async Task<MediaItem> ReadVideoAsync(MediaItem item, string file, CancellationToken cancellation)
    {
        if (decoder is null)
        {
            // Without ffmpeg a video keeps what its metadata says and gets no poster; Settings says how to add ffmpeg.
            var meta = MediaMetadata.Read(File.OpenRead(file));
            return item with { Taken = meta.Taken, Position = meta.Position, Camera = meta.Camera };
        }
        var probe = await decoder.ProbeAsync(file, cancellation);
        item = item with
        {
            Width = probe.Width,
            Height = probe.Height,
            Duration = probe.Duration,
            FrameRate = probe.FrameRate,
            Audio = probe.Audio,
            Taken = probe.Created is { } at ? new CaptureTime(null, null, at, TimeConfidence.Minute, TimeBasis.Utc) : null,
            Position = probe.Latitude is { } lat && probe.Longitude is { } lon ? new TimelinePosition(Math.Round(lat, 6), Math.Round(lon, 6), probe.Altitude, Provenance.Measured, 15) : null,
            Projection = ProjectionFor(probe.Spherical, probe.Width, probe.Height),
        };
        var poster = probe.Duration is { } d ? Duration.FromMilliseconds(Math.Min(1000, d.TotalMilliseconds / 10)) : Duration.Zero;
        var png = await decoder.FramePngAsync(file, poster, Thumbnails.Sizes[^1], cancellation);
        MakeThumbnails(item.Hash, new MemoryStream(png), 1);
        return item;
    }

    private static Suggested<Projection> ProjectionFor(bool says360, int width, int height)
    {
        if (says360) return Suggested<Projection>.Of(new Suggestion<Projection>(Projection.Equirectangular, SuggestionBasis.Metadata, 1, "Suggestion.PanoramaMetadata"));
        // An unmarked 2:1 image may be 360°: asked, not assumed ("Treat as 360°?", VIDEO_AND_360.md §1).
        if (width >= 2000 && height > 0 && Math.Abs((double)width / height - 2) < 0.02)
        {
            return new Suggested<Projection>(Projection.Flat, new Suggestion<Projection>(Projection.Equirectangular, SuggestionBasis.Metadata, 0.5, "Suggestion.Panorama21"));
        }
        return new Suggested<Projection>(Projection.Flat);
    }

    /// <summary>
    /// An iPhone Live Photo is a photo and a short video of the same name in the same folder: the video becomes the
    /// photo's motion clip and no item of its own (VIDEO_AND_360.md §1).
    /// </summary>
    private static void PairLivePhotos(ConcurrentDictionary<string, MediaItem> read, ConcurrentDictionary<ContentHash, string> clips, IReadOnlyDictionary<string, string>? pairs = null)
    {
        foreach (var (videoFile, photoFile) in pairs ?? new Dictionary<string, string>())
        {
            if (!read.TryGetValue(Path.GetFullPath(videoFile), out var v) || !read.TryGetValue(Path.GetFullPath(photoFile), out var ph) || ph.Motion is not null) continue;
            var length = v.Duration ?? Duration.Zero;
            read[Path.GetFullPath(photoFile)] = ph with { Motion = new MotionClip(v.Hash, v.MediaType, length, Duration.FromMilliseconds(Math.Min(1500, length.TotalMilliseconds / 2))) };
            clips[v.Hash] = Path.GetFullPath(videoFile);
            read.TryRemove(Path.GetFullPath(videoFile), out _);
        }
        var byStem = read.GroupBy(r => Path.Combine(Path.GetDirectoryName(r.Key)!, Path.GetFileNameWithoutExtension(r.Key)), StringComparer.OrdinalIgnoreCase);
        foreach (var group in byStem)
        {
            var photo = group.FirstOrDefault(r => r.Value.Kind == MediaKind.Photo && r.Value.Motion is null);
            var video = group.FirstOrDefault(r => r.Value.Kind == MediaKind.Video && r.Value.MediaType == "video/quicktime" && r.Value.Duration is { } d && d <= LivePhotoLimit);
            if (photo.Key is null || video.Key is null) continue;
            var length = video.Value.Duration!.Value;
            read[photo.Key] = photo.Value with { Motion = new MotionClip(video.Value.Hash, video.Value.MediaType, length, Duration.FromMilliseconds(Math.Min(1500, length.TotalMilliseconds / 2))) };
            clips[video.Value.Hash] = video.Key;
            read.TryRemove(video.Key, out _);
        }
    }

    private static async Task<ContentHash> HashAsync(string file, CancellationToken cancellation)
    {
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        return ContentHash.Sha256(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellation)));
    }

    private bool MakeThumbnails(ContentHash hash, MemoryStream original, int orientation)
    {
        foreach (var size in Thumbnails.Sizes)
        {
            if (cache.HasThumbnail(hash, size)) continue;
            original.Position = 0;
            if (Thumbnails.Make(original, size, orientation) is not { } jpeg) return false;
            cache.PutThumbnail(hash, size, jpeg);
        }
        return true;
    }
}
