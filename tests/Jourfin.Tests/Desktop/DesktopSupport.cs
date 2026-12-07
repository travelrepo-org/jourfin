using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Jourfin.Infrastructure;
using NodaTime;


[assembly: AvaloniaTestApplication(typeof(Jourfin.Tests.Desktop.TestBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Jourfin.Tests.Desktop;

/// <summary>Tests read English text unless they choose a language themselves.</summary>
internal static class TestCulture
{
    [ModuleInitializer]
    internal static void UseEnglish() => CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
}

public static class TestBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        Environment.SetEnvironmentVariable("JOURFIN_DATA_HOME", Path.Combine(Path.GetTempPath(), "jourfin-headless-" + Guid.NewGuid()));
        Environment.SetEnvironmentVariable("JOURFOLD_DATA_HOME", Path.Combine(Path.GetTempPath(), "jourfin-headless-no-jourfold-" + Guid.NewGuid()));
        // Headless rendering has no system fonts to draw ⌘ with, so the tests read shortcuts as Ctrl everywhere.
        Shortcuts.Mac = false;
        return AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

/// <summary>Scripted answers instead of dialogs; records toasts.</summary>
public sealed class TestInteraction(Dialogs real) : IInteraction
{
    public Queue<NewProjectDraft?> NewProjects { get; } = new();
    public Queue<NewOutputDraft?> NewOutputs { get; } = new();
    public Queue<string?> Answers { get; } = new();
    public Queue<bool> Confirms { get; } = new();
    public List<string> Toasts { get; } = [];
    public string? OpenPath { get; set; }

    public Task<NewProjectDraft?> NewProjectAsync(string folder, string title) => Task.FromResult(NewProjects.Count > 0 ? NewProjects.Dequeue() : null);
    public Task<NewOutputDraft?> NewOutputAsync() => Task.FromResult(NewOutputs.Count > 0 ? NewOutputs.Dequeue() : null);
    public Task<string?> OpenProjectAsync() => Task.FromResult(OpenPath);
    public Queue<IReadOnlyList<string>> PickedMedia { get; } = new();
    public string? Folder { get; set; }
    public Task<IReadOnlyList<string>> PickMediaAsync() => Task.FromResult(PickedMedia.Count > 0 ? PickedMedia.Dequeue() : []);
    public Task<string?> FolderAsync(string title) => Task.FromResult(Folder);
    public Queue<IReadOnlyList<string>> PickedRecordings { get; } = new();
    public Task<IReadOnlyList<string>> PickRecordingsAsync() => Task.FromResult(PickedRecordings.Count > 0 ? PickedRecordings.Dequeue() : []);
    public Queue<Func<Jourfin.Application.Recordings.HistoryFile, IReadOnlyList<(string Label, Jourfin.Core.Model.TimeRange Range)>, Jourfin.Core.Model.TimeRange?>> Ranges { get; } = new();
    public Task<Jourfin.Core.Model.TimeRange?> HistoryRangeAsync(Jourfin.Application.Recordings.HistoryFile history, IReadOnlyList<(string Label, Jourfin.Core.Model.TimeRange Range)> suggestions, Jourfin.Application.Timeline.DayZones zones) =>
        Task.FromResult(Ranges.Count > 0 ? Ranges.Dequeue()(history, suggestions) : null);
    public Task<string?> PromptAsync(string title, string initial = "") => Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : null);
    public Task<bool> ConfirmAsync(string title, string message, string confirm, bool danger = false) => Task.FromResult(Confirms.Count > 0 && Confirms.Dequeue());
    public Task<string?> PaletteAsync(IReadOnlyList<Choice> commands) => Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : null);
    public Task SettingsAsync(ShellModel model) => real.SettingsAsync(model);
    public Task AboutAsync(ShellModel model) => real.AboutAsync(model);
    public List<(IReadOnlyList<Jourfin.Application.ReleaseNote> Releases, bool HighlightsOnly)> ReleaseNotes { get; } = [];
    public Task ReleaseNotesAsync(IReadOnlyList<Jourfin.Application.ReleaseNote> releases, bool highlightsOnly)
    {
        ReleaseNotes.Add((releases, highlightsOnly));
        return Task.CompletedTask;
    }
    public Task CopyAsync(string text) => Task.CompletedTask;
    public void Open(string target) { }
    public void Toast(string message) => Toasts.Add(message);
    public List<ExportSession> Exports { get; } = [];
    /// <summary>Records the session and, when set, runs it as the dialog's Export button would.</summary>
    public bool RunExports { get; set; }
    public async Task ExportAsync(ExportSession session)
    {
        Exports.Add(session);
        if (RunExports && session.CanStart) await session.RunAsync(null, CancellationToken.None);
    }
    public Task PresetsAsync(ShellModel model) => real.PresetsAsync(model);
    /// <summary>The browser as a script: scans, keeps its filter, and imports what it selected (all that passes) unless told not to.</summary>
    public bool ImportFromBrowser { get; set; } = true;
    public Queue<ImmichDraft?> ImmichDrafts { get; } = new();
    public Task<ImmichDraft?> AddImmichAsync(ShellModel model) => Task.FromResult(ImmichDrafts.Count > 0 ? ImmichDrafts.Dequeue() : null);
    public Task ConnectAssistantAsync(ShellModel model) => real.ConnectAssistantAsync(model);
    public string? FontFile { get; set; }
    public Task<string?> PickFontAsync() => Task.FromResult(FontFile);
    public List<ImportBrowser> Browsers { get; } = [];
    /// <summary>Runs after the first scan, as a person would choose albums or filters; then the browser scans again.</summary>
    public Func<ImportBrowser, Task>? OnBrowser { get; set; }
    public async Task<bool> ImportBrowserAsync(ImportBrowser browser)
    {
        Browsers.Add(browser);
        await browser.ScanAsync(null, CancellationToken.None);
        if (OnBrowser is { } script) await script(browser);
        return ImportFromBrowser;
    }
}

/// <summary>A window on a fresh data folder with scripted answers.</summary>
public sealed class TestWindow : IDisposable
{
    public static readonly Instant Now = Instant.FromUtc(2027, 4, 20, 18, 0);

    public TestWindow(string? data = null)
    {
        Data = data ?? Path.Combine(Path.GetTempPath(), "jourfin-ui-" + Guid.NewGuid().ToString("N"));
        Store = new LocalStore(Path.Combine(Data, "state"));
        Window = new MainWindow(Store, new FixedClock(Now)) { Width = 1440, Height = 900 };
        Answers = new TestInteraction(Window.Dialogs);
        Window.Model.Interaction = Answers;
        // Never the person's keyring: keys in tests stay in memory.
        Window.Model.Secrets = new Jourfin.Tests.Media.MemorySecrets();
        // No endpoint in the test data folder unless a test asks for one.
        Window.Model.ListenForAssistants = false;
        Window.Show();
        Probe.Layout();
    }

    public string Data { get; }
    public LocalStore Store { get; }
    public MainWindow Window { get; }
    public ShellModel Model => Window.Model;
    public TestInteraction Answers { get; }

    public string File(string name) => Path.Combine(Data, name);

    /// <summary>Creates and opens a project through the start screen's "New project".</summary>
    public async Task<string> CreateAsync(string title = "Spring in Japan", StorageMode mode = StorageMode.Portable)
    {
        var path = File(title + ".jourfin");
        Answers.NewProjects.Enqueue(new NewProjectDraft(path, title, mode));
        await Model.NewProjectAsync();
        Probe.Layout();
        return path;
    }

    public void Dispose()
    {
        Model.Dispose();
        Window.Close();
        Jourfin.Tests.Format.TempFolder.Delete(Data);
    }
}

public static class Probe
{
    public static void Layout() => Dispatcher.UIThread.RunJobs();

    public static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();

    public static string? Name(Control c) => AutomationProperties.GetName(c) is { Length: > 0 } n ? n : c is Button { Content: string s } ? s : null;

    public static Button Button(Visual root, string label) => All<Button>(root).First(b => Name(b) == label);

    public static void Click(Visual root, string label) => Button(root, label).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    public static Control Host(MainWindow w, string name) => w.FindControl<Control>(name)!;

    public static IEnumerable<string> Texts(Visual root) => All<TextBlock>(root).Select(t => t.Text ?? "");

    public static Control Sheet(MainWindow w) => (Control)w.FindControl<Grid>("DialogLayer")!.Children.Last();

    public static async Task Until(Func<bool> condition, int timeoutMs = 4000)
    {
        bool Met()
        {
            try
            {
                return condition();
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
        for (var waited = 0; waited < timeoutMs && !Met(); waited += 20)
        {
            await Task.Delay(20);
            Layout();
        }
        Assert.True(condition(), "Condition not met in time.");
    }
}

/// <summary>A clock that always says the same time.</summary>
public sealed class FixedClock(Instant now) : IClock
{
    public Instant GetCurrentInstant() => now;
}
