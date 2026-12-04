using Avalonia.Headless.XUnit;
using Jourfin.Core.Model;
using Jourfin.Tests.Geo;
using NodaTime;

namespace Jourfin.Tests.Desktop;

/// <summary>The Tracks page with recordings (T05): import, join suggestions, duplicates and the range of a history.</summary>
public sealed class TracksPageTests
{
    private static string Write(TestWindow t, string name, byte[] bytes)
    {
        var path = t.File(Path.Combine("Downloads", name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [AvaloniaFact]
    public async Task RecordingsPickedAppearWithAJoinSuggestionThatCanBeDeclined()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var files = Enumerable.Range(0, 5).Select(i => Write(t, $"log-{i}.gpx", RecordingSamples.Gpx(RecordingSamples.Walk(5, RecordingSamples.Start + Duration.FromMinutes(5 * i))))).ToList();
        t.Answers.PickedRecordings.Enqueue(files);
        await t.Model.AddRecordingsAsync();
        Probe.Layout();
        Assert.Equal("Tracks", t.Model.Page);
        Assert.Contains(t.Answers.Toasts, x => x.StartsWith("5 recordings added", StringComparison.Ordinal));
        var texts = Probe.Texts(t.Window).ToList();
        Assert.Contains("Join 5 recordings into one track?", texts);
        Assert.Contains(texts, x => x.Contains("Thu 8 Apr 2027", StringComparison.Ordinal) && x.Contains("GPX", StringComparison.Ordinal));
        Probe.Click(t.Window, "Keep 5 separate");
        Probe.Layout();
        Assert.DoesNotContain("Join 5 recordings into one track?", Probe.Texts(t.Window));
    }

    [AvaloniaFact]
    public async Task ADuplicateIsShownAsAReferenceAndCanBeSwapped()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var walk = RecordingSamples.Walk();
        var dense = Enumerable.Range(0, 175).Select(i => new Jourfin.Geo.Recordings.GeoSample(RecordingSamples.Start + Duration.FromSeconds(i * 10), 34.6851 + 0.00013 * i / 6.0, 135.8430 - 0.00011 * i / 6.0, 100 + 0.4 * i / 6.0)).ToList();
        await t.Model.ImportRecordingsAsync([Write(t, "nara.gpx", RecordingSamples.Gpx(walk)), Write(t, "nara.fit", RecordingSamples.Fit(dense))]);
        Probe.Layout();
        Assert.Contains(Probe.Texts(t.Window), x => x.StartsWith("Looks like the same way as", StringComparison.Ordinal) && x.EndsWith("Kept as a reference.", StringComparison.Ordinal));
        Probe.Click(t.Window, "Use this one");
        Probe.Layout();
        Assert.False(t.Model.Workspace!.Document.Recordings.Single(r => r.SourceFormat == "gpx").ReferenceOnly.Value);
    }

    [AvaloniaFact]
    public async Task AGoogleHistoryAsksForTheRangeAndOffersTheTripDates()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var walk = RecordingSamples.Walk();
        IReadOnlyList<(string Label, TimeRange Range)>? offered = null;
        t.Answers.Ranges.Enqueue((history, suggestions) =>
        {
            offered = suggestions;
            return new TimeRange(Instant.FromUtc(2027, 4, 7, 15, 0), Instant.FromUtc(2027, 4, 8, 15, 0));
        });
        await t.Model.ImportRecordingsAsync([Write(t, "Records.json", RecordingSamples.GoogleRecords(walk))]);
        Assert.NotNull(offered);
        var recording = Assert.Single(t.Model.Workspace!.Document.Recordings);
        Assert.Equal(("google-history", walk.Count), (recording.SourceFormat, recording.Points.Count()));
        Probe.Layout();
        Assert.Contains(Probe.Texts(t.Window), x => x.Contains("Google location history", StringComparison.Ordinal) && x.Contains("only the chosen range", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void DroppedTrackFilesAreRecognisedAsRecordings()
    {
        using var t = new TestWindow();
        var walk = RecordingSamples.Walk();
        Assert.True(Jourfin.Desktop.ShellModel.IsRecordingFile(Write(t, "nara.gpx", RecordingSamples.Gpx(walk))));
        Assert.True(Jourfin.Desktop.ShellModel.IsRecordingFile(Write(t, "export.zip", RecordingSamples.Dawarich(walk))));
        Assert.True(Jourfin.Desktop.ShellModel.IsRecordingFile(Write(t, "Records.json", RecordingSamples.GoogleRecords(walk))));
        Assert.False(Jourfin.Desktop.ShellModel.IsRecordingFile(Write(t, "settings.json", "{\"theme\":\"dark\"}"u8.ToArray())));
        Assert.False(Jourfin.Desktop.ShellModel.IsRecordingFile(Write(t, "DSC04800.JPG", [0xFF, 0xD8, 0xFF])));
    }

    [AvaloniaFact]
    public async Task InGermanTheTracksPageSpeaksGerman()
    {
        using var t = new TestWindow();
        t.Model.SetSetting("language", "de");
        await t.CreateAsync();
        await t.Model.ImportRecordingsAsync([Write(t, "nara.gpx", RecordingSamples.Gpx(RecordingSamples.Walk()))]);
        Probe.Layout();
        var texts = Probe.Texts(t.Window).ToList();
        Assert.Contains("AUFZEICHNUNGEN NOCH IN KEINEM TRACK", texts);
        Assert.Contains("Aufzeichnungen hier ablegen", texts);
        Assert.True(texts.Any(x => x.Contains("8 Apr", StringComparison.Ordinal) && x.Contains("2027", StringComparison.Ordinal)), string.Join(" | ", texts));
    }
}
