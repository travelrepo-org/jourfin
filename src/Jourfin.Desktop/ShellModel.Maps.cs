using Jourfin.Infrastructure;
using Jourfin.Templates;

namespace Jourfin.Desktop;

/// <summary>
/// The map background of the editors (T07): the offline styles, or the online map once the person turned it on, which
/// asks first and says which server receives the requests.
/// </summary>
public sealed partial class ShellModel
{
    private EditorTiles? editorTiles;

    /// <summary>Makes the HTTP client for online maps; tests replace it to see every request.</summary>
    public Func<HttpClient> MapHttp { get; set; } = () => SharedHttp.Value;

    private static readonly Lazy<HttpClient> SharedHttp = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(20) });

    /// <summary>The background of the editors' maps: a style id; the online one only while it is turned on.</summary>
    public string MapBackground =>
        Store.Get("map.background") is { Length: > 0 } id && BuiltInTemplates.MapStyle(id) is { } style
            ? style.Tiles is null || EditorMap.Enabled(Store) ? id : "jourfin.maps.outline"
            : "jourfin.maps.outline";

    /// <summary>Whether the editors' online map is turned on.</summary>
    public bool EditorMapEnabled => EditorMap.Enabled(Store);

    /// <summary>The editors' tile server, with the address from Settings.</summary>
    public Jourfin.Core.Abstractions.MapTileProvider EditorProvider => EditorMap.Provider(Store, BuiltInTemplates.TileProviderById("openstreetmap")!);

    /// <summary>The online tiles for the editors, or null while the online map is off: then nothing is requested.</summary>
    public EditorTiles? EditorTiles
    {
        get
        {
            if (!EditorMap.Enabled(Store)) return null;
            if (editorTiles is { } tiles && tiles.Provider == EditorProvider) return tiles;
            editorTiles?.Dispose();
            editorTiles = new EditorTiles(Store.Root, MapHttp(), EditorProvider);
            return editorTiles;
        }
    }

    /// <summary>Changes the editors' map background; the online map asks first, naming the server and what it receives.</summary>
    /// <param name="styleId">The style.</param>
    public async Task SetMapBackgroundAsync(string styleId)
    {
        if (BuiltInTemplates.MapStyle(styleId) is not { } style) return;
        if (style.Tiles is not null && !EditorMap.Enabled(Store) && !await TurnOnEditorMapAsync()) return;
        Store.Set("map.background", styleId);
        Refresh();
    }

    /// <summary>Asks to turn the online map on; true when the person agreed.</summary>
    public async Task<bool> TurnOnEditorMapAsync()
    {
        var host = EditorMap.Host(EditorProvider);
        if (!await Interaction.ConfirmAsync(Strings["EditorMapTitle"], Strings.Format("EditorMapBody", host), Strings["EditorMapTurnOn"])) return false;
        Store.Set(EditorMap.EnabledKey, "true");
        Refresh();
        return true;
    }

    /// <summary>Turns the online map off; the editors go back to an offline style.</summary>
    public void TurnOffEditorMap()
    {
        Store.Set(EditorMap.EnabledKey, null);
        editorTiles?.Dispose();
        editorTiles = null;
        Refresh();
    }

    /// <summary>Sets the editors' tile server; empty goes back to OpenStreetMap's. False when the address is not valid.</summary>
    /// <param name="address">An HTTPS address with <c>{z}</c>, <c>{x}</c> and <c>{y}</c>.</param>
    public bool SetEditorServer(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            Store.Set(EditorMap.ServerKey, null);
            Refresh();
            return true;
        }
        var candidate = BuiltInTemplates.TileProviderById("openstreetmap")! with { UrlTemplate = address.Trim() };
        if (!candidate.IsValid) return false;
        Store.Set(EditorMap.ServerKey, address.Trim());
        Refresh();
        return true;
    }

    private Jourfin.Infrastructure.OutputTiles? outputTiles;
    private Task? fetchingStreets;

    /// <summary>The street maps' vector tiles (T10): the local cache, fetched into only after the person allowed it.</summary>
    public Jourfin.Infrastructure.OutputTiles OutputTiles =>
        outputTiles ??= new Jourfin.Infrastructure.OutputTiles(Store.Root, Store, BuiltInTemplates.TileProviderById("openfreemap")!, MapHttp());

    /// <summary>Whether online maps for outputs (street maps) are on.</summary>
    public bool OutputMapEnabled => OutputTiles.Allowed;

    /// <summary>Raised when street tiles arrived, so the canvas draws again.</summary>
    public event EventHandler? StreetTilesArrived;

    /// <summary>Asks to turn online maps for outputs on, naming the server and what it receives; true when the person agreed.</summary>
    public async Task<bool> TurnOnOutputMapAsync()
    {
        if (!await Interaction.ConfirmAsync(Strings["OutputMapTitle"], Strings.Format("OutputMapBody", OutputTiles.Host), Strings["EditorMapTurnOn"])) return false;
        Store.Set(Jourfin.Application.Outputs.IOutputTiles.EnabledKey, "true");
        Refresh();
        return true;
    }

    /// <summary>Turns online maps for outputs off; street maps print without streets from what is not cached.</summary>
    public void TurnOffOutputMap()
    {
        Store.Set(Jourfin.Application.Outputs.IOutputTiles.EnabledKey, null);
        Refresh();
    }

    /// <summary>
    /// Fetches the tiles the open production's street maps lack, in the background and only while allowed, then lets
    /// the canvas draw again.
    /// </summary>
    public Task FetchStreetTilesAsync()
    {
        if (!OutputMapEnabled || OpenProduction is not { } production || Exports is not { } exports) return Task.CompletedTask;
        if (fetchingStreets is { IsCompleted: false } running) return running;
        var needed = exports.StreetTiles(production).SelectMany(x => x.Tiles).Distinct().Where(t => !OutputTiles.Has(t.Zoom, t.X, t.Y)).ToList();
        if (needed.Count == 0) return Task.CompletedTask;
        return fetchingStreets = Task.Run(async () =>
        {
            await OutputTiles.FetchAsync(needed);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                PageEditorView.Forget();
                StreetTilesArrived?.Invoke(this, EventArgs.Empty);
                Refresh();
            });
        });
    }

    /// <summary>Bytes the map cache uses.</summary>
    public long MapCacheSize => MapTiles.CacheSize(Store.Root) + OutputTiles.CacheBytes;

    /// <summary>Clears the map cache.</summary>
    public void ClearMapCache()
    {
        editorTiles?.Dispose();
        editorTiles = null;
        MapTiles.ClearCache(Store.Root);
        OutputTiles.Clear();
        PageEditorView.Forget();
        StreetTilesArrived?.Invoke(this, EventArgs.Empty);
        Refresh();
    }
}
