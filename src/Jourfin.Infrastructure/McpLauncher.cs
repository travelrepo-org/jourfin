using Jourfin.Core.Abstractions;
using NodaTime;

namespace Jourfin.Infrastructure;

/// <summary><c>--mcp &lt;file&gt; [--read-only]</c> for the command line and the desktop executable alike (mcp.md §1).</summary>
public static class McpLauncher
{
    /// <summary>Runs the MCP server on standard input and output; the exit code for the process.</summary>
    /// <param name="args">The arguments after <c>--mcp</c>.</param>
    /// <param name="cancellation">Stops it.</param>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellation = default)
    {
        var file = args.FirstOrDefault(a => !a.StartsWith('-'));
        if (file is null)
        {
            await Console.Error.WriteLineAsync("Usage: --mcp <file.jourfin> [--read-only]");
            return 2;
        }
        var store = new LocalStore();
        using var cache = new MediaCache(Path.Combine(store.Root, "cache"));
        // Never waits for a keyring dialog nobody sees.
        ISecretStore secrets = new OsSecretStore(interactive: false);
        return await Jourfin.Mcp.ProjectServer.RunStdioAsync(file, args.Contains("--read-only"), store.Root, cache, cache, secrets, SystemClock.Instance, cancellation);
    }
}
