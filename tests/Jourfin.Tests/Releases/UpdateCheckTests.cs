using System.Net;
using System.Text;
using System.Text.Json;
using Jourfin.Application;

namespace Jourfin.Tests.Releases;

/// <summary>GitHub builds tell about a newer release; other builds never look (docs/RELEASES.md §7).</summary>
public sealed class UpdateCheckTests
{
    public sealed class Values : IValueStore
    {
        public Dictionary<string, string> All { get; } = [];

        public string? Get(string key) => All.GetValueOrDefault(key);

        public void Set(string key, string? value)
        {
            if (value is null) All.Remove(key);
            else All[key] = value;
        }
    }

    public sealed class Answer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }

    public static readonly AppRelease Next = new("99.1.0", "Jourfin 99.1.0 “Bright Beluga”", new Uri("https://github.com/travelrepo-org/jourfin/releases/tag/v99.1.0"));

    [Theory]
    [InlineData("0.1.0", "0.1.1", -1)]
    [InlineData("0.1.9", "0.2.0", -1)]
    [InlineData("0.9.0", "0.10.0", -1)]
    [InlineData("1.0.0", "0.99.99", 1)]
    [InlineData("0.1.0-rc.1", "0.1.0", -1)]
    [InlineData("0.1.0-rc.2", "0.1.0-rc.12", -1)]
    [InlineData("0.1.0-beta", "0.1.0-rc", -1)]
    [InlineData("0.1.0-rc", "0.1.0-rc.1", -1)]
    [InlineData("0.1.0+3f1c2ab", "0.1.0", 0)]
    [InlineData("v0.1.0", "0.1.0", 0)]
    [InlineData("not a version", "0.0.1", -1)]
    public void VersionsAreOrderedAsSemanticVersioningOrdersThem(string a, string b, int expected)
    {
        Assert.Equal(expected, UpdateCheck.Compare(a, b));
        Assert.Equal(-expected, UpdateCheck.Compare(b, a));
    }

    [Fact]
    public void OnlyAFullReleaseFromGitHubIsOffered()
    {
        static AppRelease? Read(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return UpdateCheck.Parse(doc.RootElement);
        }
        const string page = "\"html_url\":\"https://github.com/travelrepo-org/jourfin/releases/tag/v0.2.0\"";
        Assert.Equal(new AppRelease("0.2.0", "Jourfin 0.2.0 “Bright Beluga”", new Uri("https://github.com/travelrepo-org/jourfin/releases/tag/v0.2.0")),
            Read("{\"tag_name\":\"v0.2.0\",\"name\":\"Jourfin 0.2.0 “Bright Beluga”\"," + page + ",\"draft\":false,\"prerelease\":false}"));
        Assert.Equal("Jourfin 0.2.0", Read("{\"tag_name\":\"v0.2.0\",\"name\":\"\"," + page + "}")!.Title);
        Assert.Null(Read("{\"tag_name\":\"v0.2.0\"," + page + ",\"prerelease\":true}"));
        Assert.Null(Read("{\"tag_name\":\"v0.2.0\"," + page + ",\"draft\":true}"));
        Assert.Null(Read("{\"tag_name\":\"v0.2.0-rc.1\"," + page + "}"));
        Assert.Null(Read("{\"tag_name\":\"nightly\"," + page + "}"));
        Assert.Null(Read("{\"tag_name\":\"v0.2.0\",\"html_url\":\"http://example.com/\"}"));
    }

    [Fact]
    public async Task GitHubIsAskedWithoutSigningInAndOnlyTheAppsNameAndVersionAreSent()
    {
        HttpRequestMessage? seen = null;
        using var http = new HttpClient(new Answer(request =>
        {
            seen = request;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"tag_name\":\"v0.2.0\",\"name\":\"Jourfin 0.2.0\",\"html_url\":\"https://github.com/travelrepo-org/jourfin/releases/tag/v0.2.0\"}", Encoding.UTF8, "application/json") };
        }));
        var release = await UpdateCheck.LatestOnGitHubAsync(http, "https://github.com/travelrepo-org/jourfin", TestContext.Current.CancellationToken);
        Assert.Equal("0.2.0", release!.Version);
        Assert.Equal(HttpMethod.Get, seen!.Method);
        Assert.Equal("https://api.github.com/repos/travelrepo-org/jourfin/releases/latest", seen.RequestUri!.AbsoluteUri);
        Assert.Null(seen.Headers.Authorization);
        Assert.Equal($"Jourfin/{AppInfo.Version}", seen.Headers.UserAgent.ToString());
        Assert.Equal(["User-Agent", "Accept"], seen.Headers.Select(h => h.Key));
        Assert.Null(seen.Content);

        using var none = new HttpClient(new Answer(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Null(await UpdateCheck.LatestOnGitHubAsync(none, "https://github.com/travelrepo-org/jourfin", TestContext.Current.CancellationToken));
        Assert.Null(await UpdateCheck.LatestOnGitHubAsync(http, "https://example.com/jourfin", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AGitHubBuildLooksOnceADayAndOfflineItTriesAgainAtTheNextStart()
    {
        var store = new Values();
        var now = new DateTimeOffset(2027, 4, 20, 9, 0, 0, TimeSpan.Zero);
        var asked = 0;
        var offline = true;
        var check = new UpdateCheck(store, "0.1.0+3f1c2ab", AppDistribution.GitHub, () => now);
        Task<AppRelease?> Source(CancellationToken _)
        {
            asked++;
            return offline ? throw new HttpRequestException("offline") : Task.FromResult<AppRelease?>(Next);
        }

        Assert.True(check.On);
        Assert.False(await check.CheckAsync(Source, TestContext.Current.CancellationToken));
        Assert.Null(check.Offer);
        Assert.True(check.Due);
        offline = false;
        Assert.True(await check.CheckAsync(Source, TestContext.Current.CancellationToken));
        Assert.Equal(Next, check.Offer);
        now = now.AddHours(20);
        Assert.False(await check.CheckAsync(Source, TestContext.Current.CancellationToken));
        Assert.Equal(2, asked);
        Assert.Equal(Next, new UpdateCheck(store, "0.1.0", AppDistribution.GitHub, () => now).Offer);
        now = now.AddHours(5);
        offline = true;
        Assert.False(await check.CheckAsync(Source, TestContext.Current.CancellationToken));
        Assert.Equal(3, asked);
        Assert.Equal(Next, check.Offer);
        Assert.Null(new UpdateCheck(store, "99.1.0", AppDistribution.GitHub, () => now).Offer);
        Assert.Null(new UpdateCheck(store, "99.2.0-rc.1", AppDistribution.GitHub, () => now).Offer);
    }

    [Fact]
    public async Task ASkippedVersionStaysQuietButALaterOneIsToldAbout()
    {
        var store = new Values();
        var now = DateTimeOffset.UnixEpoch;
        var latest = Next;
        var check = new UpdateCheck(store, "0.1.0", AppDistribution.GitHub, () => now);
        await check.CheckAsync(_ => Task.FromResult<AppRelease?>(latest), TestContext.Current.CancellationToken);
        check.Skip(check.Offer!);
        Assert.Null(check.Offer);
        now = now.AddDays(1);
        Assert.False(await check.CheckAsync(_ => Task.FromResult<AppRelease?>(latest), TestContext.Current.CancellationToken));
        latest = Next with { Version = "99.2.0", Title = "Jourfin 99.2.0" };
        now = now.AddDays(1);
        Assert.True(await check.CheckAsync(_ => Task.FromResult<AppRelease?>(latest), TestContext.Current.CancellationToken));
        Assert.Equal("99.2.0", check.Offer!.Version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("flathub")]
    [InlineData("source")]
    public async Task OtherBuildsNeverLookNotEvenWhenToldToCheckNow(string? distribution)
    {
        var asked = 0;
        var check = new UpdateCheck(new Values(), "0.1.0", distribution);
        Assert.False(check.Available);
        Assert.False(check.On);
        Assert.False(check.Due);
        Assert.False(await check.CheckAsync(_ => { asked++; return Task.FromResult<AppRelease?>(Next); }, TestContext.Current.CancellationToken));
        Assert.Equal(UpdateAnswer.Unreachable, (await check.CheckNowAsync(_ => { asked++; return Task.FromResult<AppRelease?>(Next); }, TestContext.Current.CancellationToken)).Answer);
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task CheckNowAsksAtOnceAlsoWhenTheDailyLookIsOffAndOffersASkippedVersionAgain()
    {
        var store = new Values();
        var now = DateTimeOffset.UnixEpoch;
        var asked = 0;
        var offline = false;
        AppRelease? latest = Next;
        var check = new UpdateCheck(store, "0.1.0", AppDistribution.GitHub, () => now);
        Task<AppRelease?> Source(CancellationToken _)
        {
            asked++;
            return offline ? throw new HttpRequestException("offline") : Task.FromResult(latest);
        }

        await check.CheckAsync(Source, TestContext.Current.CancellationToken);
        check.Skip(check.Offer!);
        check.Set(false);
        Assert.Equal(new UpdateResult(UpdateAnswer.Newer, Next), await check.CheckNowAsync(Source, TestContext.Current.CancellationToken));
        Assert.Equal(2, asked);
        check.Set(true);
        Assert.Equal(Next, check.Offer);
        offline = true;
        Assert.Equal(new UpdateResult(UpdateAnswer.Unreachable), await check.CheckNowAsync(Source, TestContext.Current.CancellationToken));
        offline = false;
        Assert.Equal(new UpdateResult(UpdateAnswer.Latest), await new UpdateCheck(store, "99.1.0", AppDistribution.GitHub, () => now).CheckNowAsync(Source, TestContext.Current.CancellationToken));
        latest = null;
        Assert.Equal(UpdateAnswer.Latest, (await check.CheckNowAsync(Source, TestContext.Current.CancellationToken)).Answer);
    }

    [Fact]
    public async Task TurnedOffItNeverAsks()
    {
        var store = new Values();
        var asked = 0;
        var check = new UpdateCheck(store, "0.1.0", AppDistribution.GitHub);
        await check.CheckAsync(_ => Task.FromResult<AppRelease?>(Next), TestContext.Current.CancellationToken);
        check.Set(false);
        Assert.Null(check.Offer);
        Assert.False(check.Due);
        Assert.False(await check.CheckAsync(_ => { asked++; return Task.FromResult<AppRelease?>(Next); }, TestContext.Current.CancellationToken));
        Assert.Equal(0, asked);
        check.Set(true);
        Assert.Equal(Next, check.Offer);
    }

    [Fact]
    public void ABuildFromSourceHasNoDistribution() => Assert.Null(AppDistribution.Name);
}
