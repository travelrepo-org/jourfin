using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jourfin.Application;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Jourfin.Infrastructure;
using NodaTime;

// Renders the real application with synthetic projects in a temporary data folder. Usage:
//   dotnet run --project eng/Screenshots -- <output-directory> [--lang de] [--all]
var options = args.Where(a => a.StartsWith("--", StringComparison.Ordinal)).ToArray();
var language = args.SkipWhile(a => a != "--lang").Skip(1).FirstOrDefault() ?? "en";
var output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && a != language) ?? "docs/screenshots");
var all = options.Contains("--all");
Directory.CreateDirectory(output);
var temporary = Path.Combine(Path.GetTempPath(), "jourfin-screenshots-" + Guid.NewGuid());
Directory.CreateDirectory(temporary);
Environment.SetEnvironmentVariable("JOURFIN_DATA_HOME", Path.Combine(temporary, "state"));
Environment.SetEnvironmentVariable("JOURFOLD_DATA_HOME", Path.Combine(temporary, "no-jourfold"));
if (OperatingSystem.IsLinux()) Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", "unix:path=" + Path.Combine(temporary, "no-session-bus"));
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo(language == "de" ? "de-DE" : "en-GB");
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.DefaultThreadCurrentCulture;

try
{
    var now = Instant.FromUtc(2027, 4, 20, 18, 0);
    var session = HeadlessUnitTestSession.StartNew(typeof(ScreenshotApplication));
    // Only the overload for a lambda that returns a value awaits the whole lambda; hence the "return true".
    await session.Dispatch(async () =>
    {
        try
        {
            var store = new LocalStore(Path.Combine(temporary, "state"));
            var window = new MainWindow(store, new FixedClock(now)) { Width = 1440, Height = 900 };
            window.Show();
            var m = window.Model;
            var answers = new ScriptedAnswers(window.Dialogs);
            m.Interaction = answers;
            if (language == "de") m.SetSetting("language", "de");

            async Task Settle(int ms = 200)
            {
                using (window.CaptureRenderedFrame()) { }
                for (var i = 0; i < 4; i++) { await Task.Delay(ms / 4); Dispatcher.UIThread.RunJobs(); }
            }
            async Task Capture(string name)
            {
                await Settle();
                using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
                var path = Path.Combine(output, name + ".png");
                frame.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                Console.WriteLine(path);
            }
            async Task Sheet(string name, Func<Task> open, string closeKey = "Close")
            {
                var task = open();
                await Settle(300);
                await Capture(name);
                var close = window.FindControl<Grid>("DialogLayer")!.GetVisualDescendants().OfType<Button>().Last(b => Avalonia.Automation.AutomationProperties.GetName(b) == m.Strings[closeKey]);
                close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle();
                await task;
            }

            // Synthetic projects: the sample trip's names, invented contents.
            var projects = Path.Combine(temporary, "Projects");
            Directory.CreateDirectory(projects);
            async Task Make(string title, StorageMode mode, Action<ShellModel> fill)
            {
                answers.NewProjects.Enqueue(new NewProjectDraft(Path.Combine(projects, title + ".jourfin"), title, mode));
                await m.NewProjectAsync();
                fill(m);
                await m.SaveAsync();
                await m.CloseAsync();
            }
            await Make("Weekend in Hamburg", StorageMode.Linked, x => x.Run(new AddProduction(Outputs.Create("slideshow", "Hamburg slideshow"))));
            await Make("Odds and ends 2026", StorageMode.Portable, x => x.Run(new AddProduction(Outputs.Create("photobook", "Odds and ends"))));
            await Make("Spring in Japan", StorageMode.Portable, x =>
            {
                x.Run(new AddProduction(Outputs.Create("photobook", "Spring in Japan")));
                x.Run(new AddProduction(Outputs.Create("video", "Spring in Japan")));
                x.Run(new AddProduction(Outputs.Create("slideshow", language == "de" ? "Für Oma" : "For grandma")));
                x.Run(new AddProduction(Outputs.Create("calendar", language == "de" ? "Kalender 2028" : "Calendar 2028")));
                foreach (var chapter in new[] { "Tokyo", "Nikko", "Kyoto", "Nara", "Osaka" })
                    x.Run(new AddChapter(new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual(chapter) }));
            });
            await Capture("start");

            await m.OpenAsync(Path.Combine(projects, "Spring in Japan.jourfin"));
            m.Navigate("Outputs");
            m.Select(new Selection("output", m.Workspace!.Document.Productions[0].Id.Value));
            await Capture("shell-light");
            m.SetSetting("theme", "Dark");
            await Settle(300);
            await Capture("shell-dark");
            m.SetSetting("theme", "Light");
            await Sheet("about", () => window.Dialogs.AboutAsync(m));
            await Sheet("settings", () => window.Dialogs.SettingsAsync(m));
            if (language == "en")
            {
                m.SetSetting("language", "de");
                await Settle(300);
                await Capture("shell-de");
                m.SetSetting("language", "en");
            }
            if (all)
            {
                m.Navigate("Storyboard");
                m.Select(new Selection("chapter", m.Workspace!.Document.Storyboard.Chapters[2].Id.Value));
                await Capture("storyboard");
                m.Navigate("Photos");
                m.Select(null);
                await Capture("photos-empty");
                await Sheet("new-project", () => window.Dialogs.NewProjectAsync(projects, ""));
                await Sheet("new-output", () => window.Dialogs.NewOutputAsync());

                // Release notes and the update notice, with example notes and a release that never goes online.
                var notes = ReleaseNotes.Parse([ExampleNotes.Previous, ExampleNotes.Current]);
                await Sheet("whats-new", () => window.Dialogs.ReleaseNotesAsync(notes.Take(1).ToList(), highlightsOnly: true), "LetsGo");
                await Sheet("version-history", () => window.Dialogs.ReleaseNotesAsync(notes, highlightsOnly: false));
                await m.CloseAsync();
                m.Distribution = AppDistribution.GitHub;
                m.ReleaseSource = _ => Task.FromResult<AppRelease?>(new AppRelease("0.2.0", $"Jourfin 0.2.0 “{CodeNames.For("0.2.0")}”", new Uri("https://github.com/travelrepo-org/jourfin/releases/tag/v0.2.0")));
                await m.CheckForUpdatesAsync();
                await Capture("start-update");
            }
            await m.CloseAsync();
            window.Close();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            Environment.ExitCode = 1;
        }
        return true;
    }, CancellationToken.None);
    // Dispatch resumes on the session's own thread, and disposing the session there would wait for itself.
    await Task.Run(session.Dispose).ConfigureAwait(false);
}
finally
{
    try { Directory.Delete(temporary, recursive: true); } catch (IOException) { }
}

/// <summary>The application for headless capture.</summary>
public sealed class ScreenshotApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>A clock that always says the same time.</summary>
public sealed class FixedClock(Instant now) : IClock
{
    public Instant GetCurrentInstant() => now;
}

/// <summary>Answers the new-project dialog with a script; everything else is the real dialog.</summary>
public sealed class ScriptedAnswers(Dialogs real) : IInteraction
{
    public Queue<NewProjectDraft> NewProjects { get; } = new();
    public Task<NewProjectDraft?> NewProjectAsync(string folder, string title) => Task.FromResult<NewProjectDraft?>(NewProjects.Dequeue());
    public Task<NewOutputDraft?> NewOutputAsync() => real.NewOutputAsync();
    public Task<string?> OpenProjectAsync() => Task.FromResult<string?>(null);
    public Task<string?> FolderAsync(string title) => Task.FromResult<string?>(null);
    public Task<string?> PromptAsync(string title, string initial = "") => real.PromptAsync(title, initial);
    public Task<bool> ConfirmAsync(string title, string message, string confirm, bool danger = false) => real.ConfirmAsync(title, message, confirm, danger);
    public Task<string?> PaletteAsync(IReadOnlyList<Choice> commands) => real.PaletteAsync(commands);
    public Task SettingsAsync(ShellModel model) => real.SettingsAsync(model);
    public Task AboutAsync(ShellModel model) => real.AboutAsync(model);
    public Task ReleaseNotesAsync(IReadOnlyList<Jourfin.Application.ReleaseNote> releases, bool highlightsOnly) => Task.CompletedTask;
    public Task CopyAsync(string text) => Task.CompletedTask;
    public void Open(string target) { }
    public void Toast(string message) { }
}

/// <summary>Example release notes for the capture of What's new and the version history; not a real release.</summary>
internal static class ExampleNotes
{
    public const string Previous = """
        version: 0.1.0-rc.1
        date: 2027-04-01
        highlights:
          - icon: book-open
            en: "A first look at the window and the project file."
            de: "Ein erster Blick auf das Fenster und die Projektdatei."
        """;

    public const string Current = """
        version: 0.1.0
        date: 2027-04-20
        highlights:
          - icon: book-open
            en: "Projects for photo books, slideshows, videos and calendars live in one .jourfin file that keeps what it does not know."
            de: "Projekte für Fotobücher, Diashows, Videos und Kalender stecken in einer .jourfin-Datei, die bewahrt, was sie nicht kennt."
          - icon: layout-grid
            en: "Chapters and outputs in a window that looks like Jourfold's, in English and German, light and dark."
            de: "Kapitel und Ausgaben in einem Fenster, das aussieht wie Jourfold, auf Deutsch und Englisch, hell und dunkel."
        changes:
          - en: "The jourfin command creates, inspects and checks projects."
            de: "Der Befehl jourfin legt Projekte an, zeigt und prüft sie."
        fixes:
          - en: "Example entry."
            de: "Beispieleintrag."
        """;
}
