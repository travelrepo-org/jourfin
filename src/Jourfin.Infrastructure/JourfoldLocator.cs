using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jourfin.Infrastructure;

/// <summary>A trip from Jourfold's list of recent trips.</summary>
/// <param name="Path">The trip folder.</param>
/// <param name="Title">Its title as Jourfold last saw it.</param>
public sealed record JourfoldTrip(string Path, string Title);

/// <summary>What Jourfin knows about Jourfold on this computer.</summary>
/// <param name="Found">Whether Jourfold is installed or has been used here.</param>
/// <param name="Version">Its version, when its launcher file says.</param>
/// <param name="Executable">How to start it, when known.</param>
/// <param name="Trips">Its recent trips that still exist, last opened first.</param>
public sealed record JourfoldInfo(bool Found, string? Version, string? Executable, IReadOnlyList<JourfoldTrip> Trips);

/// <summary>
/// Finds Jourfold, read-only: its launcher file (<c>jourfold/launcher.json</c>, from the Jourfold version that writes
/// one) and its list of recent trips in its local data. Never writes anything there and reads no secrets.
/// </summary>
public static class JourfoldLocator
{
    /// <summary>Looks for Jourfold.</summary>
    /// <param name="dataRoot">The folder that holds Jourfold's data folder; null for the system's local data folder.</param>
    public static JourfoldInfo Find(string? dataRoot = null)
    {
        var home = Environment.GetEnvironmentVariable("JOURFOLD_DATA_HOME") is { Length: > 0 } custom && dataRoot is null
            ? custom
            : Path.Combine(dataRoot ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jourfold");
        string? version = null, executable = null;
        foreach (var launcher in new[] { Path.Combine(home, "launcher.json"), Path.Combine(Path.GetDirectoryName(home)!, "jourfold", "launcher.json") })
        {
            try
            {
                if (!File.Exists(launcher)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(launcher));
                var exe = doc.RootElement.TryGetProperty("executable", out var e) ? e.GetString() : null;
                if (exe is null || !File.Exists(exe)) continue;
                executable = exe;
                version = doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
                break;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
            }
        }
        var trips = RecentTrips(Path.Combine(home, "local.db"));
        return new JourfoldInfo(executable is not null || File.Exists(Path.Combine(home, "local.db")), version, executable, trips);
    }

    private static IReadOnlyList<JourfoldTrip> RecentTrips(string database)
    {
        if (!File.Exists(database)) return [];
        try
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT path, title FROM recent ORDER BY opened DESC";
            using var reader = command.ExecuteReader();
            var trips = new List<JourfoldTrip>();
            while (reader.Read())
            {
                var path = reader.GetString(0);
                if (Directory.Exists(path) && File.Exists(Path.Combine(path, "travel.yaml"))) trips.Add(new JourfoldTrip(path, reader.GetString(1)));
            }
            return trips;
        }
        catch (SqliteException)
        {
            return [];
        }
    }
}
