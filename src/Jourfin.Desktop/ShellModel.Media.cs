using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Jourfin.Application.Media;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Infrastructure;
using Jourfin.Media;

namespace Jourfin.Desktop;

/// <summary>
/// Photos and videos coming into the project (docs/tasks/0.2/T02): files and folders from a picker or dropped on
/// the window, folder sources, progress in the bell, imports that continue after a restart, and thumbnails from
/// the local cache.
/// </summary>
public sealed partial class ShellModel
{
    private MediaCache? cache;
    private CancellationTokenSource? imports;
    private readonly Dictionary<(ContentHash, int), Bitmap?> bitmaps = [];

    private (bool Looked, FfmpegTools? Tools) ffmpeg;

    /// <summary>The ffmpeg in use (Settings → Advanced), or null when none was found.</summary>
    public FfmpegTools? Ffmpeg
    {
        get
        {
            if (!ffmpeg.Looked) ffmpeg = (true, FfmpegLocator.Find(Store.Get("ffmpeg")));
            return ffmpeg.Tools;
        }
    }

    /// <summary>Uses another ffmpeg: a program or its folder; null goes back to finding one.</summary>
    /// <param name="path">The path.</param>
    public void SetFfmpeg(string? path)
    {
        Store.Set("ffmpeg", path);
        ffmpeg = default;
        Refresh();
    }

    private FfmpegDecoder? Decoder => Ffmpeg is { } tools ? new FfmpegDecoder(tools) : null;

    /// <summary>Answers "Treat as 360°?" for an item, or changes the answer.</summary>
    /// <param name="id">The item.</param>
    /// <param name="spherical">Whether it is 360°.</param>
    public void SetProjection(Guid id, bool spherical)
    {
        if (Workspace is not { ReadOnly: false } w) return;
        w.Execute(new SetProjection(new Id<MediaItem>(id), spherical ? Projection.Equirectangular : Projection.Flat));
    }

    /// <summary>The local media cache.</summary>
    public MediaCache Cache => cache ??= new MediaCache(Path.Combine(Store.Root, "cache"));

    /// <summary>How the Photos page sorts: "time" or "name".</summary>
    public string PhotoSort { get; set; } = "time";

    /// <summary>Whether the Photos page shows only items no output uses yet.</summary>
    public bool OnlyUnused { get; set; }

    /// <summary>Photos and videos selected on the Photos page.</summary>
    public HashSet<Guid> SelectedMedia { get; } = [];

    /// <summary>The library as the Photos page shows it, sorted and filtered.</summary>
    public IReadOnlyList<MediaItem> VisibleMedia()
    {
        if (Workspace is not { } w) return [];
        var d = w.Document;
        IEnumerable<MediaItem> items = OnlyUnused ? d.Library.Where(m => d.ReferenceCount(m.Id) == 0) : d.Library;
        return PhotoSort == "name"
            ? [.. items.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)]
            : [.. items.OrderBy(m => m.Taken?.Instant?.ToUnixTimeTicks() ?? m.Taken?.Wall?.ToDateTimeUnspecified().Ticks ?? long.MaxValue).ThenBy(m => m.Name, StringComparer.Ordinal)];
    }

    /// <summary>A thumbnail of an item from the cache, or null while there is none.</summary>
    /// <param name="item">The item.</param>
    /// <param name="size">256 or 1024.</param>
    public Bitmap? Thumbnail(MediaItem item, int size = 256)
    {
        if (bitmaps.TryGetValue((item.Hash, size), out var known)) return known;
        var path = Cache.ThumbnailPath(item.Hash, size);
        if (!File.Exists(path)) return null;
        Bitmap? bitmap;
        try
        {
            bitmap = new Bitmap(path);
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        {
            bitmap = null;
        }
        if (bitmaps.Count > 2000) bitmaps.Clear();
        bitmaps[(item.Hash, size)] = bitmap;
        return bitmap;
    }

    private readonly Dictionary<ContentHash, SkiaSharp.SKImage?> mapThumbnails = [];

    /// <summary>A small picture of an item for a map marker, from the thumbnail cache, or null while there is none.</summary>
    /// <param name="item">The item.</param>
    public SkiaSharp.SKImage? MapThumbnail(MediaItem item)
    {
        if (mapThumbnails.TryGetValue(item.Hash, out var known)) return known;
        var path = Cache.ThumbnailPath(item.Hash, 256);
        SkiaSharp.SKImage? image = null;
        if (File.Exists(path))
        {
            try
            {
                image = SkiaSharp.SKImage.FromEncodedData(path);
            }
            catch (Exception e) when (e is IOException or ArgumentException)
            {
                image = null;
            }
        }
        if (mapThumbnails.Count > 500) mapThumbnails.Clear();
        if (image is not null) mapThumbnails[item.Hash] = image;
        return image;
    }

    /// <summary>Lets the person pick photos and videos and imports them into "Added files".</summary>
    public async Task AddPhotosAsync()
    {
        if (Workspace is not { ReadOnly: false }) return;
        var files = await Interaction.PickMediaAsync();
        if (files.Count > 0) await ImportAsync(files, null);
    }

    /// <summary>Lets the person pick a folder, adds it as a source and imports its photos and videos.</summary>
    public async Task AddSourceAsync()
    {
        if (Workspace is not { ReadOnly: false } w) return;
        if (await Interaction.FolderAsync(Strings["ChooseSourceFolder"]) is not { } folder) return;
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Folder, Name = Path.GetFileName(folder.TrimEnd('/', '\\')), Root = folder };
        if (!w.Execute(new AddSource(source)).Succeeded) return;
        // The folder may hold far more than this trip: the browser shows it, filtered to the trip where there is one.
        await BrowseSourcesAsync(source.Id.Value);
    }

    /// <summary>Imports files or folders into a source ("Added files" when null), with progress in the bell and a summary.</summary>
    /// <param name="paths">Files or folders.</param>
    /// <param name="source">The source.</param>
    public async Task ImportAsync(IReadOnlyList<string> paths, Id<MediaSource>? source)
    {
        if (Workspace is not { ReadOnly: false } w) return;
        imports ??= new CancellationTokenSource();
        var key = "import-" + Guid.NewGuid().ToString("N")[..8];
        var title = Strings["WorkImporting"];
        Work.Add(new WorkItem(key, title, false, 0));
        Refresh();
        var progress = new Progress<ImportProgress>(p =>
        {
            var i = Work.FindIndex(x => x.Key == key);
            if (i >= 0) Work[i] = Work[i] with { Title = Strings.Format("WorkImportingCount", p.Done, p.Total), Progress = p.Total == 0 ? 0 : (double)p.Done / p.Total };
            if (BellOpen) Refresh();
        });
        try
        {
            var result = await new MediaImport(w, Cache, Decoder).ImportAsync(paths, source, progress, imports.Token);
            bitmaps.Clear();
            Interaction.Toast(Summary(result));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Work.RemoveAll(x => x.Key == key);
            Refresh();
        }
    }

    private string Summary(ImportResult r)
    {
        var parts = new List<string> { Strings.Format("ImportedCount", r.Added) };
        if (r.Duplicates > 0) parts.Add(Strings.Format("ImportedDuplicates", r.Duplicates));
        if (r.Failed.Count > 0) parts.Add(Strings.Format("ImportedFailed", r.Failed.Count));
        if (r.RawHints.Count > 0) parts.Add(Strings.Format("ImportedRaw360", r.RawHints.Count));
        return string.Join(" · ", parts);
    }

    /// <summary>After opening: continues imports a restart interrupted, and makes thumbnails the cache lacks.</summary>
    private async Task AfterOpenAsync()
    {
        if (Workspace is not { } w) return;
        var pending = Cache.Pending(w.Path).GroupBy(p => p.Source).ToList();
        foreach (var group in pending)
        {
            var source = w.Document.Sources.FirstOrDefault(s => s.Id.Value == group.Key);
            if (source is null || w.ReadOnly) continue;
            await ImportAsync([], source.Kind == SourceKind.Added ? null : source.Id);
        }
        imports ??= new CancellationTokenSource();
        try
        {
            await new MediaImport(w, Cache, Decoder).EnsureThumbnailsAsync(w.Document.Library, imports.Token);
        }
        catch (OperationCanceledException)
        {
        }
        if (w == Workspace)
        {
            bitmaps.Clear();
            Dispatcher.UIThread.Post(Refresh);
        }
    }

    /// <summary>Takes an item out of the library after asking; refused while an output shows it.</summary>
    /// <param name="id">The item.</param>
    public async Task RemoveMediaAsync(Guid id)
    {
        if (Workspace is not { ReadOnly: false } w || w.Document.Library.FirstOrDefault(x => x.Id.Value == id) is not { } item) return;
        if (!await Interaction.ConfirmAsync(Strings["RemoveFromLibrary"], Strings.Format("RemoveFromLibraryBody", item.Name), Strings["Remove"], danger: true)) return;
        var result = w.Execute(new RemoveMedia(item.Id));
        if (!result.Succeeded) Interaction.Toast(Message(result.Diagnostics[0]));
        else
        {
            SelectedMedia.Remove(id);
            Select(null);
        }
    }

    /// <summary>Selects an item: alone, or added to and removed from the selection with <paramref name="toggle"/>.</summary>
    /// <param name="id">The item.</param>
    /// <param name="toggle">Whether Ctrl or Space keeps the others.</param>
    public void SelectMedia(Guid id, bool toggle)
    {
        if (!toggle) SelectedMedia.Clear();
        if (toggle && SelectedMedia.Contains(id)) SelectedMedia.Remove(id);
        else SelectedMedia.Add(id);
        Select(SelectedMedia.Count == 1 ? new Selection("media", SelectedMedia.First()) : null);
    }
}
