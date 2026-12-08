using Jourfin.Core.Model;

namespace Jourfin.Desktop;

/// <summary>One entry of a choice or of the command palette.</summary>
/// <param name="Id">What is chosen.</param>
/// <param name="Label">The text.</param>
/// <param name="Hint">A second line, or null.</param>
/// <param name="Icon">A Lucide icon, or null.</param>
/// <param name="Shortcut">A shortcut as "Ctrl+Z", or null.</param>
public sealed record Choice(string Id, string Label, string? Hint = null, string? Icon = null, string? Shortcut = null);

/// <summary>What the new-project dialog collects. There is no default storage mode; the person chooses.</summary>
/// <param name="Path">The new file.</param>
/// <param name="Title">The project's name.</param>
/// <param name="Mode">Portable or linked.</param>
public sealed record NewProjectDraft(string Path, string Title, StorageMode Mode);

/// <summary>An Immich server to add: its name, address and key. The key goes to the secret store only.</summary>
/// <param name="Name">The name shown.</param>
/// <param name="Server">The address, such as <c>https://photos.example.org</c>.</param>
/// <param name="Key">The API key.</param>
public sealed record ImmichDraft(string Name, string Server, string Key)
{
    /// <inheritdoc />
    public override string ToString() => $"ImmichDraft {{ Name = {Name}, Server = {Server} }}";
}

/// <summary>A new output: its kind and name.</summary>
/// <param name="Kind">The kind, such as "photobook".</param>
/// <param name="Title">Its name.</param>
public sealed record NewOutputDraft(string Kind, string Title);

/// <summary>
/// Everything the shell asks the person or shows outside its own views. The window implements it with in-window
/// sheets and the platform's file pickers; tests answer with a script.
/// </summary>
public interface IInteraction
{
    /// <summary>Asks for a name and the storage mode of a new project.</summary>
    Task<NewProjectDraft?> NewProjectAsync(string folder, string title);

    /// <summary>Asks for the kind and name of a new output.</summary>
    Task<NewOutputDraft?> NewOutputAsync();

    /// <summary>Picks a project file to open.</summary>
    Task<string?> OpenProjectAsync();

    /// <summary>Picks photos and videos; empty when cancelled.</summary>
    Task<IReadOnlyList<string>> PickMediaAsync();

    /// <summary>Picks a folder.</summary>
    Task<string?> FolderAsync(string title);

    /// <summary>Picks recording files: GPX, FIT, TCX, KML/KMZ, GeoJSON, Dawarich, OwnTracks, Google history.</summary>
    Task<IReadOnlyList<string>> PickRecordingsAsync();

    /// <summary>
    /// Asks which range of a long history to import (TRACKS.md §2.3): suggested ranges, a preview of what lies in the
    /// range, and the promise that the file is not copied. Null when cancelled.
    /// </summary>
    /// <param name="history">The history read from the file.</param>
    /// <param name="suggestions">Suggested ranges, such as the trip's dates, with their labels.</param>
    /// <param name="zone">The zone the dates are shown and picked in.</param>
    Task<Jourfin.Core.Model.TimeRange?> HistoryRangeAsync(Jourfin.Application.Recordings.HistoryFile history, IReadOnlyList<(string Label, Jourfin.Core.Model.TimeRange Range)> suggestions, Jourfin.Application.Timeline.DayZones zones);

    /// <summary>Asks for a line of text.</summary>
    Task<string?> PromptAsync(string title, string initial = "");

    /// <summary>Asks to confirm.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirm, bool danger = false);

    /// <summary>The command palette; returns the chosen command's id.</summary>
    Task<string?> PaletteAsync(IReadOnlyList<Choice> commands);

    /// <summary>The settings dialog.</summary>
    Task SettingsAsync(ShellModel model);

    /// <summary>The About dialog.</summary>
    Task AboutAsync(ShellModel model);

    /// <summary>Release notes: the highlights after an update, or every release with all its notes.</summary>
    Task ReleaseNotesAsync(IReadOnlyList<Jourfin.Application.ReleaseNote> releases, bool highlightsOnly);

    /// <summary>Copies text to the clipboard.</summary>
    Task CopyAsync(string text);

    /// <summary>Opens a file, folder or web address with the system.</summary>
    void Open(string target);

    /// <summary>A short message at the bottom of the window.</summary>
    void Toast(string message);

    /// <summary>The export dialog: problems, options, target, progress, and what to do with the result.</summary>
    Task ExportAsync(ExportSession session);

    /// <summary>The preset editor.</summary>
    Task PresetsAsync(ShellModel model);

    /// <summary>The import browser: scans, filters and selects; true when the person chose to import the selection.</summary>
    Task<bool> ImportBrowserAsync(ImportBrowser browser);

    /// <summary>"Add an Immich server": address, key and a test; null when cancelled.</summary>
    Task<ImmichDraft?> AddImmichAsync(ShellModel model);

    /// <summary>Picks a font file (.ttf, .otf); null when cancelled.</summary>
    Task<string?> PickFontAsync();

    /// <summary>"Connect an AI assistant": the ready configuration to copy.</summary>
    Task ConnectAssistantAsync(ShellModel model);
}
