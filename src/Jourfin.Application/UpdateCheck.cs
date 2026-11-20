using System.Globalization;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Jourfin.Application;

/// <summary>Where small values such as settings are kept; the local store in the app, a dictionary in tests.</summary>
public interface IValueStore
{
    /// <summary>A value, or null.</summary>
    /// <param name="key">The key.</param>
    string? Get(string key);

    /// <summary>Changes a value; null removes it.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    void Set(string key, string? value);
}

/// <summary>A published Jourfin release: its version, its title such as <c>Jourfin 0.2.0 “Bright Beluga”</c>, and its page.</summary>
/// <param name="Version">The version.</param>
/// <param name="Title">The release's title.</param>
/// <param name="Page">Its web page.</param>
public sealed record AppRelease(string Version, string Title, Uri Page);

/// <summary>What looking for a new version right now came to.</summary>
public enum UpdateAnswer
{
    /// <summary>A newer release is out (<see cref="UpdateResult.Release"/>).</summary>
    Newer,

    /// <summary>The installed version is the latest.</summary>
    Latest,

    /// <summary>GitHub could not be asked or did not answer, such as offline.</summary>
    Unreachable,
}

/// <summary>The answer of <see cref="UpdateCheck.CheckNowAsync"/>, with the newer release when there is one.</summary>
/// <param name="Answer">What it came to.</param>
/// <param name="Release">The newer release.</param>
public sealed record UpdateResult(UpdateAnswer Answer, AppRelease? Release = null);

/// <summary>
/// Where this build of Jourfin comes from, set when it is built with <c>-p:JourfinDistribution=…</c> (or the
/// environment variable of that name): <c>github</c> for the packages attached to GitHub releases. Builds without
/// it, such as one built from source, never look for updates (docs/RELEASES.md §7).
/// </summary>
public static class AppDistribution
{
    /// <summary>The packages on GitHub releases.</summary>
    public const string GitHub = "github";

    /// <summary>This build's distribution, or null.</summary>
    public static string? Name { get; } = Metadata("Distribution") is { Length: > 0 } name ? name : null;

    /// <summary>The public repository the build comes from, whose releases are new versions.</summary>
    public static string? Repository { get; } = Metadata("RepositoryUrl");

    /// <summary>Whether a build looks for new versions itself. Only GitHub builds do; stores bring their own updates.</summary>
    /// <param name="distribution">The build's distribution.</param>
    public static bool ChecksForUpdates(string? distribution) => distribution == GitHub;

    private static string? Metadata(string key) =>
        typeof(AppDistribution).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;
}

/// <summary>
/// Tells about a newer Jourfin on GitHub. On by default in GitHub builds and off in one click, from Settings or from
/// the notice itself; other builds never look. At most once a day it asks GitHub for the latest full release, sending
/// nothing but the app's name and version; pre-releases are not offered. Offline or on any error nothing happens and
/// the next start asks again. Nothing is downloaded or installed: the notice links to the release page. Kept in step
/// with Jourfold's UpdateCheck.
/// </summary>
public sealed class UpdateCheck
{
    /// <summary>"off" when the person turned looking off.</summary>
    public const string OnKey = "updates.check";

    /// <summary>When GitHub last answered.</summary>
    public const string CheckedKey = "updates.checked";

    /// <summary>The latest version GitHub named.</summary>
    public const string LatestKey = "updates.latest";

    /// <summary>Its title.</summary>
    public const string TitleKey = "updates.title";

    /// <summary>Its page.</summary>
    public const string PageKey = "updates.page";

    /// <summary>A version the person skipped.</summary>
    public const string SkipKey = "updates.skip";

    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    private readonly IValueStore store;
    private readonly Func<DateTimeOffset> now;
    private bool checking;

    /// <summary>A check on a store for the running version.</summary>
    /// <param name="store">Where the answer and the choices are kept.</param>
    /// <param name="current">The running version, such as <c>0.1.0</c> or <c>0.1.0-rc.1</c>.</param>
    /// <param name="distribution">Where this build comes from; see <see cref="AppDistribution"/>.</param>
    /// <param name="now">The clock.</param>
    public UpdateCheck(IValueStore store, string current, string? distribution, Func<DateTimeOffset>? now = null)
    {
        this.store = store;
        Current = current.Split('+')[0];
        Available = AppDistribution.ChecksForUpdates(distribution);
        this.now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>The running version.</summary>
    public string Current { get; }

    /// <summary>Whether this build can look for new versions at all; false for other builds, which then show no setting either.</summary>
    public bool Available { get; }

    /// <summary>Whether it looks: on unless turned off.</summary>
    public bool On => Available && store.Get(OnKey) != "off";

    /// <summary>Turns looking on or off.</summary>
    /// <param name="on">Whether to look.</param>
    public void Set(bool on) => store.Set(OnKey, on ? "on" : "off");

    /// <summary>The newer release to tell about, or null: none known, not newer, skipped, or looking is off.</summary>
    public AppRelease? Offer
    {
        get
        {
            if (!On || store.Get(LatestKey) is not { Length: > 0 } latest || Compare(latest, Current) <= 0 || store.Get(SkipKey) == latest) return null;
            if (!Uri.TryCreate(store.Get(PageKey), UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps) return null;
            return new AppRelease(latest, store.Get(TitleKey) is { Length: > 0 } title ? title : AppInfo.Name + " " + latest, page);
        }
    }

    /// <summary>Stops telling about this release; a later one is told about again.</summary>
    /// <param name="release">The release.</param>
    public void Skip(AppRelease release) => store.Set(SkipKey, release.Version);

    /// <summary>Whether a day has passed since the last answer from GitHub.</summary>
    public bool Due => On && !(DateTimeOffset.TryParse(store.Get(CheckedKey), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last) && now() - last < Interval && last <= now());

    /// <summary>Asks for the latest release when due. True when it found one to tell about.</summary>
    /// <param name="source">Where the latest release comes from; GitHub in the app, a stand-in in tests.</param>
    /// <param name="cancellation">Stops asking.</param>
    public async Task<bool> CheckAsync(Func<CancellationToken, Task<AppRelease?>> source, CancellationToken cancellation = default)
    {
        if (!Due || checking) return false;
        checking = true;
        try
        {
            return await AskAsync(source, cancellation) is { Item1: not null } && Offer is not null;
        }
        finally
        {
            checking = false;
        }
    }

    /// <summary>
    /// Asks for the latest release right away, because the person asked: also when looking once a day is turned off,
    /// and a release skipped before is offered again. Builds that never look get <see cref="UpdateAnswer.Unreachable"/>.
    /// </summary>
    /// <param name="source">Where the latest release comes from.</param>
    /// <param name="cancellation">Stops asking.</param>
    public async Task<UpdateResult> CheckNowAsync(Func<CancellationToken, Task<AppRelease?>> source, CancellationToken cancellation = default)
    {
        if (!Available) return new UpdateResult(UpdateAnswer.Unreachable);
        if (await AskAsync(source, cancellation) is not { } answer) return new UpdateResult(UpdateAnswer.Unreachable);
        if (answer.Item1 is not { } latest || Compare(latest.Version, Current) <= 0) return new UpdateResult(UpdateAnswer.Latest);
        if (store.Get(SkipKey) == latest.Version) store.Set(SkipKey, null);
        return new UpdateResult(UpdateAnswer.Newer, latest);
    }

    // Asks once and keeps the answer; null when GitHub could not be asked, a holder of null when there is no release.
    private async Task<Tuple<AppRelease?>?> AskAsync(Func<CancellationToken, Task<AppRelease?>> source, CancellationToken cancellation)
    {
        try
        {
            var latest = await source(cancellation);
            store.Set(CheckedKey, now().ToString("O", CultureInfo.InvariantCulture));
            if (latest is not null)
            {
                store.Set(LatestKey, latest.Version);
                store.Set(TitleKey, latest.Title);
                store.Set(PageKey, latest.Page.ToString());
            }
            return Tuple.Create(latest);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// The latest full release of the repository on GitHub, without signing in. Drafts and pre-releases are never
    /// "latest" on GitHub. Null when the repository has no release or is not on GitHub. Sends only a User-Agent with
    /// the app's name and version.
    /// </summary>
    /// <param name="http">The client.</param>
    /// <param name="repository">The repository's web address.</param>
    /// <param name="cancellation">Stops asking.</param>
    public static async Task<AppRelease?> LatestOnGitHubAsync(HttpClient http, string repository, CancellationToken cancellation = default)
    {
        if (!Uri.TryCreate(repository, UriKind.Absolute, out var repo) || repo.Host != "github.com" || repo.AbsolutePath.Trim('/').Split('/') is not [var owner, var name]) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}/releases/latest");
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.Name, AppInfo.Version));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await http.SendAsync(request, timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
        return Parse(json.RootElement);
    }

    /// <summary>Reads a release from GitHub's answer; null for a draft, a pre-release or a tag that is no version.</summary>
    /// <param name="release">The release object.</param>
    public static AppRelease? Parse(JsonElement release)
    {
        bool Flag(string key) => release.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
        string? Text(string key) => release.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (Flag("draft") || Flag("prerelease")) return null;
        var version = Text("tag_name")?.TrimStart('v', 'V');
        if (version is null || Parts(version) is null || version.Contains('-')) return null;
        if (!Uri.TryCreate(Text("html_url"), UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps) return null;
        return new AppRelease(version, Text("name") is { Length: > 0 } title ? title.Trim() : AppInfo.Name + " " + version, page);
    }

    /// <summary>
    /// Compares two versions the way Semantic Versioning orders them: numbers first, and a pre-release such as
    /// <c>0.1.0-rc.1</c> before its release. Build metadata after <c>+</c> does not count; something that is no
    /// version counts as lowest.
    /// </summary>
    /// <param name="a">One version.</param>
    /// <param name="b">The other.</param>
    public static int Compare(string? a, string? b)
    {
        var (x, y) = (Parts(a ?? ""), Parts(b ?? ""));
        if (x is null || y is null) return (x is null ? 0 : 1) - (y is null ? 0 : 1);
        for (var i = 0; i < 3; i++)
        {
            if (x.Value.Numbers[i] != y.Value.Numbers[i]) return x.Value.Numbers[i].CompareTo(y.Value.Numbers[i]);
        }
        var (p, q) = (x.Value.Pre, y.Value.Pre);
        // A release comes after its pre-releases.
        if (p.Length == 0 || q.Length == 0) return p.Length == q.Length ? 0 : p.Length == 0 ? 1 : -1;
        for (var i = 0; i < Math.Min(p.Length, q.Length); i++)
        {
            var (m, n) = (long.TryParse(p[i], NumberStyles.None, CultureInfo.InvariantCulture, out var pm), long.TryParse(q[i], NumberStyles.None, CultureInfo.InvariantCulture, out var qn));
            var c = m && n ? pm.CompareTo(qn) : m ? -1 : n ? 1 : string.CompareOrdinal(p[i], q[i]);
            if (c != 0) return Math.Sign(c);
        }
        return p.Length.CompareTo(q.Length);
    }

    private static (long[] Numbers, string[] Pre)? Parts(string version)
    {
        var core = version.Trim().TrimStart('v', 'V').Split('+')[0];
        var dash = core.IndexOf('-');
        var pre = dash < 0 ? [] : core[(dash + 1)..].Split('.');
        var numbers = (dash < 0 ? core : core[..dash]).Split('.');
        if (numbers.Length != 3 || pre.Any(p => p.Length == 0)) return null;
        var parsed = new long[3];
        for (var i = 0; i < 3; i++)
        {
            if (!long.TryParse(numbers[i], NumberStyles.None, CultureInfo.InvariantCulture, out parsed[i])) return null;
        }
        return (parsed, pre);
    }
}
