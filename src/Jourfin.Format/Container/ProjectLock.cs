using System.Diagnostics;
using System.Text.Json;
using NodaTime;

namespace Jourfin.Format.Container;

/// <summary>Who holds a project open for writing.</summary>
/// <param name="ProcessId">The process.</param>
/// <param name="Host">The computer's name.</param>
/// <param name="Since">When it took the lock.</param>
public sealed record LockOwner(int ProcessId, string Host, Instant Since);

/// <summary>
/// The sidecar <c>&lt;file&gt;.lock</c> that keeps one writer per project. A second opener gets the file
/// read-only with the owner as the reason. A lock whose process is gone on this computer and that is older
/// than a day is stale; it can be taken over after the user confirms (command line: <c>--force</c>).
/// </summary>
public sealed class ProjectLock : IDisposable
{
    private static readonly Duration StaleAfter = Duration.FromDays(1);
    private readonly string _path;
    private bool _released;

    private ProjectLock(string path, LockOwner owner)
    {
        _path = path;
        Owner = owner;
    }

    /// <summary>This lock's owner record.</summary>
    public LockOwner Owner { get; }

    /// <summary>The lock file of a project file.</summary>
    /// <param name="project">The project file.</param>
    public static string PathOf(string project) => project + ".lock";

    /// <summary>Takes the lock, or reports who has it.</summary>
    /// <param name="project">The project file.</param>
    /// <param name="now">The current time.</param>
    /// <param name="takeOverStale">Whether to take over a stale lock.</param>
    /// <returns>The lock, or null and the current owner with whether that lock is stale.</returns>
    public static (ProjectLock? Lock, LockOwner? HeldBy, bool Stale) TryAcquire(string project, Instant now, bool takeOverStale = false)
    {
        var path = PathOf(project);
        // The file keeps milliseconds; the owner record must compare equal to what is read back.
        var owner = new LockOwner(Environment.ProcessId, Environment.MachineName, Instant.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, new Record(owner.ProcessId, owner.Host, owner.Since.ToUnixTimeMilliseconds()));
                }
                return (new ProjectLock(path, owner), null, false);
            }
            catch (IOException) when (File.Exists(path))
            {
                var held = Read(path);
                var stale = held is null || IsStale(held, now);
                if (!stale || !takeOverStale || attempt > 0) return (null, held, stale);
                File.Delete(path);
            }
        }
        return (null, null, false);
    }

    /// <summary>The owner written in a lock file, or null when it cannot be read.</summary>
    /// <param name="lockFile">The lock file.</param>
    public static LockOwner? Read(string lockFile)
    {
        try
        {
            var record = JsonSerializer.Deserialize<Record>(File.ReadAllText(lockFile));
            return record is null ? null : new LockOwner(record.Pid, record.Host, Instant.FromUnixTimeMilliseconds(record.Since));
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether a lock's owner is gone: same computer, process not running, older than a day.</summary>
    /// <param name="owner">The owner.</param>
    /// <param name="now">The current time.</param>
    public static bool IsStale(LockOwner owner, Instant now) =>
        owner.Host == Environment.MachineName && !IsRunning(owner.ProcessId) && now - owner.Since > StaleAfter;

    /// <summary>Releases the lock.</summary>
    public void Dispose()
    {
        if (_released) return;
        _released = true;
        if (Read(_path) is { } held && held.ProcessId == Owner.ProcessId && held.Since == Owner.Since) File.Delete(_path);
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private sealed record Record(int Pid, string Host, long Since);
}
