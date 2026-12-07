using System.IO.Pipes;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jourfin.Application;
using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using Jourfin.Media;
using Jourfin.Templates;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NodaTime;

namespace Jourfin.Mcp;

/// <summary>
/// The Jourfin MCP server for one project (mcp.md). Over standard input and output, an assistant gets the project's
/// tools: attached to the Jourfin window that has the file open, or headless on the file itself. The server has no AI
/// logic and goes online only to the person's own Immich server when importing from it.
/// </summary>
public static class ProjectServer
{
    /// <summary>The agent guide (skills/jourfin/SKILL.md).</summary>
    public static string Guide { get; } = ReadGuide();

    /// <summary>The tools a server offers, by name, read-only or all.</summary>
    /// <param name="readOnly">Only the reading tools.</param>
    public static IReadOnlyList<string> ToolNames(bool readOnly = false) =>
        [.. typeof(ProjectTools).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()).OfType<McpServerToolAttribute>().Where(a => !readOnly || a.ReadOnly).Select(a => a.Name!)];

    /// <summary>Server name, instructions and tools for a host.</summary>
    /// <param name="host">Where the commands go.</param>
    /// <param name="readOnly">Only the reading tools.</param>
    public static McpServerOptions Options(IProjectHost host, bool readOnly)
    {
        var tools = new ProjectTools(host, readOnly);
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var method in typeof(ProjectTools).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            if (method.GetCustomAttribute<McpServerToolAttribute>() is not { } attribute) continue;
            if (readOnly && !attribute.ReadOnly) continue;
            collection.Add(McpServerTool.Create(method, tools));
        }
        return new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "jourfin", Title = "Jourfin project", Version = AppInfo.Version },
            ServerInstructions =
                "These tools work on one Jourfin project: photos and videos, chapters, and productions such as a photo book. "
                + "Call read_guide once before your first change. Start with get_project and get_storyboard. "
                + "Look at pages you change with render_preview. Everything Jourfin suggests may be changed. "
                + (readOnly ? "This server is read-only." : host.Mode == "attached"
                    ? "The project is open in Jourfin: your changes show at once and the person can undo them. Save only when asked."
                    : "Nobody has the project open: each change is saved to the file at once."),
            ToolCollection = collection,
        };
    }

    /// <summary>A server on any transport, for embedding and tests.</summary>
    /// <param name="transport">The transport.</param>
    /// <param name="host">Where the commands go.</param>
    /// <param name="readOnly">Only the reading tools.</param>
    public static McpServer Create(ITransport transport, IProjectHost host, bool readOnly = false) => McpServer.Create(transport, Options(host, readOnly));

    /// <summary>
    /// <c>jourfin --mcp &lt;file&gt;</c>: hands standard input and output to the Jourfin window that has the file open, or
    /// serves the file headless when none has.
    /// </summary>
    /// <param name="file">The project file.</param>
    /// <param name="readOnly">Only the reading tools.</param>
    /// <param name="state">The local app data folder (endpoint files, cache, templates).</param>
    /// <param name="cache">The local cache.</param>
    /// <param name="catalog">The source catalogue.</param>
    /// <param name="secrets">The secret store, for server keys.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="cancellation">Stops it.</param>
    public static async Task<int> RunStdioAsync(string file, bool readOnly, string state, IMediaCache cache, ICatalogStore catalog, ISecretStore secrets, IClock clock, CancellationToken cancellation)
    {
        file = Path.GetFullPath(file);
        if (await AssistantEndpoint.TryConnectAsync(file, state, readOnly, cancellation) is { } pipe)
        {
            await using (pipe)
            {
                using var input = Console.OpenStandardInput();
                using var output = Console.OpenStandardOutput();
                var up = input.CopyToAsync(pipe, cancellation);
                var down = pipe.CopyToAsync(output, cancellation);
                await Task.WhenAny(up, down);
            }
            return 0;
        }
        var opened = await ProjectWorkspace.OpenAsync(file, clock, cancellation: cancellation);
        if (!opened.Succeeded)
        {
            await Console.Error.WriteLineAsync(string.Join("; ", opened.Diagnostics.Select(d => d.Code)));
            return 3;
        }
        var templates = new TemplateCatalog(null, Path.Combine(state, "templates"));
        var decoder = FfmpegLocator.Find() is { } tools ? new FfmpegDecoder(tools) : null;
        var immich = new Jourfin.Media.Immich.ImmichSource(secrets);
        using var host = new HeadlessHost(opened.Value!, cache, catalog, templates, s => s.Kind == SourceKind.Immich ? immich : new FolderSource(), decoder);
        await using var session = new HeadlessSession(file, state, host, readOnly || opened.Value!.ReadOnly);
        var options = session.Options;
        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        await server.RunAsync(cancellation);
        return 0;
    }

    private static string ReadGuide()
    {
        using var stream = typeof(ProjectServer).Assembly.GetManifestResourceStream("Jourfin.Mcp.SKILL.md")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// A headless server's side of the hand-over (gap round after T09; mcp.md §2): while it holds the file it offers a
/// release endpoint. When a Jourfin window opens the file it asks for it; the server saves, lets go of the file, and
/// from then on forwards every tool call to the window's endpoint, so the assistant keeps its session and its changes
/// appear in the window, undoable there.
/// </summary>
public sealed class HeadlessSession : IAsyncDisposable
{
    private readonly string file;
    private readonly string state;
    private readonly HeadlessHost host;
    private readonly bool readOnly;
    private readonly CancellationTokenSource stop = new();
    private readonly Task listening;
    private readonly SemaphoreSlim connecting = new(1, 1);
    private ModelContextProtocol.Client.McpClient? window;

    /// <summary>Starts offering the release endpoint.</summary>
    /// <param name="file">The project file.</param>
    /// <param name="state">The local app data folder.</param>
    /// <param name="host">The headless host.</param>
    /// <param name="readOnly">Only the reading tools.</param>
    public HeadlessSession(string file, string state, HeadlessHost host, bool readOnly)
    {
        (this.file, this.state, this.host, this.readOnly) = (Path.GetFullPath(file), state, host, readOnly);
        Options = ProjectServer.Options(host, readOnly);
        Options.Filters.Request.CallToolFilters.Add(next => async (request, cancellation) =>
        {
            if (!host.Released) return await next(request, cancellation);
            var client = await WindowAsync(cancellation);
            if (client is null)
            {
                return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "project.handed-over: the project is open in a Jourfin window that does not answer; start the server again." }] };
            }
            return await client.CallToolAsync(request.Params!, cancellation);
        });
        listening = AssistantEndpoint.OfferReleaseAsync(this.file, state, async () => await host.ReleaseAsync(), stop.Token);
    }

    /// <summary>The server's options, with the forwarding filter.</summary>
    public McpServerOptions Options { get; }

    /// <summary>Whether calls go to a window now.</summary>
    public bool Forwarding => window is not null;

    private async Task<ModelContextProtocol.Client.McpClient?> WindowAsync(CancellationToken cancellation)
    {
        await connecting.WaitAsync(cancellation);
        try
        {
            // The window publishes its endpoint once it has opened the file; wait for it a while.
            for (var tries = 0; window is null && tries < 120; tries++)
            {
                if (await AssistantEndpoint.TryConnectAsync(file, state, readOnly, cancellation) is { } pipe)
                {
                    window = await ModelContextProtocol.Client.McpClient.CreateAsync(new StreamClientTransport(pipe, pipe), cancellationToken: cancellation);
                    break;
                }
                await Task.Delay(250, cancellation);
            }
            return window;
        }
        finally
        {
            connecting.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        try
        {
            await listening;
        }
        catch (OperationCanceledException)
        {
        }
        if (window is not null) await window.DisposeAsync();
        stop.Dispose();
        connecting.Dispose();
    }
}

/// <summary>
/// The local endpoint of a Jourfin window for its open project (mcp.md §2): a named pipe (a Unix socket on Linux and
/// macOS) named by the file's hash, and a per-session token in a file only the person can read. A server started with
/// <c>--mcp</c> connects, proves the token and hands over its standard input and output.
/// </summary>
public static class AssistantEndpoint
{
    private sealed record Card(string Pipe, string Token);

    private static string Hash(string file) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? file.ToUpperInvariant() : file)))[..24];

    private static string CardPath(string file, string state) => Path.Combine(state, "assistants", Hash(file) + ".json");

    private static string HolderPath(string file, string state) => Path.Combine(state, "assistants", Hash(file) + ".holder.json");

    private static async Task<(string Path, Card Card)> Publish(string path, string file, CancellationToken cancellation)
    {
        var card = new Card("jourfin-" + Hash(file) + "-" + Guid.NewGuid().ToString("N")[..8], Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(card), cancellation);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return (path, card);
    }

    private static void Remove(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// A headless server's release endpoint: a window that proves the token with <c>release</c> gets the file; the
    /// server answers <c>released</c> once it has saved and let go. Ends after one release or when cancelled.
    /// </summary>
    /// <param name="file">The project file.</param>
    /// <param name="state">The local app data folder.</param>
    /// <param name="release">Saves and lets go of the file.</param>
    /// <param name="cancellation">Stops offering it and removes the endpoint file.</param>
    public static async Task OfferReleaseAsync(string file, string state, Func<Task> release, CancellationToken cancellation)
    {
        var (path, card) = await Publish(HolderPath(Path.GetFullPath(file), state), Path.GetFullPath(file), cancellation);
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                await using var pipe = new NamedPipeServerStream(card.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellation);
                var line = await ReadLine(pipe, cancellation);
                if (line != card.Token + " release") continue;
                Remove(path);
                await release();
                await pipe.WriteAsync("released\n"u8.ToArray(), cancellation);
                await pipe.FlushAsync(cancellation);
                return;
            }
        }
        finally
        {
            Remove(path);
        }
    }

    /// <summary>
    /// Asks a headless server that holds the file to let go of it, before a window opens it. True when one did; false
    /// when none holds it or it did not answer within the timeout.
    /// </summary>
    /// <param name="file">The project file.</param>
    /// <param name="state">The local app data folder.</param>
    /// <param name="cancellation">Stops it.</param>
    public static async Task<bool> RequestReleaseAsync(string file, string state, CancellationToken cancellation = default)
    {
        var path = HolderPath(Path.GetFullPath(file), state);
        if (!File.Exists(path)) return false;
        Card? card;
        try
        {
            card = JsonSerializer.Deserialize<Card>(await File.ReadAllTextAsync(path, cancellation));
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return false;
        }
        if (card is null) return false;
        await using var pipe = new NamedPipeClientStream(".", card.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(2000, cancellation);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(card.Token + " release\n"), cancellation);
            await pipe.FlushAsync(cancellation);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(15000);
            return await ReadLine(pipe, timeout.Token) == "released";
        }
        catch (Exception e) when (e is TimeoutException or IOException or OperationCanceledException)
        {
            // A card left behind by a server that ended without removing it.
            if (!cancellation.IsCancellationRequested) Remove(path);
            return false;
        }
    }

    /// <summary>
    /// Listens for assistants on a project until cancelled. Each connection that proves the token gets a server over
    /// the pipe with the host the window gives.
    /// </summary>
    /// <param name="file">The project file.</param>
    /// <param name="state">The local app data folder.</param>
    /// <param name="host">The window's host.</param>
    /// <param name="cancellation">Stops listening and removes the endpoint file.</param>
    public static async Task ListenAsync(string file, string state, IProjectHost host, CancellationToken cancellation)
    {
        file = Path.GetFullPath(file);
        var (path, card) = await Publish(CardPath(file, state), file, cancellation);
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var pipe = new NamedPipeServerStream(card.Pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await pipe.WaitForConnectionAsync(cancellation);
                }
                catch (OperationCanceledException)
                {
                    await pipe.DisposeAsync();
                    break;
                }
                _ = Serve(pipe, card.Token, host, cancellation);
            }
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task Serve(NamedPipeServerStream pipe, string token, IProjectHost host, CancellationToken cancellation)
    {
        await using (pipe)
        {
            var first = await ReadLine(pipe, cancellation);
            var parts = first?.Split(' ') ?? [];
            if (parts.Length < 1 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(parts[0]), Encoding.UTF8.GetBytes(token))) return;
            var readOnly = parts.Length > 1 && parts[1] == "read-only";
            var options = ProjectServer.Options(host, readOnly);
            await using var server = McpServer.Create(new StreamServerTransport(pipe, pipe), options);
            try
            {
                await server.RunAsync(cancellation);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }
    }

    private static async Task<string?> ReadLine(Stream stream, CancellationToken cancellation)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (bytes.Count < 200 && await stream.ReadAsync(one, cancellation) == 1)
        {
            if (one[0] == '\n') return Encoding.UTF8.GetString([.. bytes]);
            bytes.Add(one[0]);
        }
        return null;
    }

    /// <summary>Connects to the window that has the file open, or null when none has.</summary>
    /// <param name="file">The project file.</param>
    /// <param name="state">The local app data folder.</param>
    /// <param name="readOnly">Ask for the reading tools only.</param>
    /// <param name="cancellation">Stops it.</param>
    public static async Task<Stream?> TryConnectAsync(string file, string state, bool readOnly, CancellationToken cancellation)
    {
        var path = CardPath(Path.GetFullPath(file), state);
        if (!File.Exists(path)) return null;
        Card? card;
        try
        {
            card = JsonSerializer.Deserialize<Card>(await File.ReadAllTextAsync(path, cancellation));
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null;
        }
        if (card is null) return null;
        var pipe = new NamedPipeClientStream(".", card.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(2000, cancellation);
        }
        catch (Exception e) when (e is TimeoutException or IOException)
        {
            await pipe.DisposeAsync();
            return null;
        }
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(card.Token + (readOnly ? " read-only" : "") + "\n"), cancellation);
        await pipe.FlushAsync(cancellation);
        return pipe;
    }
}
