using Avalonia.Headless.XUnit;
using Jourfin.Application.Media;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Jourfin.Media.Immich;
using Jourfin.Tests.Media;

namespace Jourfin.Tests.Desktop;

/// <summary>Adding an Immich server in the app and taking in one album (T08), against the fake server.</summary>
public sealed class ImmichSourceTests
{
    [AvaloniaFact]
    public async Task AServerIsAddedWithItsKeyInTheSecretStoreAndOneAlbumIsTakenIn()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var m = t.Model;
        var fake = new FakeImmich();
        m.ServerHandler = fake;

        // The dialog's test answers with the version and no missing rights.
        var health = await m.TestImmichAsync("https://photos.example.org", FakeImmich.Key);
        Assert.True(health.Reachable);
        Assert.Empty(health.Missing);
        Assert.False((await m.TestImmichAsync("https://photos.example.org", "wrong")).Reachable);

        t.Answers.ImmichDrafts.Enqueue(new ImmichDraft("Home server", "https://photos.example.org", FakeImmich.Key));
        t.Answers.OnBrowser = async browser =>
        {
            Assert.Equal(600, browser.All.Count);
            Assert.Equal(3, browser.Albums.Single().Value.Count);
            browser.ChosenAlbums.Add("a-hamburg");
            await browser.ScanAsync(null, CancellationToken.None);
            Assert.Equal(200, browser.Matching.Count);
            browser.Chosen.Clear();
            foreach (var item in browser.Matching.Take(12)) browser.Chosen.Add((item.Source, item.Ref));
        };
        await m.AddImmichAsync();
        await Probe.Until(() => m.Workspace!.Document.Library.Count == 12, 8000);

        var source = m.Workspace!.Document.Sources.Single(s => s.Kind == SourceKind.Immich);
        Assert.Equal("https://photos.example.org", source.Server);
        Assert.Equal(FakeImmich.Key, await m.Secrets.ReadAsync(ImmichSource.KeyName(source.Id)));
        Assert.Equal(12, fake.Originals.Count);
        Assert.All(m.Workspace.Document.Library, x => Assert.StartsWith("h", x.SourceRef, StringComparison.Ordinal));
        Assert.Contains(t.Answers.Toasts, x => x.StartsWith("12 added", StringComparison.Ordinal));
    }
}
