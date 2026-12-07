using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Jourfin.Application;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Infrastructure;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>The pages of the shell, in sidebar order, with their stage and icon (JOURFIN_UX.md §2.1).</summary>
public static class Pages
{
    /// <summary>A page: its key, the stage it belongs to and its Lucide icon.</summary>
    public sealed record Entry(string Key, string Stage, string Icon);

    /// <summary>All pages.</summary>
    public static readonly IReadOnlyList<Entry> All =
    [
        new("Trips", "Collect", "map-pin"), new("Photos", "Collect", "images"), new("Sources", "Collect", "folder"),
        new("Tracks", "Collect", "route"), new("Timeline", "Collect", "chart-gantt"), new("Map", "Collect", "map"),
        new("Storyboard", "Arrange", "layout-grid"), new("Pages", "Arrange", "book-open"),
        new("Outputs", "Produce", "layers"),
    ];

    /// <summary>The stages, in order.</summary>
    public static readonly IReadOnlyList<string> Stages = ["Collect", "Arrange", "Produce"];
}

/// <summary>What the inspector shows.</summary>
/// <param name="Kind">"project", "output" or "chapter".</param>
/// <param name="Id">The entity, or the project's id.</param>
public sealed record Selection(string Kind, Guid Id);

/// <summary>Background work shown under "Working" in the bell.</summary>
/// <param name="Key">Identifies the work.</param>
/// <param name="Title">What runs.</param>
/// <param name="Done">Whether it is finished.</param>
/// <param name="Progress">How far, from 0 to 1, when known.</param>
public sealed record WorkItem(string Key, string Title, bool Done, double? Progress = null);

/// <summary>
/// The window's state: the start screen or an open project, the current page, the inspector's selection, the bell,
/// settings and saving. Views read it and call its methods; it raises <see cref="Changed"/> when they should be built
/// again. Every change to the project goes through the workspace's command bus.
/// </summary>
public sealed partial class ShellModel : ObservableObject, IDisposable
{
    private readonly DispatcherTimer autosave;

    /// <summary>A model on a store, a clock and the way to ask the person.</summary>
    public ShellModel(LocalStore store, IClock clock, IInteraction interaction)
    {
        Store = store;
        Clock = clock;
        Interaction = interaction;
        Strings = Strings.For(LanguageSetting);
        autosave = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        autosave.Tick += async (_, _) =>
        {
            autosave.Stop();
            await SaveAsync();
        };
    }

    /// <summary>Local settings and recent projects.</summary>
    public LocalStore Store { get; }

    /// <summary>The clock.</summary>
    public IClock Clock { get; }

    /// <summary>How the model asks the person.</summary>
    public IInteraction Interaction { get; set; }

    /// <summary>The interface strings in the chosen language.</summary>
    public Strings Strings
    {
        get => strings;
        set => SetProperty(ref strings, value);
    }

    private Strings strings = null!;

    /// <summary>The open project, or null on the start screen.</summary>
    public ProjectWorkspace? Workspace { get; private set; }

    /// <summary>Whether a project is open.</summary>
    public bool HasProject => Workspace is not null;

    /// <summary>The current page key.</summary>
    public string Page { get; private set; } = "Photos";

    /// <summary>The output shown in Pages, if any.</summary>
    public Guid? CurrentOutput { get; private set; }

    /// <summary>What the inspector shows; null closes it.</summary>
    public Selection? Selection { get; private set; }

    /// <summary>Whether the bell's flyout is open.</summary>
    public bool BellOpen { get; set; }

    /// <summary>Background work.</summary>
    public List<WorkItem> Work { get; } = [];

    /// <summary>The trip folder Jourfin was started with from Jourfold, until the person acts on it.</summary>
    public string? FromTrip { get; set; }

    /// <summary>The trip's title Jourfold passed along, the suggested name of a new project.</summary>
    public string? FromTripTitle { get; set; }

    /// <summary>A recent project that already links the trip Jourfin was started with, offered instead of a new one.</summary>
    public RecentProject? ProjectForTrip(string trip)
    {
        var full = Path.GetFullPath(trip).TrimEnd(Path.DirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return Store.Recent().Where(r => File.Exists(r.Path)).FirstOrDefault(r => r.TripPaths?.Any(p => string.Equals(Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar), full, comparison)) == true);
    }

    /// <summary>The start screen's filter: All, Recent or FromTrip.</summary>
    public string StartFilter { get; set; } = "All";

    /// <summary>The start screen's search.</summary>
    public string StartQuery { get; set; } = "";

    /// <summary>What Jourfin knows about Jourfold here; read when the start screen or About needs it.</summary>
    public JourfoldInfo Jourfold => jourfold ??= JourfoldLocator.Find();

    private JourfoldInfo? jourfold;

    /// <summary>Raised when the views should be built again.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when the theme, density or language changed.</summary>
    public event EventHandler? AppearanceChanged;

    // ---- settings ----

    /// <summary>"system", "en" or "de".</summary>
    public string LanguageSetting => Store.Get("language") ?? "system";

    /// <summary>"System", "Light" or "Dark".</summary>
    public string Theme => Store.Get("theme") ?? "System";

    /// <summary>"Comfortable" or "Compact".</summary>
    public string Density => Store.Get("density") ?? "Comfortable";

    /// <summary>Whether animations are left out.</summary>
    public bool ReducedMotion => Store.Get("reducedmotion") == "true";

    /// <summary>Whether ids are shown in the inspector.</summary>
    public bool ShowIds => Store.Get("showids") == "true";

    /// <summary>Whether finished work becomes a system notification while Jourfin is in the background.</summary>
    public bool DesktopNotifications => Store.Get("notifications") != "false";

    /// <summary>Where new projects go.</summary>
    public string ProjectsFolder => Store.Get("projectsfolder") is { Length: > 0 } folder ? folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Jourfin");

    /// <summary>Changes a setting and applies it.</summary>
    public void SetSetting(string key, string? value)
    {
        Store.Set(key, value);
        if (key == "language") Strings = Strings.For(LanguageSetting);
        if (key is "language" or "theme" or "density" or "reducedmotion") AppearanceChanged?.Invoke(this, EventArgs.Empty);
        Refresh();
    }

    // ---- start screen ----

    /// <summary>The recent projects, filtered and searched as the start screen shows them.</summary>
    public IReadOnlyList<RecentProject> VisibleRecent()
    {
        var weekAgo = DateTimeOffset.Now.AddDays(-14);
        return [.. Store.Recent()
            .Where(r => StartFilter switch { "Recent" => r.Opened >= weekAgo, "FromTrip" => r.FromTrip || r.Trips > 0, _ => true })
            .Where(r => StartQuery.Length == 0 || r.Title.Contains(StartQuery, StringComparison.CurrentCultureIgnoreCase))];
    }

    /// <summary>Creates a project with the dialog and opens it.</summary>
    /// <param name="tripPath">The Jourfold trip to link, when made from one.</param>
    /// <param name="title">The suggested name.</param>
    public async Task NewProjectAsync(string? tripPath = null, string? title = null)
    {
        var draft = await Interaction.NewProjectAsync(ProjectsFolder, title ?? "");
        if (draft is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(draft.Path))!);
        var created = await ProjectWorkspace.CreateAsync(draft.Path, draft.Title, draft.Mode, Clock);
        if (!created.Succeeded)
        {
            Interaction.Toast(Message(created.Diagnostics[0]));
            return;
        }
        Attach(created.Value!);
        if (tripPath is not null)
        {
            FromTrip = null;
            await LinkTripAsync(tripPath);
        }
        else
        {
            Navigate("Photos");
        }
    }

    /// <summary>Picks a project file and opens it.</summary>
    public async Task OpenAsync()
    {
        if (await Interaction.OpenProjectAsync() is { } path) await OpenAsync(path);
    }

    /// <summary>Opens a project file; read-only when another Jourfin has it open.</summary>
    /// <param name="path">The file.</param>
    public async Task OpenAsync(string path)
    {
        if (Workspace is not null) await CloseAsync();
        // An assistant's headless server that holds the file hands it over and forwards its calls here from now on.
        if (await Jourfin.Mcp.AssistantEndpoint.RequestReleaseAsync(path, Store.Root)) Interaction.Toast(Strings["AssistantHandedOver"]);
        var opened = await ProjectWorkspace.OpenAsync(path, Clock);
        if (!opened.Succeeded)
        {
            Interaction.Toast(Message(opened.Diagnostics[0]));
            if (opened.Diagnostics[0].Code == Format.FormatCodes.FileNotFound) Store.Forget(path);
            Refresh();
            return;
        }
        Attach(opened.Value!);
        Navigate(Workspace!.Document.Library.Count == 0 && Workspace.Document.Trips.Count > 0 ? "Trips" : "Photos");
        _ = AfterOpenAsync();
        if (Workspace.ReadOnly) Interaction.Toast(Workspace.HeldBy is { } owner ? Strings.Format("ReadOnlyLocked", owner.Host) : Strings["ReadOnlyNewer"]);
    }

    private void Attach(ProjectWorkspace workspace)
    {
        workspace.Templates = Templates;
        workspace.OpenFromServer = async (source, reference, cancellation) =>
            Jourfin.Application.Media.ServerImport.Cached(Cache.Downloads, source, reference) is { } copy ? File.OpenRead(copy)
            : ReaderFor(source) is Jourfin.Core.Abstractions.IServerSource server ? await server.OpenAsync(source, reference, cancellation) : null;
        Workspace = workspace;
        AttachTrips();
        Selection = null;
        CurrentOutput = null;
        workspace.Changed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (workspace != Workspace) return;
            if (workspace.Dirty && !workspace.ReadOnly)
            {
                autosave.Stop();
                autosave.Start();
            }
            Remember();
            Refresh();
        });
        Remember();
        StartAssistants();
        _ = CheckOriginalsAsync();
        Refresh();
    }

    private void Remember()
    {
        if (Workspace is not { } w) return;
        var d = w.Document;
        Store.Remember(new RecentProject(w.Path, d.Title, d.Id.Value, DateTimeOffset.Now, d.Mode == StorageMode.Portable ? "portable" : "linked",
            [.. d.Productions.Select(p => p.Kind.Value).Distinct()], d.Trips.Count, d.Library.Count, d.Trips.Count > 0)
        {
            TripPaths = [.. d.Trips.Select(t => t.Path).OfType<string>()],
        });
    }

    /// <summary>Saves and closes the project, back to the start screen.</summary>
    public async Task CloseAsync()
    {
        if (Workspace is not { } w) return;
        autosave.Stop();
        await SaveAsync();
        DetachTrips();
        StopAssistants();
        DisposeExports();
        Workspace = null;
        w.Dispose();
        Selection = null;
        BellOpen = false;
        Refresh();
    }

    /// <summary>Saves now, as a "Working" item.</summary>
    public async Task SaveAsync()
    {
        if (Workspace is not { ReadOnly: false } w || !w.Dirty) return;
        var item = new WorkItem("save", Strings.Format("WorkSaving", w.Document.Title), false);
        Work.RemoveAll(i => i.Key == "save");
        Work.Add(item);
        try
        {
            await w.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Format.Container.ProjectFileException)
        {
            Interaction.Toast(Strings.Format("SaveFailed", e is Format.Container.ProjectFileException p ? Message(p.Diagnostic) : e.Message));
        }
        finally
        {
            Work.Remove(item);
            Refresh();
        }
    }

    // ---- navigation and selection ----

    /// <summary>Shows a page.</summary>
    /// <param name="page">The page key.</param>
    public void Navigate(string page)
    {
        Page = page;
        if (page != "Pages") CurrentOutput = null;
        Refresh();
    }

    /// <summary>Shows an output in Pages and the inspector.</summary>
    /// <param name="output">The output.</param>
    public void OpenOutput(Guid output)
    {
        Page = "Pages";
        CurrentOutput = output;
        Selection = new Selection("output", output);
        Refresh();
    }

    /// <summary>Shows something in the inspector, or closes it with null.</summary>
    public void Select(Selection? selection)
    {
        Selection = selection;
        Refresh();
    }

    // ---- editing (every change is a command) ----

    /// <summary>Runs a command and says why when it is refused.</summary>
    public bool Run(DocumentCommand command)
    {
        if (Workspace is not { } w) return false;
        var result = w.Execute(command);
        if (!result.Succeeded && result.Diagnostics.Count > 0) Interaction.Toast(Message(result.Diagnostics[0]));
        return result.Succeeded;
    }

    /// <summary>Asks for a new project name.</summary>
    public async Task RenameProjectAsync()
    {
        if (Workspace is not { } w) return;
        if (await Interaction.PromptAsync(Strings["RenameProject"], w.Document.Title) is { } title && title.Trim() != w.Document.Title) Run(new SetProjectTitle(title));
    }

    /// <summary>Adds an output with the dialog.</summary>
    public async Task NewOutputAsync()
    {
        if (Workspace is null || await Interaction.NewOutputAsync() is not { } draft) return;
        var output = Outputs.Create(draft.Kind, draft.Title);
        if (!Run(new AddProduction(output))) return;
        // A calendar starts with its cover and its months, ready for photos.
        if (output.Calendar is not null) Run(new SetProductionPages(output.Id, Jourfin.Application.Calendars.CalendarPages.Build(Templates, Workspace!.Document, output, new Dictionary<NodaTime.YearMonth, List<Id<MediaItem>>>(), null)));
        OpenOutput(output.Id.Value);
    }

    /// <summary>Renames an output.</summary>
    public async Task RenameOutputAsync(Guid output)
    {
        if (Workspace?.Document.Productions.FirstOrDefault(p => p.Id.Value == output) is not { } p) return;
        if (await Interaction.PromptAsync(Strings["RenameOutput"], p.Title) is { } title) Run(new RenameProduction(p.Id, title));
    }

    /// <summary>Removes an output after asking; its photos stay in the library.</summary>
    public async Task RemoveOutputAsync(Guid output)
    {
        if (Workspace?.Document.Productions.FirstOrDefault(p => p.Id.Value == output) is not { } p) return;
        if (!await Interaction.ConfirmAsync(Strings["RemoveOutput"], Strings.Format("RemoveOutputQuestion", p.Title), Strings["Remove"], danger: true)) return;
        if (Run(new RemoveProduction(p.Id)))
        {
            if (Selection?.Id == output) Selection = null;
            if (CurrentOutput == output) Navigate("Outputs");
        }
    }

    /// <summary>Adds a chapter, named by hand.</summary>
    public async Task NewChapterAsync()
    {
        if (Workspace is null) return;
        if (await Interaction.PromptAsync(Strings["NewChapter"]) is not { Length: > 0 } title) return;
        var chapter = new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual(title.Trim()) };
        if (Run(new AddChapter(chapter)))
        {
            Page = "Storyboard";
            Selection = new Selection("chapter", chapter.Id.Value);
            Refresh();
        }
    }

    /// <summary>Renames a chapter by hand; later suggestions do not replace it.</summary>
    public async Task RenameChapterAsync(Guid chapter)
    {
        if (Workspace?.Document.Storyboard.Chapters.FirstOrDefault(c => c.Id.Value == chapter) is not { } c) return;
        if (await Interaction.PromptAsync(Strings["RenameChapter"], c.Title.Value) is { } title) Run(new RenameChapter(c.Id, title));
    }

    /// <summary>Undoes the last step.</summary>
    public void Undo()
    {
        if (Workspace is { ReadOnly: false } w && w.Bus.CanUndo) w.Bus.Undo();
    }

    /// <summary>Repeats the last undone step.</summary>
    public void Redo()
    {
        if (Workspace is { ReadOnly: false } w && w.Bus.CanRedo) w.Bus.Redo();
    }

    /// <summary>"Undo Rename chapter", or null when there is nothing to undo.</summary>
    public string? UndoLabel => Workspace?.Bus.UndoLabelKey is { } key
        ? Strings.Format("UndoStep", Workspace.Bus.UndoOrigin == CommandOrigin.Assistant ? Strings.Format("AssistantStep", Strings[key]) : Strings[key]) : null;

    /// <summary>"Redo Rename chapter", or null.</summary>
    public string? RedoLabel => Workspace?.Bus.RedoLabelKey is { } key ? Strings.Format("RedoStep", Strings[key]) : null;

    // ---- the bell ----

    /// <summary>Things to check that are not done or put off for later in this session.</summary>
    public IReadOnlyList<Diagnostic> Checks()
    {
        if (Workspace is not { } w) return [];
        var done = (Store.Get("checks.done:" + w.Document.Id) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        return [.. w.Problems().Where(p => !done.Contains(CheckKey(p)) && !later.Contains(CheckKey(p)))];
    }

    private readonly HashSet<string> later = [];

    /// <summary>The key a check is remembered by: its code and subject.</summary>
    public static string CheckKey(Diagnostic d) => d.Code + ":" + d.Subject;

    /// <summary>Hides a check until the project is opened again.</summary>
    public void Later(Diagnostic d)
    {
        later.Add(CheckKey(d));
        Refresh();
    }

    /// <summary>Hides a check for good, on this computer.</summary>
    public void Done(Diagnostic d)
    {
        if (Workspace is not { } w) return;
        var key = "checks.done:" + w.Document.Id;
        Store.Set(key, string.Join('\n', (Store.Get(key) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Append(CheckKey(d)).Distinct()));
        Refresh();
    }

    /// <summary>A diagnostic's message in the interface language.</summary>
    public string Message(Diagnostic d) => Strings.Has(d.MessageKey) || Strings.For("en").Has(d.MessageKey)
        ? Strings.Format(d.MessageKey, [.. d.Arguments.Cast<object?>()])
        : d.Code;

    // ---- commands for the palette ----

    /// <summary>The commands that exist right now, for the palette.</summary>
    public IReadOnlyList<Choice> Commands()
    {
        var s = Strings;
        var list = new List<Choice>
        {
            new("new", s["NewProject"], null, "file-plus", "Ctrl+Shift+N"),
            new("open", s["OpenProject"], null, "folder-open", "Ctrl+O"),
        };
        if (HasProject)
        {
            list.Add(new("save", s["Save"], null, "save", "Ctrl+S"));
            if (UndoLabel is { } undo) list.Add(new("undo", undo, null, "undo-2", "Ctrl+Z"));
            if (RedoLabel is { } redo) list.Add(new("redo", redo, null, "redo-2", "Ctrl+Shift+Z"));
            list.Add(new("rename", s["RenameProject"], null, "pencil"));
            list.Add(new("output", s["NewOutput"], null, "plus"));
            if (ExportableOutput is { } exportable) list.Add(new("export", s.Format("ExportOutput", exportable.Title), null, "download", "Ctrl+E"));
            list.Add(new("presets", s["PresetsMenu"], null, "ruler"));
            list.Add(new("assistant", s["ConnectAssistant"], null, "bot"));
            list.Add(new("chapter", s["NewChapter"], null, "plus"));
            foreach (var page in Pages.All) list.Add(new("page:" + page.Key, s.Format("GoTo", s[page.Key]), s[page.Stage], page.Icon));
            list.Add(new("close", s["CloseProject"], null, "x"));
        }
        list.Add(new("settings", s["Settings"], null, "settings", "Ctrl+,"));
        list.Add(new("whatsnew", s["WhatsNewInJourfin"], null, "sparkles"));
        list.Add(new("about", s["AboutJourfin"], null, "info"));
        return list;
    }

    /// <summary>Opens the palette and runs what was chosen.</summary>
    public async Task PaletteAsync()
    {
        if (await Interaction.PaletteAsync(Commands()) is { } id) await RunCommandAsync(id);
    }

    /// <summary>Runs a palette command by id.</summary>
    public async Task RunCommandAsync(string id)
    {
        switch (id)
        {
            case "new": await NewProjectAsync(); break;
            case "open": await OpenAsync(); break;
            case "save": await SaveAsync(); break;
            case "undo": Undo(); break;
            case "redo": Redo(); break;
            case "rename": await RenameProjectAsync(); break;
            case "output": await NewOutputAsync(); break;
            case "export": await ExportAsync(); break;
            case "presets": await PresetsAsync(); break;
            case "assistant": await ConnectAssistantAsync(); break;
            case "chapter": await NewChapterAsync(); break;
            case "close": await CloseAsync(); break;
            case "settings": await Interaction.SettingsAsync(this); break;
            case "about": await Interaction.AboutAsync(this); break;
            case "whatsnew": await VersionHistoryAsync(); break;
            case var page when page.StartsWith("page:", StringComparison.Ordinal): Navigate(page[5..]); break;
        }
    }

    /// <summary>The size of a file in the interface language, such as "1.8 GB".</summary>
    public string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => string.Format(Strings.Culture, "{0:0} KB", Math.Max(1, bytes / 1024.0)),
        < 1024L * 1024 * 1024 => string.Format(Strings.Culture, "{0:0.#} MB", bytes / (1024.0 * 1024)),
        _ => string.Format(Strings.Culture, "{0:0.#} GB", bytes / (1024.0 * 1024 * 1024)),
    };

    /// <summary>"just now", "3 days ago" in the interface language.</summary>
    public string Ago(DateTimeOffset when)
    {
        var span = DateTimeOffset.Now - when;
        return span.TotalMinutes < 2 ? Strings["JustNow"]
            : span.TotalHours < 1 ? Strings.Format("MinutesAgo", (int)span.TotalMinutes)
            : span.TotalDays < 1 ? Strings.Format("HoursAgo", (int)span.TotalHours)
            : span.TotalDays < 2 ? Strings["Yesterday"]
            : Strings.Format("DaysAgo", (int)span.TotalDays);
    }

    /// <summary>Asks the views to build again.</summary>
    public void Refresh() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Saves nothing; releases the lock.</summary>
    public void Dispose()
    {
        autosave.Stop();
        imports?.Cancel();
        editorTiles?.Dispose();
        templateWatcher?.Dispose();
        StopAssistants();
        DisposeExports();
        DetachTrips();
        Workspace?.Dispose();
        Workspace = null;
        cache?.Dispose();
        cache = null;
    }
}

/// <summary>New outputs with the presets of their kind.</summary>
public static class Outputs
{
    /// <summary>The kinds in the order the interface offers them.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["photobook", "slideshow", "video", "calendar"];

    /// <summary>An empty output of a kind with its default preset.</summary>
    public static Production Create(string kind, string title)
    {
        var start = new YearMonth(DateTime.Today.Year + 1, 1);
        return kind switch
        {
            "photobook" => new Production { Id = Id<Production>.New(), Kind = ProductionKind.PhotoBook, Title = title, Preset = "jourfin.presets.a4-landscape", Unit = PageUnit.Millimetres, PageSize = new Size(297, 210), BleedMm = 3 },
            "slideshow" => new Production { Id = Id<Production>.New(), Kind = ProductionKind.Slideshow, Title = title, Preset = "jourfin.presets.slides-1080p", Unit = PageUnit.Pixels, PageSize = new Size(1920, 1080) },
            "video" => new Production { Id = Id<Production>.New(), Kind = ProductionKind.Video, Title = title, Preset = "jourfin.presets.video-1080p", Unit = PageUnit.Pixels, PageSize = new Size(1920, 1080) },
            _ => new Production
            {
                Id = Id<Production>.New(),
                Kind = ProductionKind.Calendar,
                Title = title,
                Preset = "jourfin.presets.calendar-a3-portrait",
                Unit = PageUnit.Millimetres,
                PageSize = new Size(297, 420),
                Calendar = new CalendarSettings(start, 12, CalendarLayout.Month, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek == DayOfWeek.Sunday ? IsoDayOfWeek.Sunday : IsoDayOfWeek.Monday, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
            },
        };
    }
}
