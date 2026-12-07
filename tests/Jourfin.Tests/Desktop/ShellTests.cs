using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Jourfin.Format.Container;
using Jourfin.Infrastructure;
using Jourfin.UI;
using Microsoft.Data.Sqlite;
using Page = Jourfin.Core.Model.Page;
using PageUnit = Jourfin.Core.PageUnit;

namespace Jourfin.Tests.Desktop;

public sealed class ShellTests
{
    [AvaloniaFact]
    public void AFirstStartShowsTheLibraryWithTheNewProjectCard()
    {
        using var t = new TestWindow();
        var start = Probe.Host(t.Window, "StartHost");
        Assert.True(start.IsVisible);
        Assert.Contains("Your projects", Probe.Texts(start));
        Assert.Contains("Each project is one file on this computer. Nothing is uploaded unless you export and share it.", Probe.Texts(start));
        Assert.NotNull(Probe.Button(start, "Blank"));
        var fromTrip = Probe.Button(start, "From a Jourfold trip");
        Assert.False(fromTrip.IsEnabled);
        Assert.Contains(Probe.Texts(start), x => x.StartsWith("Jourfold was not found on this computer.", StringComparison.Ordinal));
        Assert.Equal("Jourfin", t.Window.Title);
    }

    [AvaloniaFact]
    public async Task CreateCloseAndReopenFromTheStartScreen()
    {
        using var t = new TestWindow();
        var path = await t.CreateAsync();
        Assert.True(File.Exists(path));
        Assert.Empty(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal("Spring in Japan – Jourfin", t.Window.Title);
        Assert.Contains("Saved · portable file", Probe.Texts(Probe.Host(t.Window, "Sidebar")));

        await t.Model.CloseAsync();
        Probe.Layout();
        Assert.True(Probe.Host(t.Window, "StartHost").IsVisible);
        Assert.False(File.Exists(ProjectLock.PathOf(path)));
        var card = Probe.Button(Probe.Host(t.Window, "StartHost"), "Spring in Japan");
        Assert.Contains(Probe.Texts(card), x => x.Contains("portable", StringComparison.Ordinal));

        card.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Probe.Until(() => t.Model.HasProject);
        Probe.Layout();
        Assert.Contains("Saved · portable file", Probe.Texts(Probe.Host(t.Window, "Header")));
        Assert.True(File.Exists(ProjectLock.PathOf(path)));
    }

    [AvaloniaFact]
    public async Task ChangesAreUndoableAndSaved()
    {
        using var t = new TestWindow();
        var path = await t.CreateAsync();
        t.Answers.NewOutputs.Enqueue(new NewOutputDraft("photobook", "Spring in Japan"));
        await t.Model.NewOutputAsync();
        t.Answers.Answers.Enqueue("Kyoto");
        await t.Model.NewChapterAsync();
        Probe.Layout();
        var sidebar = Probe.Host(t.Window, "Sidebar");
        Assert.NotNull(Probe.Button(sidebar, "Spring in Japan, Photo book"));
        Assert.Equal("Undo: Add chapter", t.Model.UndoLabel);

        t.Window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
        Probe.Layout();
        Assert.Empty(t.Model.Workspace!.Document.Storyboard.Chapters);
        Assert.Equal("Redo: Add chapter", t.Model.RedoLabel);
        t.Window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
        Probe.Layout();
        Assert.Single(t.Model.Workspace!.Document.Storyboard.Chapters);

        await t.Model.SaveAsync();
        var saved = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal("Kyoto", saved.Document.Storyboard.Chapters[0].Title.Value);
        Assert.Equal(ProductionKind.PhotoBook, saved.Document.Productions[0].Kind);
    }

    [AvaloniaFact]
    public async Task TheSidebarNavigatesAndShowsEveryStage()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var sidebar = Probe.Host(t.Window, "Sidebar");
        Assert.Equal(["COLLECT", "ARRANGE", "PRODUCE"], Probe.All<TextBlock>(sidebar).Where(x => x.Classes.Contains("overline")).Select(x => x.Text));
        Assert.NotNull(Probe.Button(sidebar, "Timeline, empty"));
        foreach (var page in Pages.All)
        {
            Probe.Button(Probe.Host(t.Window, "Sidebar"), t.Model.Strings[page.Key] + (page.Key == "Timeline" ? ", empty" : "")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Probe.Layout();
            Assert.Equal(page.Key, t.Model.Page);
            Assert.True(((ContentControl)Probe.Host(t.Window, "MainContent")).Content is Control);
        }
        t.Window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.D2, KeyModifiers = KeyModifiers.Alt });
        Assert.Equal("Photos", t.Model.Page);
    }

    [AvaloniaFact]
    public async Task TheBellListsThingsToCheckWithLaterAndDone()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var show = new Production { Id = Jourfin.Core.Id<Production>.New(), Kind = ProductionKind.Slideshow, Title = "Kyoto evenings", Unit = PageUnit.Pixels, PageSize = new Jourfin.Core.Size(1920, 1080), Pages = [new Page { Id = Jourfin.Core.Id<Page>.New() }, new Page { Id = Jourfin.Core.Id<Page>.New() }] };
        Assert.True(t.Model.Run(new AddProduction(show)));
        Probe.Layout();
        Assert.Equal(2, t.Model.Checks().Count);
        Assert.Contains("2 things to check", Probe.Texts(Probe.Host(t.Window, "Sidebar")));
        Assert.NotNull(Probe.Button(Probe.Host(t.Window, "Header"), "2 things to check"));

        var bell = BellView.Build(t.Window);
        Assert.Contains(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(bell).OfType<TextBlock>(), x => x.Text == "A page in Kyoto evenings has no duration.");
        t.Model.Later(t.Model.Checks()[0]);
        Assert.Single(t.Model.Checks());
        t.Model.Done(t.Model.Checks()[0]);
        Assert.Empty(t.Model.Checks());
        Probe.Layout();
        Assert.Contains("Nothing to check", Probe.Texts(Probe.Host(t.Window, "Sidebar")));
    }

    [AvaloniaFact]
    public async Task SettingsAndAboutOpenAndClose()
    {
        using var t = new TestWindow();
        var settings = t.Model.Interaction.SettingsAsync(t.Model);
        Probe.Layout();
        var sheet = Probe.Sheet(t.Window);
        Assert.Contains("General", Probe.Texts(sheet));
        Assert.Contains("Theme", Probe.Texts(sheet));
        Probe.Click(sheet, "Dark");
        Probe.Layout();
        Assert.Equal(ThemeVariant.Dark, t.Window.ActualThemeVariant);
        Probe.Click(Probe.Sheet(t.Window), "Privacy");
        Probe.Layout();
        Assert.Contains("Remove location metadata", Probe.Texts(Probe.Sheet(t.Window)));
        Probe.Click(Probe.Sheet(t.Window), "Close");
        await settings;
        Assert.Empty(t.Window.FindControl<Grid>("DialogLayer")!.Children);

        var about = t.Model.Interaction.AboutAsync(t.Model);
        Probe.Layout();
        var texts = Probe.Texts(Probe.Sheet(t.Window)).ToList();
        Assert.Contains("Jourfin", texts);
        Assert.Contains(texts, x => x.StartsWith("Version 0.", StringComparison.Ordinal) && x.Contains('“'));
        Assert.Contains("TravelRepo", texts);
        Assert.Contains("Jourfold", texts);
        Probe.Click(Probe.Sheet(t.Window), "Close");
        await about;
    }

    [AvaloniaFact]
    public async Task GermanAndDarkWithTheLongestLabels()
    {
        using var t = new TestWindow();
        t.Model.SetSetting("language", "de");
        t.Model.SetSetting("theme", "Dark");
        await t.CreateAsync("Arashiyama Bamboo Grove und Fushimi Inari Taisha");
        t.Answers.NewOutputs.Enqueue(new NewOutputDraft("calendar", "Kalender 2028 mit Fushimi Inari Taisha"));
        await t.Model.NewOutputAsync();
        await t.Model.SaveAsync();
        Probe.Layout();
        var sidebar = Probe.Host(t.Window, "Sidebar");
        Assert.Equal(["SAMMELN", "GESTALTEN", "AUSGEBEN"], Probe.All<TextBlock>(sidebar).Where(x => x.Classes.Contains("overline")).Select(x => x.Text));
        Assert.Contains("Gespeichert · portabel", Probe.Texts(sidebar));
        Assert.Equal(ThemeVariant.Dark, t.Window.ActualThemeVariant);
        Assert.Contains("AUSGABE", Probe.Texts(Probe.Host(t.Window, "InspectorHost")));
        // Long names are trimmed in one line, never pushed out of the sidebar.
        Assert.All(Probe.All<TextBlock>(sidebar).Where(x => x.IsEffectivelyVisible), x => Assert.True(x.Bounds.Right <= 236 + 1, $"{x.Text} ends at {x.Bounds.Right}"));
    }

    [AvaloniaFact]
    public async Task EveryControlInTheShellHasANameForScreenReaders()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        t.Model.Select(new Selection("project", t.Model.Workspace!.Document.Id.Value));
        Probe.Layout();
        foreach (var host in new[] { "Sidebar", "Header", "ToolbarHost", "InspectorHost" })
        {
            foreach (var button in Probe.All<Button>(Probe.Host(t.Window, host)).Where(b => b.IsEffectivelyVisible))
            {
                var peer = ControlAutomationPeer.CreatePeerForElement(button);
                Assert.False(string.IsNullOrWhiteSpace(peer.GetName()), $"{host}: a {button.GetType().Name} has no name");
                Assert.True(button.Focusable, $"{host}: {peer.GetName()} cannot get the keyboard focus");
            }
        }
        var tabs = Probe.All<ChoiceButton>(Probe.Host(t.Window, "InspectorHost")).Select(b => ControlAutomationPeer.CreatePeerForElement(b).GetName()).ToList();
        Assert.Contains("Details", tabs);
        Assert.Contains("Storage", tabs);
    }

    [AvaloniaFact]
    public async Task ASecondWindowGetsTheProjectReadOnly()
    {
        using var first = new TestWindow();
        var path = await first.CreateAsync();
        using var second = new TestWindow();
        await second.Model.OpenAsync(path);
        Probe.Layout();
        Assert.True(second.Model.Workspace!.ReadOnly);
        Assert.Contains(second.Answers.Toasts, x => x.Contains("open in another Jourfin", StringComparison.Ordinal));
        Assert.False(second.Model.Run(new SetProjectTitle("Nara")));
        Assert.Contains("Read-only", Probe.Texts(Probe.Host(second.Window, "Sidebar")));
    }

    [AvaloniaFact]
    public void JourfoldTripsAreListedForANewProject()
    {
        var data = Path.Combine(Path.GetTempPath(), "jourfin-jourfold-" + Guid.NewGuid().ToString("N"));
        var trip = Path.Combine(data, "trips", "Weekend in Hamburg");
        Directory.CreateDirectory(trip);
        File.WriteAllText(Path.Combine(trip, "travel.yaml"), "type: trip\n");
        Directory.CreateDirectory(Path.Combine(data, "Jourfold"));
        using (var db = new SqliteConnection($"Data Source={Path.Combine(data, "Jourfold", "local.db")};Pooling=False"))
        {
            db.Open();
            using var c = db.CreateCommand();
            c.CommandText = "CREATE TABLE recent(path TEXT PRIMARY KEY,title TEXT,opened TEXT,changed TEXT,state TEXT); " +
                $"INSERT INTO recent VALUES('{trip}','Weekend in Hamburg','2027-04-01T10:00:00Z','',''), ('/gone','Gone','2027-03-01T10:00:00Z','','')";
            c.ExecuteNonQuery();
        }
        var found = JourfoldLocator.Find(data);
        Assert.True(found.Found);
        Assert.Equal([new JourfoldTrip(trip, "Weekend in Hamburg")], found.Trips);
        Directory.Delete(data, recursive: true);
    }

    [AvaloniaFact]
    public void TheLauncherFileIsWrittenForJourfold()
    {
        var data = Path.Combine(Path.GetTempPath(), "jourfin-launcher-" + Guid.NewGuid().ToString("N"));
        var path = LauncherFile.Write(data, "/opt/jourfin/Jourfin.Desktop", "0.1.0");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal("0.1.0", json.RootElement.GetProperty("version").GetString());
        Assert.Equal("/opt/jourfin/Jourfin.Desktop", json.RootElement.GetProperty("executable").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("protocol").GetInt32());
        Assert.Equal(["from-trip", "open-project"], json.RootElement.GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()));
        Directory.Delete(data, recursive: true);
    }

    [Fact]
    public void TheCommandLineOfTheWindowIsRead()
    {
        Assert.Equal(new StartRequest("/home/sam/Kyoto.jourfin", null), StartRequest.Parse(["/home/sam/Kyoto.jourfin"]));
        Assert.Equal(new StartRequest("/a/b.jourfin", null), StartRequest.Parse(["--open", "/a/b.jourfin"]));
        Assert.Equal(new StartRequest(null, "/trips/Weekend in Hamburg", null, "main"), StartRequest.Parse(["--from-trip", "/trips/Weekend in Hamburg", "--variant", "main"]));
        // As Jourfold's "Open in Jourfin" passes them: an argument array, a title with spaces and quotes stays one argument.
        Assert.Equal(new StartRequest(null, "/trips/Spring in Japan", "Spring \"in\" Japan", "main"), StartRequest.Parse(["--from-trip", "/trips/Spring in Japan", "--variant", "main", "--title", "Spring \"in\" Japan"]));
        Assert.Equal(new StartRequest(null, null), StartRequest.Parse(["jourfin://open?x=1"]));
    }

    [AvaloniaFact]
    public async Task StartedFromJourfoldTheBarCreatesAProjectWithTheTripLinked()
    {
        using var t = new TestWindow();
        var trip = t.File("Autumn in Hamburg");
        await Jourfin.Tests.Trips.TripFixtures.AutumnInHamburgAsync(trip, TestContext.Current.CancellationToken);
        t.Model.FromTrip = trip;
        t.Model.Refresh();
        Probe.Layout();
        Assert.Contains("Jourfin was started from Jourfold with the trip Autumn in Hamburg.", Probe.Texts(Probe.Host(t.Window, "StartHost")));
        t.Answers.NewProjects.Enqueue(new NewProjectDraft(t.File("Hamburg.jourfin"), "Autumn in Hamburg", StorageMode.Linked));
        Probe.Click(Probe.Host(t.Window, "StartHost"), "Create a project for it");
        await Probe.Until(() => t.Model.HasProject && t.Model.Workspace!.Document.TripSnapshots.Count == 1, 20000);
        Assert.Equal("Trips", t.Model.Page);
        Assert.Equal(trip, t.Model.Workspace!.Document.Trips[0].Path);
        Assert.Equal(3, t.Model.Workspace.Document.Storyboard.Chapters.Count);
        Assert.Null(t.Model.FromTrip);
        Probe.Layout();
        var page = Probe.Texts(t.Window);
        Assert.Contains("Autumn in Hamburg", page);
        Assert.Contains("Trip up to date", page);

        // Started from Jourfold again with the same trip: the project that links it is offered first and opens.
        var path = t.Model.Workspace.Path;
        await t.Model.CloseAsync();
        Assert.Equal(path, t.Model.ProjectForTrip(trip)!.Path);
        t.Model.FromTrip = trip;
        t.Model.FromTripTitle = "Autumn in Hamburg";
        t.Model.Refresh();
        Probe.Layout();
        Probe.Click(Probe.Host(t.Window, "StartHost"), "Open “Autumn in Hamburg”");
        await Probe.Until(() => t.Model.HasProject, 20000);
        Assert.Equal(path, t.Model.Workspace!.Path);
        Assert.Null(t.Model.FromTrip);
    }

    [AvaloniaFact]
    public void OnLinuxTheDesktopEntryRegistersTheFileTypeAndScheme()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        var root = Path.Combine(Path.GetTempPath(), "jourfin-desktop-" + Guid.NewGuid().ToString("N"));
        var app = Path.Combine(root, "app");
        Directory.CreateDirectory(Path.Combine(app, "branding"));
        File.WriteAllText(Path.Combine(app, "Jourfin.Desktop"), "");
        File.Copy(Path.Combine(Format.FormatSupport.Root, "assets", "branding", "icon-256.png"), Path.Combine(app, "branding", "icon-256.png"));
        var entry = DesktopIntegration.InstallLinuxLauncher(app, Path.Combine(root, "data"));
        var text = File.ReadAllText(entry);
        Assert.Contains("MimeType=application/vnd.jourfin.project;x-scheme-handler/jourfin;", text, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(root, "data", "mime", "packages", "jourfin.xml")));
        Assert.True(File.Exists(Path.Combine(root, "data", "icons", "hicolor", "256x256", "apps", "jourfin.png")));
        Directory.Delete(root, recursive: true);
    }
}
