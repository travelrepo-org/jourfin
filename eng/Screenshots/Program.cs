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
            // Never the keyring of whoever runs the tool.
            m.Secrets = new NoKeyring();
            m.ListenForAssistants = false;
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
            async Task Make(string title, StorageMode mode, Func<ShellModel, Task> fill)
            {
                answers.NewProjects.Enqueue(new NewProjectDraft(Path.Combine(projects, title + ".jourfin"), title, mode));
                await m.NewProjectAsync();
                await fill(m);
                await m.SaveAsync();
                await m.CloseAsync();
            }
            await Make("Weekend in Hamburg", StorageMode.Linked, x => { x.Run(new AddProduction(Outputs.Create("slideshow", "Hamburg slideshow"))); return Task.CompletedTask; });
            await Make("Odds and ends 2026", StorageMode.Portable, x => { x.Run(new AddProduction(Outputs.Create("photobook", "Odds and ends"))); return Task.CompletedTask; });
            // The sample trip as a TravelRepo repository, built as the tests build it (tests/fixtures/trips/README.md).
            var trip = Path.Combine(temporary, "Trips", "Spring in Japan");
            await Jourfin.Tests.Trips.TripFixtures.SpringInJapanAsync(trip);
            // Synthetic photos for the sample trip: painted scenes in flat colours, never real photographs. The first
            // few carry times and places along the trip (tests/example-data.yaml).
            var photos = Path.Combine(temporary, "Camera");
            var spots = new (string Name, double Lat, double Lon, int Day, int Hour)[]
            {
                ("Senso-ji", 35.7148, 139.7967, 2, 11), ("Tsukiji", 35.6654, 139.7707, 2, 9), ("teamLab Planets", 35.6491, 139.7898, 2, 16),
                ("Nikko Toshogu", 36.7581, 139.5989, 3, 11), ("Kegon Falls", 36.7383, 139.5014, 3, 14), ("Kyoto Station", 34.9858, 135.7588, 4, 11),
                ("Fushimi Inari", 34.9671, 135.7727, 4, 15), ("Arashiyama", 35.0170, 135.6713, 5, 9), ("Nishiki Market", 35.0050, 135.7649, 5, 12),
                ("Nara Park", 34.6851, 135.8430, 6, 10), ("Nara Park", 34.6860, 135.8410, 6, 13), ("Kansai Airport", 34.4320, 135.2304, 7, 10),
            };
            for (var i = 0; i < 24; i++)
            {
                var spot = spots[i % spots.Length];
                SamplePhotos.Write(Path.Combine(photos, $"DSC0{4800 + i}.JPG"), i, new DateTime(2027, 4, 2 + spot.Day, spot.Hour, (i * 7) % 60, 0), i < 18 ? (spot.Lat, spot.Lon) : null);
            }
            await Make("Spring in Japan", StorageMode.Portable, async x =>
            {
                x.Run(new AddProduction(Outputs.Create("photobook", "Spring in Japan")));
                x.Run(new AddProduction(Outputs.Create("video", "Spring in Japan")));
                x.Run(new AddProduction(Outputs.Create("slideshow", language == "de" ? "Für Oma" : "For grandma")));
                var calendar2028 = Outputs.Create("calendar", language == "de" ? "Kalender 2028" : "Calendar 2028");
                x.Run(new AddProduction(calendar2028 with { Calendar = calendar2028.Calendar! with { Start = new NodaTime.YearMonth(2028, 1), Locale = language } }));
                await x.LinkTripAsync(trip);
            });
            await Capture("start");

            await m.OpenAsync(Path.Combine(projects, "Spring in Japan.jourfin"));
            await m.ImportAsync([photos], null);
            m.Navigate("Photos");
            m.SelectMedia(m.VisibleMedia()[4].Id.Value, false);
            await Settle(600);
            await Capture("photos");
            m.Select(null);
            m.SelectedMedia.Clear();
            m.Navigate("Map");
            await Capture("map");
            m.Navigate("Trips");
            await Settle(300);
            await Capture("trips");

            // Recordings: the walk in Nara Park from a phone in five files and from a watch, synthetic like the tests'.
            var tracks = Path.Combine(temporary, "Recordings");
            Directory.CreateDirectory(tracks);
            var phone = Enumerable.Range(0, 5).Select(i =>
            {
                var path = Path.Combine(tracks, $"2027-04-08-10{6 * i:00}.gpx");
                File.WriteAllBytes(path, Jourfin.Tests.Geo.RecordingSamples.Gpx(Jourfin.Tests.Geo.RecordingSamples.Walk(6, Jourfin.Tests.Geo.RecordingSamples.Start + NodaTime.Duration.FromMinutes(6 * i)).Select((p, k) => p with { Latitude = p.Latitude + 0.00078 * i, Longitude = p.Longitude - 0.00066 * i }).ToList(), "GPSLogger"));
                return path;
            }).ToList();
            var watch = Path.Combine(tracks, "Nara Park.fit");
            File.WriteAllBytes(watch, Jourfin.Tests.Geo.RecordingSamples.Fit(Enumerable.Range(0, 175).Select(i => new Jourfin.Geo.Recordings.GeoSample(Jourfin.Tests.Geo.RecordingSamples.Start + NodaTime.Duration.FromSeconds(i * 10), 34.6851 + 0.00013 * i / 6.0, 135.8430 - 0.00011 * i / 6.0, 100 + 0.4 * i / 6.0)).ToList()));
            // The same walk logged by the phone as one file: a duplicate of the watch's, which is more precise.
            var whole = Path.Combine(tracks, "Nara walk (phone).gpx");
            File.WriteAllBytes(whole, Jourfin.Tests.Geo.RecordingSamples.Gpx(Jourfin.Tests.Geo.RecordingSamples.Walk(), "Pixel GPS"));
            await m.ImportRecordingsAsync([.. phone, watch, whole]);
            m.Navigate("Tracks");
            await m.SaveAsync();
            await Settle(300);
            await Capture("tracks");

            // The Timeline on the day in Nara: the plan, the walk recorded by the phone and the watch, the photos.
            m.Navigate("Timeline");
            m.TimelineDate = new NodaTime.LocalDate(2027, 4, 8);
            m.Refresh();
            await Settle(400);
            await Capture("timeline");
            if (all)
            {
                m.SetSetting("theme", "Dark");
                await Settle(300);
                await Capture("timeline-dark");
                m.SetSetting("theme", "Light");
                m.TimelineMode = "Cameras";
                m.Refresh();
                await Settle(200);
                await Capture("timeline-cameras");
                m.TimelineMode = "Days";
            }
            if (all)
            {
                var history = new Jourfin.Application.Recordings.HistoryFile("Records.json", Jourfin.Geo.Recordings.RecordingReaders.Default.Read("Records.json", Jourfin.Tests.Geo.RecordingSamples.GoogleRecords(Jourfin.Tests.Geo.RecordingSamples.Walk()))!);
                await Sheet("history-range", () => window.Dialogs.HistoryRangeAsync(history, m.RangeSuggestions(history, m.HistoryZones()), m.HistoryZones()));
                await Sheet("editor-map-question", () => window.Dialogs.ConfirmAsync(m.Strings["EditorMapTitle"], m.Strings.Format("EditorMapBody", Jourfin.Infrastructure.EditorMap.Host(m.EditorProvider)), m.Strings["EditorMapTurnOn"]), "Cancel");
            }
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

            // The track editor: the hike to Kegon Falls with its lunch break, the stretch around the lunch selected.
            var (kegon, _) = Jourfin.Tests.Geo.RecordingSamples.Kegon();
            var hike = Path.Combine(tracks, "Kegon Falls.gpx");
            File.WriteAllBytes(hike, Jourfin.Geo.Recordings.GpxWriter.Write(new Jourfin.Geo.Recordings.RecordingData("gpx", "Kegon Falls", "Forerunner 265",
                [kegon.Select(p => new Jourfin.Geo.Recordings.GeoSample(p.Time, p.Latitude, p.Longitude, p.Elevation)).ToList()], [], [])));
            await m.ImportRecordingsAsync([hike]);
            // The whole hike, not the short track the trip's Kegon Falls item suggests from the same recording.
            var kegonTrack = m.Workspace!.Document.Tracks.Where(t => t.Name.Contains("Kegon", StringComparison.Ordinal)).MaxBy(t => m.Built(t).Total.DistanceMetres)!;
            m.OpenTrackEditor(kegonTrack.Id);
            if (m.EditorBuilt() is { } editing)
            {
                var from = Jourfin.Application.Recordings.TrackEditing.MetresAt(editing.Points, NodaTime.Instant.FromUtc(2027, 4, 5, 2, 40)) ?? 0;
                var to = Jourfin.Application.Recordings.TrackEditing.MetresAt(editing.Points, NodaTime.Instant.FromUtc(2027, 4, 5, 4, 0)) ?? 0;
                m.SelectRange(new Jourfin.Application.Recordings.TrackRange(from, to));
            }
            await Settle(400);
            await Capture("track-editor");
            if (all)
            {
                m.SetSetting("theme", "Dark");
                await Settle(300);
                await Capture("track-editor-dark");
                m.SetSetting("theme", "Light");
                m.SetTool(TrackTool.Draw);
                await Settle(200);
                await Capture("track-draw");
                m.SetTool(TrackTool.Select);
            }
            m.CloseTrackEditor();
            // The storyboard with its suggested photos, and the page editor on the first draft with a photo selected.
            m.Navigate("Storyboard");
            m.Select(new Selection("chapter", m.Workspace!.Document.Storyboard.Chapters[2].Id.Value));
            await Capture("storyboard");
            if (all)
            {
                m.Navigate("Photos");
                m.Select(null);
                await Capture("photos-empty");
                await Sheet("new-project", () => window.Dialogs.NewProjectAsync(projects, ""));
                await Sheet("new-output", () => window.Dialogs.NewOutputAsync());
            }
            await m.BuildDraftAsync();
            var book = m.OpenProduction!;
            m.OpenPageInEditor(book.Pages[Math.Min(2, book.Pages.Count - 1)].Id.Value);
            if (m.OpenPage!.Elements.OfType<Jourfin.Core.Model.PhotoElement>().FirstOrDefault() is { } photo) m.SelectElement(photo.Id.Value);
            await Settle(400);
            await Capture("editor");
            // The calendar: the library spread over the months by hand, January open with the month strip below.
            var calendar = m.Workspace!.Document.Productions.First(p => p.Kind == Jourfin.Core.Model.ProductionKind.Calendar);
            m.OpenOutput(calendar.Id.Value);
            await Settle(200);
            m.SpreadOverMonths();
            m.OpenPageInEditor(m.OpenProduction!.Pages[1].Id.Value);
            m.Select(new Selection("output", calendar.Id.Value));
            await Settle(400);
            await Capture("calendar");
            m.OpenOutput(book.Id.Value);
            m.OpenPageInEditor(book.Pages[Math.Min(2, book.Pages.Count - 1)].Id.Value);
            await Settle(200);
            if (all)
            {
                m.SetSetting("theme", "Dark");
                await Settle(300);
                await Capture("editor-dark");
                m.SetSetting("theme", "Light");
                m.SetSetting("language", language == "de" ? "en" : "de");
                await Settle(300);
                await Capture(language == "de" ? "editor-en" : "editor-de");
                m.SetSetting("language", language);
                m.SelectElement(null);
                await Sheet("export", () => window.Dialogs.ExportAsync(m.StartExport(book.Id.Value)!), "Cancel");
                await Sheet("presets", () => window.Dialogs.PresetsAsync(m));
                // The import browser over the camera folder, filtered to the trip: a dozen more painted photos not imported yet.
                for (var i = 24; i < 36; i++)
                {
                    var spot = spots[i % spots.Length];
                    SamplePhotos.Write(Path.Combine(photos, $"DSC0{4800 + i}.JPG"), i, new DateTime(2027, 4, 2 + spot.Day, spot.Hour + 1, (i * 7) % 60, 0), (spot.Lat, spot.Lon));
                }
                var cameraSource = new Jourfin.Core.Model.MediaSource { Id = Jourfin.Core.Id<Jourfin.Core.Model.MediaSource>.New(), Kind = Jourfin.Core.Model.SourceKind.Folder, Name = "Camera", Root = photos };
                m.Run(new AddSource(cameraSource));
                await Sheet("add-immich", () => window.Dialogs.AddImmichAsync(m), "Cancel");
                await Sheet("connect-assistant", () => window.Dialogs.ConnectAssistantAsync(m));
                await Sheet("import-browser", async () =>
                {
                    var browser = m.NewImportBrowser([cameraSource]);
                    await window.Dialogs.ImportBrowserAsync(browser);
                }, "Cancel");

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

/// <summary>Keys in memory for the capture, never in a keyring.</summary>
public sealed class NoKeyring : Jourfin.Core.Abstractions.ISecretStore
{
    private readonly Dictionary<string, string> values = [];
    public bool SessionOnly => false;
    public Task<string?> ReadAsync(string key, CancellationToken cancellation = default) => Task.FromResult(values.GetValueOrDefault(key));
    public Task WriteAsync(string key, string value, CancellationToken cancellation = default) { values[key] = value; return Task.CompletedTask; }
    public Task DeleteAsync(string key, CancellationToken cancellation = default) { values.Remove(key); return Task.CompletedTask; }
}

/// <summary>Answers the new-project dialog with a script; everything else is the real dialog.</summary>
public sealed class ScriptedAnswers(Dialogs real) : IInteraction
{
    public Queue<NewProjectDraft> NewProjects { get; } = new();
    public Task<NewProjectDraft?> NewProjectAsync(string folder, string title) => Task.FromResult<NewProjectDraft?>(NewProjects.Dequeue());
    public Task<NewOutputDraft?> NewOutputAsync() => real.NewOutputAsync();
    public Task<string?> OpenProjectAsync() => Task.FromResult<string?>(null);
    public Task<string?> FolderAsync(string title) => Task.FromResult<string?>(null);
    public Task<IReadOnlyList<string>> PickMediaAsync() => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<IReadOnlyList<string>> PickRecordingsAsync() => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<Jourfin.Core.Model.TimeRange?> HistoryRangeAsync(Jourfin.Application.Recordings.HistoryFile history, IReadOnlyList<(string Label, Jourfin.Core.Model.TimeRange Range)> suggestions, Jourfin.Application.Timeline.DayZones zones) =>
        real.HistoryRangeAsync(history, suggestions, zones);
    public Task<string?> PromptAsync(string title, string initial = "") => real.PromptAsync(title, initial);
    public Task<bool> ConfirmAsync(string title, string message, string confirm, bool danger = false) => real.ConfirmAsync(title, message, confirm, danger);
    public Task<string?> PaletteAsync(IReadOnlyList<Choice> commands) => real.PaletteAsync(commands);
    public Task SettingsAsync(ShellModel model) => real.SettingsAsync(model);
    public Task AboutAsync(ShellModel model) => real.AboutAsync(model);
    public Task ReleaseNotesAsync(IReadOnlyList<Jourfin.Application.ReleaseNote> releases, bool highlightsOnly) => Task.CompletedTask;
    public Task CopyAsync(string text) => Task.CompletedTask;
    public void Open(string target) { }
    public void Toast(string message) { }
    public Task ExportAsync(ExportSession session) => real.ExportAsync(session);
    public Task PresetsAsync(ShellModel model) => real.PresetsAsync(model);
    public Task<bool> ImportBrowserAsync(ImportBrowser browser) => real.ImportBrowserAsync(browser);
    public Task<ImmichDraft?> AddImmichAsync(ShellModel model) => real.AddImmichAsync(model);
    public Task ConnectAssistantAsync(ShellModel model) => real.ConnectAssistantAsync(model);
    public Task<string?> PickFontAsync() => Task.FromResult<string?>(null);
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

/// <summary>Painted stand-ins for photos: a sky, hills and a sun in the sample trip's colours, with EXIF time and place.</summary>
internal static class SamplePhotos
{
    private static readonly string[] Skies = ["#9CC3DA", "#F2C6A0", "#B9D7C8", "#D8C1E0", "#F4DFA0", "#A8C8E8"];
    private static readonly string[] Hills = ["#3F6F5B", "#7A5C3E", "#4F7A8E", "#8E5A6A", "#5E7F3A", "#2F5A6E"];

    public static void Write(string path, int seed, DateTime taken, (double Lat, double Lon)? at)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SkiaSharp.SKBitmap(1200, 800);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            var sky = SkiaSharp.SKColor.Parse(Skies[seed % Skies.Length]);
            var hill = SkiaSharp.SKColor.Parse(Hills[(seed / 2) % Hills.Length]);
            using var gradient = new SkiaSharp.SKPaint { Shader = SkiaSharp.SKShader.CreateLinearGradient(new SkiaSharp.SKPoint(0, 0), new SkiaSharp.SKPoint(0, 800), [sky, sky.WithAlpha(200)], SkiaSharp.SKShaderTileMode.Clamp) };
            canvas.DrawRect(0, 0, 1200, 800, gradient);
            using var sun = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#FFF4D6"), IsAntialias = true };
            canvas.DrawCircle(250 + seed * 37 % 700, 220 + seed * 13 % 120, 70, sun);
            using var far = new SkiaSharp.SKPaint { Color = hill.WithAlpha(150), IsAntialias = true };
            using var near = new SkiaSharp.SKPaint { Color = hill, IsAntialias = true };
            using var back = new SkiaSharp.SKPath();
            back.MoveTo(0, 520);
            back.CubicTo(300, 380 - seed % 5 * 20, 600, 560, 1200, 430);
            back.LineTo(1200, 800);
            back.LineTo(0, 800);
            canvas.DrawPath(back, far);
            using var front = new SkiaSharp.SKPath();
            front.MoveTo(0, 640);
            front.CubicTo(400, 560, 800, 720, 1200, 600 - seed % 3 * 30);
            front.LineTo(1200, 800);
            front.LineTo(0, 800);
            canvas.DrawPath(front, near);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85);
        File.WriteAllBytes(path, Exif.Insert(jpeg.ToArray(), taken, at));
    }
}

/// <summary>The smallest EXIF a camera writes: capture time with its offset, the camera, and GPS when known.</summary>
internal static class Exif
{
    public static byte[] Insert(byte[] jpeg, DateTime taken, (double Lat, double Lon)? at)
    {
        var entries0 = new List<(ushort, ushort, uint, byte[])> { (0x010F, 2, 5, "SONY\0"u8.ToArray()), (0x0110, 2, 9, "ILCE-7M4\0"u8.ToArray()), (0x8769, 4, 1, new byte[4]) };
        if (at is not null) entries0.Add((0x8825, 4, 1, new byte[4]));
        var sub = new List<(ushort, ushort, uint, byte[])>
        {
            (0x9003, 2, 20, System.Text.Encoding.ASCII.GetBytes(taken.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture) + "\0")),
            (0x9011, 2, 7, "+09:00\0"u8.ToArray()),
        };
        var gps = new List<(ushort, ushort, uint, byte[])>();
        if (at is { } p)
        {
            gps.Add((0x0000, 1, 4, [2, 3, 0, 0]));
            gps.Add((0x0001, 2, 2, "N\0"u8.ToArray()));
            gps.Add((0x0002, 5, 3, Dms(p.Lat)));
            gps.Add((0x0003, 2, 2, "E\0"u8.ToArray()));
            gps.Add((0x0004, 5, 3, Dms(p.Lon)));
        }
        int Size(List<(ushort, ushort, uint, byte[])> e) => 2 + e.Count * 12 + 4 + e.Where(x => x.Item4.Length > 4).Sum(x => x.Item4.Length);
        var subAt = 8 + Size(entries0);
        var gpsAt = subAt + Size(sub);
        entries0[2] = (0x8769, 4, 1, BitConverter.GetBytes((uint)subAt));
        if (at is not null) entries0[3] = (0x8825, 4, 1, BitConverter.GetBytes((uint)gpsAt));
        var tiff = new List<byte>("II*\0"u8.ToArray());
        tiff.AddRange(BitConverter.GetBytes(8u));
        void Write(List<(ushort, ushort, uint, byte[])> e, int start)
        {
            e.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            tiff.AddRange(BitConverter.GetBytes((ushort)e.Count));
            var data = start + 2 + e.Count * 12 + 4;
            var tail = new List<byte>();
            foreach (var (tag, type, count, value) in e)
            {
                tiff.AddRange(BitConverter.GetBytes(tag));
                tiff.AddRange(BitConverter.GetBytes(type));
                tiff.AddRange(BitConverter.GetBytes(count));
                if (value.Length <= 4) tiff.AddRange(value.Concat(new byte[4 - value.Length]));
                else
                {
                    tiff.AddRange(BitConverter.GetBytes((uint)(data + tail.Count)));
                    tail.AddRange(value);
                }
            }
            tiff.AddRange(new byte[4]);
            tiff.AddRange(tail);
        }
        Write(entries0, 8);
        Write(sub, subAt);
        if (gps.Count > 0) Write(gps, gpsAt);
        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var segment = new byte[] { 0xFF, 0xE1, (byte)((payload.Length + 2) >> 8), (byte)((payload.Length + 2) & 0xFF) }.Concat(payload);
        return jpeg.Take(2).Concat(segment).Concat(jpeg.Skip(2)).ToArray();
    }

    private static byte[] Dms(double value)
    {
        var v = Math.Abs(value);
        var d = Math.Floor(v);
        var m = Math.Floor((v - d) * 60);
        var s = (uint)Math.Round((v - d - m / 60) * 3600 * 1000);
        return [.. BitConverter.GetBytes((uint)d), .. BitConverter.GetBytes(1u), .. BitConverter.GetBytes((uint)m), .. BitConverter.GetBytes(1u), .. BitConverter.GetBytes(s), .. BitConverter.GetBytes(1000u)];
    }
}
