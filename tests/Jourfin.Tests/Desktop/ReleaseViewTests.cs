using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Jourfin.Application;
using Jourfin.Desktop;
using Jourfin.Tests.Releases;

namespace Jourfin.Tests.Desktop;

/// <summary>What's new, the version history and the update notice in the window.</summary>
public sealed class ReleaseViewTests
{
    [AvaloniaFact]
    public async Task WhatsNewAppearsOnceAfterAnUpdateAndNotOnTheFirstStart()
    {
        using var t = new TestWindow();
        t.Model.Releases = ReleaseNotesTests.Sample;
        t.Model.Version = "0.1.0-rc.1";
        await t.Model.ShowWhatsNewAsync();
        Assert.Empty(t.Answers.ReleaseNotes);
        Assert.Equal("0.1.0-rc.1", t.Store.Get(ShellModel.SeenKey));

        // 0.1.0 installed over the release candidate: its highlights once, then never again.
        t.Model.Version = "0.1.0";
        await t.Model.ShowWhatsNewAsync();
        var (releases, highlights) = Assert.Single(t.Answers.ReleaseNotes);
        Assert.True(highlights);
        Assert.Equal(["0.1.0"], releases.Select(r => r.Version));
        await t.Model.ShowWhatsNewAsync();
        Assert.Single(t.Answers.ReleaseNotes);
    }

    [AvaloniaFact]
    public async Task HelpListsEveryRelease()
    {
        using var t = new TestWindow();
        t.Model.Releases = ReleaseNotesTests.Sample;
        await t.Model.RunCommandAsync("whatsnew");
        var (releases, highlights) = Assert.Single(t.Answers.ReleaseNotes);
        Assert.False(highlights);
        Assert.Equal(3, releases.Count);
        Assert.Contains(t.Model.Commands(), c => c.Id == "whatsnew" && c.Label == "What’s new in Jourfin");
    }

    [AvaloniaFact]
    public void TheDialogsShowHighlightsAndEveryReleaseInTheInterfaceLanguage()
    {
        using var t = new TestWindow();
        _ = t.Window.Dialogs.ReleaseNotesAsync(ReleaseNotesTests.Sample.Where(r => r.Version == "0.1.0").ToList(), highlightsOnly: true);
        Probe.Layout();
        var texts = Probe.All<TextBlock>(t.Window).Select(b => b.Text).ToList();
        Assert.Contains(texts, x => x == $"New in Jourfin 0.1.0 “{CodeNames.For("0.1.0")}”");
        Assert.Contains("Projects for photo books, slideshows, videos and calendars, in one file.", texts);
        Probe.Button(t.Window, "Version history").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Probe.Layout();
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == "Version history");

        t.Model.SetSetting("language", "de");
        _ = t.Window.Dialogs.ReleaseNotesAsync(ReleaseNotesTests.Sample, highlightsOnly: false);
        Probe.Layout();
        texts = Probe.All<TextBlock>(t.Window).Select(b => b.Text).ToList();
        Assert.Contains("Versionsverlauf", texts);
        Assert.Contains("Projekte für Fotobücher, Diashows, Videos und Kalender, in einer Datei.", texts);
        Assert.Contains("20. April 2027", texts);
        Assert.Contains("Behoben", texts);
    }

    [AvaloniaFact]
    public async Task AGitHubBuildTellsAboutANewVersionOnTheStartScreenAndCanStopLooking()
    {
        using var t = new TestWindow();
        t.Model.Distribution = AppDistribution.GitHub;
        t.Model.Version = "0.1.0";
        t.Model.ReleaseSource = _ => Task.FromResult<AppRelease?>(UpdateCheckTests.Next);
        await t.Model.CheckForUpdatesAsync();
        Probe.Layout();
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == "Jourfin 99.1.0 “Bright Beluga” is available");
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == "Installed: 0.1.0");

        Probe.Button(t.Window, "Stop checking for updates").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Probe.Layout();
        Assert.DoesNotContain(Probe.All<TextBlock>(t.Window), b => b.Text?.EndsWith("is available", StringComparison.Ordinal) == true);
        Assert.Equal("off", t.Store.Get(UpdateCheck.OnKey));
        Assert.Contains(t.Answers.Toasts, x => x.StartsWith("Jourfin no longer checks", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ABuildFromSourceNeverAsksAndSettingsHaveNoUpdateRow()
    {
        using var t = new TestWindow();
        var asked = 0;
        t.Model.Distribution = null;
        t.Model.ReleaseSource = _ => { asked++; return Task.FromResult<AppRelease?>(UpdateCheckTests.Next); };
        await t.Model.CheckForUpdatesAsync();
        Assert.Equal(0, asked);
        _ = t.Window.Dialogs.SettingsAsync(t.Model);
        Probe.Layout();
        Probe.Button(t.Window, "General").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Probe.Layout();
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == "Reduce motion" || b.Text == "Language");
        Assert.DoesNotContain(Probe.All<TextBlock>(t.Window), b => b.Text == "Check for new versions");
    }

    [AvaloniaFact]
    public async Task SettingsCheckNowSaysWhatItFound()
    {
        using var t = new TestWindow();
        t.Model.Distribution = AppDistribution.GitHub;
        t.Model.Version = "99.1.0";
        t.Model.ReleaseSource = _ => Task.FromResult<AppRelease?>(UpdateCheckTests.Next);
        _ = t.Window.Dialogs.SettingsAsync(t.Model);
        Probe.Layout();
        // Settings remember their page; another test may have left it elsewhere.
        Probe.Button(t.Window, "General").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Probe.Layout();
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == "Check for new versions");
        await t.Model.CheckForUpdatesNowAsync();
        Assert.Equal(UpdateAnswer.Latest, t.Model.UpdateNow!.Answer);
    }
}
