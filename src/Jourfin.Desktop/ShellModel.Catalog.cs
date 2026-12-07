using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Jourfin.Application.Media;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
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
        BestFirst = Suggested;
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

    /// <summary>The albums of the server sources, by source; empty until scanned.</summary>
    public Dictionary<Guid, IReadOnlyList<SourceAlbum>> Albums { get; } = [];

    /// <summary>The albums chosen on servers; none means the whole library, limited by the dates.</summary>
    public HashSet<string> ChosenAlbums { get; } = [];

    /// <summary>Problems a server reported while browsing, as string keys.</summary>
    public List<string> Problems { get; } = [];

    /// <summary>The cameras in the catalogue.</summary>
    public IReadOnlyList<string> Cameras => [.. items.Select(i => i.Camera).OfType<string>().Distinct().Order(StringComparer.Ordinal)];

    /// <summary>Scans the sources into the catalogue, then filters; what was known shows at once.</summary>
    /// <param name="progress">Items read of how many.</param>
    /// <param name="cancellation">Stops scanning; what was read stays.</param>
    public async Task ScanAsync(IProgress<ImportProgress>? progress, CancellationToken cancellation)
    {
        items = [.. Sources.Where(s => s.Kind != SourceKind.Immich).SelectMany(s => model.Cache.Catalog(s.Id.Value))];
        Apply(Filter, Suggested, select: true);
        var all = new List<CatalogItem>();
        Problems.Clear();
        foreach (var source in Sources)
        {
            var reader = model.ReaderFor(source);
            try
            {
                if (reader is IServerSource server)
                {
                    // Albums and dates go to the server; the place stays on this computer.
                    if (!Albums.ContainsKey(source.Id.Value)) Albums[source.Id.Value] = await server.AlbumsAsync(source, cancellation);
                    var mine = Albums[source.Id.Value].Where(a => ChosenAlbums.Contains(a.Id)).Select(a => a.Id).ToValueList();
                    var query = new SourceQuery(mine, Day(Filter.From, -1), Day(Filter.To, 2));
                    all.AddRange(await SourceCatalog.ScanAsync(source, server, model.Cache, progress, cancellation, query));
                }
                else all.AddRange(await Task.Run(() => SourceCatalog.ScanAsync(source, reader, model.Cache, progress, cancellation), cancellation));
            }
            catch (Exception e) when (e is HttpRequestException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                Problems.Add(e is UnauthorizedAccessException ? "Immich.NoKey" : "Immich.Unreachable");
            }
        }
        items = all;
        Apply(Filter, Suggested, select: true);
    }

    /// <summary>A day's start in the trip's zone, moved by days (the server's dates widened by a day each side).</summary>
    private NodaTime.Instant? Day(NodaTime.LocalDate? day, int by) =>
        day is { } d ? Jourfin.Application.Story.ChapterPhotos.Zones(model.Workspace!.Document).Days(d.PlusDays(by), d.PlusDays(by)).From : null;

    /// <summary>Whether a source is a server, which is asked again when albums or dates change.</summary>
    public bool HasServer => Sources.Any(s => s.Kind == SourceKind.Immich);

    /// <summary>Sets the filter; with <paramref name="select"/> everything that passes is selected, as when the browser opens.</summary>
    public void Apply(CatalogFilter filter, bool suggested, bool select = false)
    {
        Filter = filter;
        Suggested = suggested;
        Matching = SourceCatalog.Filter(items, filter, model.Workspace!.Document);
        if (filter.HideImported) Matching = [.. Matching.Where(i => !Imported(i))];
        Reasons.Clear();
        if (BestFirst)
        {
            var ranked = SourceCatalog.Rank(Matching, model.Workspace!.Document);
            Matching = [.. ranked.Select(r => r.Item)];
            foreach (var r in ranked.Where(r => r.Reasons.Count > 0)) Reasons[(r.Item.Source, r.Item.Ref)] = r.Reasons;
        }
        if (select)
        {
            Chosen.Clear();
            foreach (var i in Matching.Where(i => !Imported(i))) Chosen.Add((i.Source, i.Ref));
        }
        else Chosen.IntersectWith(Matching.Select(i => (i.Source, i.Ref)).ToHashSet());
    }

    /// <summary>Best first (stars, favourites, near the trip's places, bursts last) instead of by time.</summary>
    public bool BestFirst { get; set; }

    /// <summary>Why an item ranks where it does, as string keys, when ordered best first.</summary>
    public Dictionary<(Guid, string), IReadOnlyList<string>> Reasons { get; } = [];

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
        if (Sources.First(s => s.Id.Value == item.Source).Root is null) return false;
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
                byte[]? jpeg;
                if (model.ReaderFor(source) is IServerSource server) jpeg = await server.ThumbnailAsync(source, item.Ref, CancellationToken.None);
                else
                {
                    await using var stream = await new FolderSource().OpenAsync(source, item.Ref, CancellationToken.None);
                    jpeg = Thumbnails.Make(stream, 256);
                }
                if (jpeg is null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, jpeg);
                Dispatcher.UIThread.Post(() =>
                {
                    var bitmap = new Bitmap(path);
                    thumbs[path] = bitmap;
                    ready?.Invoke(bitmap);
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or HttpRequestException)
            {
            }
        });
        return null;
    }

    /// <summary>The chosen items, by source.</summary>
    public IReadOnlyList<(MediaSource Source, IReadOnlyList<CatalogItem> Items)> Selection() =>
        [.. items.Where(i => Chosen.Contains((i.Source, i.Ref))).GroupBy(i => i.Source)
            .Select(g => (Sources.First(s => s.Id.Value == g.Key), (IReadOnlyList<CatalogItem>)[.. g]))];
}

/// <summary>The import browser (T07): browsing sources and taking in what the person picks.</summary>
public sealed partial class ShellModel
{
    /// <summary>A browser over some folder sources, for the dialog.</summary>
    /// <param name="sources">The sources.</param>
    /// <param name="only">One of them to start with, or null.</param>
    public ImportBrowser NewImportBrowser(IReadOnlyList<MediaSource> sources, Guid? only = null) => new(this, sources, only);

    private ISecretStore? secrets;
    private Jourfin.Media.Immich.ImmichSource? immich;

    /// <summary>The operating system's secret store, for server keys; tests put one in memory.</summary>
    public ISecretStore Secrets
    {
        get => secrets ??= new Jourfin.Infrastructure.OsSecretStore(interactive: true);
        set
        {
            secrets = value;
            immich = null;
        }
    }

    /// <summary>How the HTTP requests of server sources are made; a fake server in tests.</summary>
    public HttpMessageHandler? ServerHandler { get; set; }

    /// <summary>What reads a source: the folder reader, or the Immich client with the key from the secret store.</summary>
    /// <param name="source">The source.</param>
    public IMediaSource ReaderFor(MediaSource source) =>
        source.Kind == SourceKind.Immich ? immich ??= new Jourfin.Media.Immich.ImmichSource(Secrets, ServerHandler) : new FolderSource();

    /// <summary>Opens the import browser over the project's folder and server sources, or one of them.</summary>
    /// <param name="only">One source, or null for all.</param>
    public async Task BrowseSourcesAsync(Guid? only = null)
    {
        if (Workspace is not { ReadOnly: false } w) return;
        var sources = w.Document.Sources.Where(s => s.Kind == SourceKind.Folder && s.Root is not null && Directory.Exists(s.Root) || s.Kind == SourceKind.Immich && s.Server is not null).ToList();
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
        foreach (var (source, chosen) in browser.Selection())
        {
            if (ReaderFor(source) is IServerSource server) await ImportFromServerAsync(server, source, chosen);
            else await ImportAsync([.. chosen.Select(i => Path.Combine(source.Root!, i.Ref))], source.Id);
        }
    }

    /// <summary>Downloads and imports chosen server items, with progress in the bell and a summary.</summary>
    private async Task ImportFromServerAsync(IServerSource server, MediaSource source, IReadOnlyList<CatalogItem> chosen)
    {
        if (Workspace is not { ReadOnly: false } w) return;
        imports ??= new CancellationTokenSource();
        var key = "download-" + Guid.NewGuid().ToString("N")[..8];
        Work.Add(new WorkItem(key, Strings["WorkDownloading"], false, 0));
        Refresh();
        var progress = new Progress<ImportProgress>(p =>
        {
            var i = Work.FindIndex(x => x.Key == key);
            if (i >= 0) Work[i] = Work[i] with { Title = Strings.Format("WorkDownloadingCount", p.Done, p.Total), Progress = p.Total == 0 ? 0 : (double)p.Done / p.Total };
            if (BellOpen) Refresh();
        });
        try
        {
            var result = await ServerImport.ImportAsync(new MediaImport(w, Cache, Decoder), server, source, chosen, Cache.Downloads, progress, imports.Token);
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

    /// <summary>
    /// "Add an Immich server": the dialog collects the address and the key and tests them; the key goes to the secret
    /// store, the address into the project, and the browser opens on the server.
    /// </summary>
    public async Task AddImmichAsync()
    {
        if (Workspace is not { ReadOnly: false } w) return;
        if (await Interaction.AddImmichAsync(this) is not { } draft) return;
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Immich, Name = draft.Name, Server = draft.Server };
        await Secrets.WriteAsync(Jourfin.Media.Immich.ImmichSource.KeyName(source.Id), draft.Key);
        if (!w.Execute(new AddSource(source)).Succeeded)
        {
            await Secrets.DeleteAsync(Jourfin.Media.Immich.ImmichSource.KeyName(source.Id));
            return;
        }
        if (Secrets.SessionOnly) Interaction.Toast(Strings["KeySessionOnly"]);
        await BrowseSourcesAsync(source.Id.Value);
    }

    /// <summary>Tests an address and a key without keeping either, for the dialog.</summary>
    /// <param name="server">The address.</param>
    /// <param name="key">The key.</param>
    /// <param name="cancellation">Stops it.</param>
    public async Task<SourceHealth> TestImmichAsync(string server, string key, CancellationToken cancellation = default)
    {
        var probe = new MemoryKey(key);
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Immich, Server = server };
        await probe.WriteAsync(Jourfin.Media.Immich.ImmichSource.KeyName(source.Id), key, cancellation);
        return await new Jourfin.Media.Immich.ImmichSource(probe, ServerHandler).CheckAsync(source, cancellation);
    }

    /// <summary>A key held for one test only, never stored.</summary>
    private sealed class MemoryKey(string key) : ISecretStore
    {
        private string? value = key;

        public bool SessionOnly => true;

        public Task<string?> ReadAsync(string name, CancellationToken cancellation = default) => Task.FromResult(value);

        public Task WriteAsync(string name, string v, CancellationToken cancellation = default)
        {
            value = v;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string name, CancellationToken cancellation = default)
        {
            value = null;
            return Task.CompletedTask;
        }
    }
}
