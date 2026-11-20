using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jourfin.Infrastructure;

/// <summary>
/// <c>launcher.json</c> in the data folder: how Jourfold finds Jourfin (docs/jourfold-integration.md §1). Written on
/// every start, so it always names the executable that ran last.
/// </summary>
public static class LauncherFile
{
    /// <summary>The protocol version of the arguments Jourfold may pass.</summary>
    public const int Protocol = 1;

    /// <summary>What Jourfin accepts from Jourfold.</summary>
    public static IReadOnlyList<string> Capabilities { get; } = ["from-trip", "open-project"];

    /// <summary>Writes the file.</summary>
    /// <param name="dataHome">Jourfin's data folder.</param>
    /// <param name="executable">The desktop executable to start.</param>
    /// <param name="version">This version.</param>
    /// <returns>The file's path.</returns>
    public static string Write(string dataHome, string executable, string version)
    {
        Directory.CreateDirectory(dataHome);
        var path = Path.Combine(dataHome, "launcher.json");
        var json = new JsonObject
        {
            ["version"] = version,
            ["executable"] = executable,
            ["protocol"] = Protocol,
            ["capabilities"] = new JsonArray([.. Capabilities.Select(c => (JsonNode?)c)]),
        };
        var temp = path + ".tmp";
        File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        File.Move(temp, path, overwrite: true);
        return path;
    }

    /// <summary>The executable next to this program, as installed.</summary>
    public static string ThisExecutable() =>
        Environment.ProcessPath is { } process && Path.GetFileNameWithoutExtension(process) == "Jourfin.Desktop"
            ? process
            : Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Jourfin.Desktop.exe" : "Jourfin.Desktop");
}
