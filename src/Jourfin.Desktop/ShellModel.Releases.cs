using Jourfin.Application;

namespace Jourfin.Desktop;

/// <summary>
/// What's new after an update, the version history, and new versions on GitHub (docs/RELEASES.md §4 and §7). GitHub
/// builds look once a day at start and tell about a newer release on the start screen; see <see cref="UpdateCheck"/>.
/// </summary>
public sealed partial class ShellModel
{
    /// <summary>The version What's new was last shown for.</summary>
    public const string SeenKey = "whatsnew.seen";

    private static readonly HttpClient Http = new();
    private UpdateCheck? updates;

    /// <summary>The bundled releases; tests replace them.</summary>
    public IReadOnlyList<ReleaseNote> Releases { get; set; } = ReleaseNotes.All;

    /// <summary>The running version; tests replace it to play an update.</summary>
    public string Version
    {
        get;
        set
        {
            field = value;
            updates = null;
        }
    } = AppInfo.Version;

    /// <summary>Where this build comes from; tests and screenshots set <c>github</c> to see the notice.</summary>
    public string? Distribution
    {
        get;
        set
        {
            field = value;
            updates = null;
        }
    } = AppDistribution.Name;

    /// <summary>The latest release; tests and screenshots replace it with one that never goes online.</summary>
    public Func<CancellationToken, Task<AppRelease?>>? ReleaseSource { get; set; }

    /// <summary>The update check on the local store.</summary>
    public UpdateCheck Updates => updates ??= new UpdateCheck(Store, Version, Distribution);

    /// <summary>A newer release to tell about on the start screen, or null.</summary>
    public AppRelease? UpdateOffer => Updates.Offer;

    /// <summary>The answer of the last "Check now" in Settings; null before it and while it asks.</summary>
    public UpdateResult? UpdateNow { get; private set; }

    /// <summary>Whether "Check now" is asking right now.</summary>
    public bool CheckingUpdateNow { get; private set; }

    /// <summary>
    /// Shows the highlights of what is new once after an update; never on the very first start. Records the running
    /// version either way.
    /// </summary>
    public async Task ShowWhatsNewAsync()
    {
        var usedBefore = Store.UsedBefore;
        var releases = ReleaseNotes.Since(Releases, Store.Get(SeenKey), Version, usedBefore);
        Store.Set(SeenKey, Version);
        if (releases.Count > 0) await Interaction.ReleaseNotesAsync(releases, highlightsOnly: true);
    }

    /// <summary>Help → What's new in Jourfin: every release, newest first.</summary>
    public Task VersionHistoryAsync() => Interaction.ReleaseNotesAsync(Releases, highlightsOnly: false);

    /// <summary>Looks for a new version when due, at start. Errors, such as being offline, pass silently.</summary>
    public async Task CheckForUpdatesAsync()
    {
        if (await Updates.CheckAsync(Source)) Refresh();
    }

    /// <summary>Looks for a new version now, because the person asked; also when looking once a day is off.</summary>
    public async Task CheckForUpdatesNowAsync()
    {
        if (CheckingUpdateNow) return;
        CheckingUpdateNow = true;
        UpdateNow = null;
        try
        {
            UpdateNow = await Updates.CheckNowAsync(Source);
        }
        finally
        {
            CheckingUpdateNow = false;
            Refresh();
        }
    }

    /// <summary>Stays quiet about this release.</summary>
    /// <param name="release">The release.</param>
    public void SkipUpdate(AppRelease release)
    {
        Updates.Skip(release);
        Refresh();
    }

    /// <summary>Turns looking for new versions on or off.</summary>
    /// <param name="on">Whether to look.</param>
    public void SetUpdateChecks(bool on)
    {
        Updates.Set(on);
        Refresh();
        if (on) _ = CheckForUpdatesAsync();
    }

    private Func<CancellationToken, Task<AppRelease?>> Source => ReleaseSource
        ?? (cancellation => AppDistribution.Repository is { } repo ? UpdateCheck.LatestOnGitHubAsync(Http, repo, cancellation) : Task.FromResult<AppRelease?>(null));
}
