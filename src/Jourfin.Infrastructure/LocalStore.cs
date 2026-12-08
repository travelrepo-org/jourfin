using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jourfin.Infrastructure;

/// <summary>A project in the start screen's list, as last seen.</summary>
/// <param name="Path">The project file.</param>
/// <param name="Title">Its name when it was last open.</param>
/// <param name="Id">The project's id, which tells covers apart when a file was copied.</param>
/// <param name="Opened">When it was last opened.</param>
/// <param name="Mode">"portable" or "linked".</param>
/// <param name="Kinds">The kinds of its outputs, such as "photobook".</param>
/// <param name="Trips">How many trips it links.</param>
/// <param name="Photos">How many photos and videos its library holds.</param>
/// <param name="FromTrip">Whether it was made from a Jourfold trip.</param>
public sealed record RecentProject(string Path, string Title, Guid Id, DateTimeOffset Opened, string Mode, IReadOnlyList<string> Kinds, int Trips, int Photos, bool FromTrip)
{
    /// <summary>The folders of the trips it links, so a start from Jourfold finds it again; null in lists from before 0.3.</summary>
    public IReadOnlyList<string>? TripPaths { get; init; }
}

/// <summary>
/// Jourfin's local state: settings and the list of recent projects, as JSON files in the data folder. Nothing here
/// is canonical; deleting the folder loses no project content (AGENTS.md, "Project file").
/// </summary>
public sealed class LocalStore : Jourfin.Application.IValueStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly Lock gate = new();
    private Dictionary<string, string> settings;
    private List<RecentProject> recent;

    /// <summary>A store in <paramref name="root"/>, or in <see cref="DataHome"/>.</summary>
    /// <param name="root">The folder; null for the default.</param>
    public LocalStore(string? root = null)
    {
        Root = root ?? DataHome();
        Directory.CreateDirectory(Root);
        settings = Read<Dictionary<string, string>>("settings.json") ?? [];
        recent = Read<List<RecentProject>>("recent.json") ?? [];
    }

    /// <summary>The data folder.</summary>
    public string Root { get; }

    /// <summary>
    /// Jourfin's data folder: <c>JOURFIN_DATA_HOME</c> when set (development and tests), otherwise
    /// <c>$XDG_DATA_HOME/jourfin</c> on Linux, <c>~/Library/Application Support/Jourfin</c> on macOS and
    /// <c>%LOCALAPPDATA%\Jourfin</c> on Windows (docs/jourfold-integration.md §1).
    /// </summary>
    public static string DataHome()
    {
        if (Environment.GetEnvironmentVariable("JOURFIN_DATA_HOME") is { Length: > 0 } custom) return custom;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsLinux())
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            return Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(home, ".local", "share") : xdg, "jourfin");
        }
        if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "Application Support", "Jourfin");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jourfin");
    }

    /// <summary>A setting, or null.</summary>
    /// <param name="key">The key, such as <c>theme</c>.</param>
    public string? Get(string key)
    {
        lock (gate) return settings.GetValueOrDefault(key);
    }

    /// <summary>Changes a setting; null removes it.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    public void Set(string key, string? value)
    {
        lock (gate)
        {
            if (value is null) settings.Remove(key);
            else settings[key] = value;
            Write("settings.json", settings);
        }
    }

    /// <summary>Whether Jourfin kept anything here before: a setting or a recent project.</summary>
    public bool UsedBefore
    {
        get
        {
            lock (gate) return settings.Count > 0 || recent.Count > 0;
        }
    }

    /// <summary>The recent projects, last opened first.</summary>
    public IReadOnlyList<RecentProject> Recent()
    {
        lock (gate) return [.. recent.OrderByDescending(r => r.Opened)];
    }

    /// <summary>Adds or updates a project in the list.</summary>
    /// <param name="project">What to remember.</param>
    public void Remember(RecentProject project)
    {
        lock (gate)
        {
            recent.RemoveAll(r => SamePath(r.Path, project.Path));
            recent.Insert(0, project);
            if (recent.Count > 50) recent.RemoveRange(50, recent.Count - 50);
            Write("recent.json", recent);
        }
    }

    /// <summary>Removes a project from the list; the file stays.</summary>
    /// <param name="path">The project file.</param>
    public void Forget(string path)
    {
        lock (gate)
        {
            recent.RemoveAll(r => SamePath(r.Path, path));
            Write("recent.json", recent);
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private T? Read<T>(string name)
    {
        try
        {
            var path = Path.Combine(Root, name);
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : default;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    private void Write<T>(string name, T value)
    {
        var path = Path.Combine(Root, name);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, path, overwrite: true);
    }
}
