using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Jourfin.Application.Media;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Media;

namespace Jourfin.Desktop;

/// <summary>
/// One visit to the import browser (T07): the sources scanned into the catalogue, the filter, what passes it and what
/// is selected. Browsing never changes the project; only "Import" does.
/// </summary>
public sealed class ImportBrowser
{
    private readonly ShellModel model;
    private readonly ConcurrentDictionary<string, Bitmap?> thumbs = [];
    private List<CatalogItem> items = [];

    internal ImportBrowser(ShellModel model, IReadOnlyList<MediaSource> sources, Guid? only)
    {
        this.model = model;
        Sources = sources;
        var project = model.Workspace!.Document;
        Filter = project.TripSnapshots.Count > 0 ? CatalogFilter.ForTrips(project) with { Source = only } : new CatalogFilter(Source: only, HideImported: true);
        Suggested = project.TripSnapshots.Count > 0;
    }

    /// <summary>The folder sources browsed.</summary>
    public IReadOnlyList<MediaSource> Sources { get; }

    /// <summary>The filter.</summary>
    public CatalogFilter Filter { get; private set; }

    /// <summary>Whether the filter is "suggested for the trip".</summary>
    public bool Suggested { get; private set; }

    /// <summary>Everything the sources have.</summary>
    public IReadOnlyList<CatalogItem> All => items;

    /// <summary>What passes the filter.</summary>
    public IReadOnlyList<CatalogItem> Matching { get; private set; } = [];

    /// <summary>What is selected to import, by source and reference.</summary>
    public HashSet<(Guid, string)> Chosen { get; } = [];

    /// <summary>The cameras in the catalogue.</summary>
    public IReadOnlyList<string> Cameras => [.. items.Select(i => i.Camera).OfType<string>().Distinct().Order(StringComparer.Ordinal)];

    /// <summary>Scans the sources into the catalogue, then filters; what was known shows at once.</summary>
    /// <param name="progress">Items read of how many.</param>
    /// <param name="cancellation">Stops scanning; what was read stays.</param>
    public async Task ScanAsync(IProgress<ImportProgress>? progress, CancellationToken cancellation)
    {
        items = [.. Sources.SelectMany(s => model.Cache.Catalog(s.Id.Value))];
        Apply(Filter, Suggested, select: true);
        var all = new List<CatalogItem>();
        foreach (var source in Sources)
        {
            all.AddRange(await Task.Run(() => SourceCatalog.ScanAsync(source, new FolderSource(), model.Cache, progress, cancellation), cancellation));
        }
        items = all;
        Apply(Filter, Suggested, select: true);
    }

    /// <summary>Sets the filter; with <paramref name="select"/> everything that passes is selected, as when the browser opens.</summary>
    public void Apply(CatalogFilter filter, bool suggested, bool select = false)
    {
        Filter = filter;
        Suggested = suggested;
        Matching = SourceCatalog.Filter(items, filter, model.Workspace!.Document);
        if (filter.HideImported) Matching = [.. Matching.Where(i => !Imported(i))];
        if (select)
        {
            Chosen.Clear();
            foreach (var i in Matching.Where(i => !Imported(i))) Chosen.Add((i.Source, i.Ref));
        }
        else Chosen.IntersectWith(Matching.Select(i => (i.Source, i.Ref)).ToHashSet());
    }

    /// <summary>"Suggested for the trip" again.</summary>
    public CatalogFilter TripFilter => CatalogFilter.ForTrips(model.Workspace!.Document) with { Source = Filter.Source };

    /// <summary>
    /// Whether an item is already in the library: from this source, or the same bytes added another way (the hash
    /// remembered when the file was imported).
    /// </summary>
    public bool Imported(CatalogItem item)
    {
        var project = model.Workspace!.Document;
        if (SourceCatalog.Imported(project, item)) return true;
        var path = System.IO.Path.Combine(Sources.First(s => s.Id.Value == item.Source).Root!, item.Ref);
        var file = new FileInfo(path);
        return file.Exists && model.Cache.KnownHash(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks) is { } hash && project.Library.Any(m => m.Hash == hash);
    }

    /// <summary>The thumbnail of an item, made in the background the first time; null until it is there.</summary>
    /// <param name="item">The item.</param>
    /// <param name="ready">Called on the UI thread once a missing thumbnail was made.</param>
    public Bitmap? Thumbnail(CatalogItem item, Action<Bitmap>? ready = null)
    {
        var path = model.Cache.CatalogThumbnailPath(item);
        if (thumbs.TryGetValue(path, out var known) && known is not null) return known;
        if (File.Exists(path))
        {
            try
            {
                return thumbs[path] = new Bitmap(path);
            }
            catch (Exception e) when (e is IOException or ArgumentException)
            {
                return null;
            }
        }
        if (item.IsVideo || !thumbs.TryAdd(path, null)) return null;
        var source = Sources.First(s => s.Id.Value == item.Source);
        _ = Task.Run(async () =>
        {
            try
            {
                await using var stream = await new FolderSource().OpenAsync(source, item.Ref, CancellationToken.None);
                if (Thumbnails.Make(stream, 256) is not { } jpeg) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, jpeg);
                Dispatcher.UIThread.Post(() =>
                {
                    var bitmap = new Bitmap(path);
                    thumbs[path] = bitmap;
                    ready?.Invoke(bitmap);
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
            }
        });
        return null;
    }

    /// <summary>The files to import, by source.</summary>
    public IReadOnlyList<(Id<MediaSource> Source, IReadOnlyList<string> Paths)> Selection() =>
        [.. items.Where(i => Chosen.Contains((i.Source, i.Ref))).GroupBy(i => i.Source)
            .Select(g => (new Id<MediaSource>(g.Key), (IReadOnlyList<string>)[.. g.Select(i => Path.Combine(Sources.First(s => s.Id.Value == g.Key).Root!, i.Ref))]))];
}

/// <summary>The import browser (T07): browsing sources and taking in what the person picks.</summary>
public sealed partial class ShellModel
{
    /// <summary>A browser over some folder sources, for the dialog.</summary>
    /// <param name="sources">The sources.</param>
    /// <param name="only">One of them to start with, or null.</param>
    public ImportBrowser NewImportBrowser(IReadOnlyList<MediaSource> sources, Guid? only = null) => new(this, sources, only);

    /// <summary>Opens the import browser over the project's folder sources, or one of them.</summary>
    /// <param name="only">One source, or null for all.</param>
    public async Task BrowseSourcesAsync(Guid? only = null)
    {
        if (Workspace is not { ReadOnly: false } w) return;
        var sources = w.Document.Sources.Where(s => s.Kind == SourceKind.Folder && s.Root is not null && Directory.Exists(s.Root)).ToList();
        if (sources.Count == 0)
        {
            if (await Interaction.FolderAsync(Strings["ChooseSourceFolder"]) is not { } folder) return;
            var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Folder, Name = Path.GetFileName(folder.TrimEnd('/', '\\')), Root = folder };
            if (!w.Execute(new AddSource(source)).Succeeded) return;
            sources = [source];
            only = source.Id.Value;
        }
        var browser = new ImportBrowser(this, sources, only);
        if (await Interaction.ImportBrowserAsync(browser) is not true) return;
        foreach (var (source, paths) in browser.Selection()) await ImportAsync(paths, source);
    }
}
