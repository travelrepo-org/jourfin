using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Jourfin.Tests.Trips;

namespace Jourfin.Tests.Desktop;

/// <summary>The Trips page and the header's trip state (T04 §§5–6), in English and German.</summary>
public sealed class TripsPageTests
{
    private static async Task<TestWindow> Linked(string language = "en")
    {
        var t = new TestWindow();
        if (language != "en") t.Model.SetSetting("language", language);
        await t.CreateAsync();
        var trip = t.File("Spring in Japan");
        await TripFixtures.SpringInJapanAsync(trip, TestContext.Current.CancellationToken);
        t.Answers.Folder = trip;
        t.Model.Navigate("Trips");
        Probe.Layout();
        Probe.Click(t.Window, language == "de" ? "Reise verknüpfen" : "Link a trip");
        await Probe.Until(() => t.Model.Workspace!.Document.TripSnapshots.Count == 1, 20000);
        Probe.Layout();
        return t;
    }

    [AvaloniaFact]
    public async Task ALinkedTripShowsItsDaysPlacesJourneysAndState()
    {
        using var t = await Linked();
        var texts = Probe.Texts(t.Window);
        Assert.Contains("Spring in Japan", texts);
        Assert.Contains(texts, x => x.Contains("2 Apr – 9 Apr 2027", StringComparison.Ordinal) && x.Contains("Asia/Tokyo", StringComparison.Ordinal)
            && x.Contains("8 days", StringComparison.Ordinal) && x.Contains("18 places", StringComparison.Ordinal) && x.Contains("5 journeys", StringComparison.Ordinal));
        Assert.Contains("Trip up to date", texts);
        Assert.Contains(t.Answers.Toasts, x => x == "Linked Spring in Japan");
        Assert.Equal(8, t.Model.Workspace!.Document.Storyboard.Chapters.Count);
        Assert.NotNull(Probe.Button(t.Window, "Update from trip"));
        Assert.Contains(Probe.All<ComboBox>(t.Window), c => Avalonia.Automation.AutomationProperties.GetName(c) == "Follow the trip");
    }

    [AvaloniaFact]
    public async Task UnlinkingAsksAndCanBeUndone()
    {
        using var t = await Linked();
        t.Answers.Confirms.Enqueue(true);
        Probe.Click(t.Window, "Unlink");
        await Probe.Until(() => t.Model.Workspace!.Document.Trips.Count == 0);
        Assert.Empty(t.Model.Workspace!.Document.Storyboard.Chapters);
        Assert.True(t.Model.Workspace.Bus.Undo().Succeeded);
        Assert.Single(t.Model.Workspace.Document.Trips);
    }

    [AvaloniaFact]
    public async Task InGermanTheTripPageSpeaksGerman()
    {
        using var t = await Linked("de");
        var texts = Probe.Texts(t.Window);
        Assert.Contains(texts, x => x.Contains("8 Tage", StringComparison.Ordinal) && x.Contains("18 Orte", StringComparison.Ordinal));
        Assert.Contains("Reise aktuell", texts);
        Assert.NotNull(Probe.Button(t.Window, "Aus der Reise aktualisieren"));
        Assert.NotNull(Probe.Button(t.Window, "Lösen"));
    }
}
