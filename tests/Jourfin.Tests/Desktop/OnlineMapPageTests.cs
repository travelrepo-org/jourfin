using System.Net;
using Avalonia.Headless.XUnit;
using Jourfin.Infrastructure;

namespace Jourfin.Tests.Desktop;

/// <summary>The editors' online map in the window (T07): opt-in, what it asks, where it asks, and turning it off.</summary>
public sealed class OnlineMapPageTests
{
    private sealed class Recorder(bool fail) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request.RequestUri!);
            if (fail) throw new InvalidOperationException("Nothing may be requested without the opt-in.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")),
            });
        }
    }

    [AvaloniaFact]
    public async Task WithoutTheOptInNothingIsRequestedAndDecliningKeepsTheMapOffline()
    {
        using var t = new TestWindow();
        var failing = new Recorder(fail: true);
        t.Model.MapHttp = () => new HttpClient(failing);
        await t.CreateAsync();
        t.Model.Navigate("Map");
        Probe.Layout();
        Assert.Null(t.Model.EditorTiles);
        Assert.Contains("Background: Outline", Probe.Texts(t.Window));

        t.Answers.Confirms.Enqueue(false);
        await t.Model.SetMapBackgroundAsync("jourfin.maps.editing");
        Probe.Layout();
        Assert.Equal("jourfin.maps.outline", t.Model.MapBackground);
        Assert.Null(t.Model.EditorTiles);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Probe.Layout();
        Assert.Empty(failing.Requests);
    }

    [AvaloniaFact]
    public async Task TurnedOnTheMapAsksOnlyTheConfiguredServerAndTurnedOffStops()
    {
        using var t = new TestWindow();
        var server = new Recorder(fail: false);
        t.Model.MapHttp = () => new HttpClient(server);
        await t.CreateAsync();
        Assert.True(t.Model.SetEditorServer("https://tiles.example.org/osm/{z}/{x}/{y}.png"));
        Assert.False(t.Model.SetEditorServer("ftp://tiles.example.org/{z}/{x}/{y}.png"));
        t.Model.Navigate("Map");
        t.Answers.Confirms.Enqueue(true);
        await t.Model.SetMapBackgroundAsync("jourfin.maps.editing");
        Probe.Layout();
        Assert.True(t.Model.EditorMapEnabled);
        Assert.Equal("jourfin.maps.editing", t.Model.MapBackground);
        await Probe.Until(() => { Probe.Layout(); lock (server.Requests) return server.Requests.Count > 0; }, 8000);
        lock (server.Requests) Assert.All(server.Requests, u => Assert.Equal("tiles.example.org", u.Host));
        Assert.Contains("Background: Detailed map (online)", Probe.Texts(t.Window));

        t.Model.TurnOffEditorMap();
        Probe.Layout();
        Assert.Null(t.Model.EditorTiles);
        Assert.Equal("jourfin.maps.outline", t.Model.MapBackground);
        Assert.True(t.Model.MapCacheSize > 0);
        t.Model.ClearMapCache();
        Assert.Equal(0, t.Model.MapCacheSize);
        Assert.False(EditorMap.Enabled(t.Store));
    }
}
