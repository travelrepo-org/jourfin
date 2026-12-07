using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Jourfin.Application.Media;
using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using Jourfin.Mcp;
using Jourfin.Media;
using Jourfin.Templates;

namespace Jourfin.Desktop;

/// <summary>
/// The window as the MCP server's host (mcp.md §2, attached): every call runs on the UI thread as a command marked as
/// the assistant's, shows at once and is undone like any other step ("Assistant: …").
/// </summary>
public sealed class WindowHost(ShellModel model) : IProjectHost
{
    private IDisposable? batch;

    private ProjectWorkspace W => model.Workspace ?? throw new InvalidOperationException("No project is open.");

    private static Task<T> Ui<T>(Func<T> work) => Dispatcher.UIThread.CheckAccess() ? Task.FromResult(work()) : Dispatcher.UIThread.InvokeAsync(work).GetTask();

    /// <inheritdoc />
    public string Mode => "attached";

    /// <inheritdoc />
    public string Path => W.Path;

    /// <inheritdoc />
    public Project Document => W.Document;

    /// <inheritdoc />
    public bool Dirty => W.Dirty;

    /// <inheritdoc />
    public TemplateCatalog Templates => model.Templates.For(W.Document.Templates);

    /// <inheritdoc />
    public Exports Exports => model.Exports!;

    /// <inheritdoc />
    public IMediaCache Cache => model.Cache;

    /// <inheritdoc />
    public ICatalogStore Catalog => model.Cache;

    /// <inheritdoc />
    public FfmpegDecoder? Decoder => model.Ffmpeg is { } tools ? new FfmpegDecoder(tools) : null;

    /// <inheritdoc />
    public IMediaSource ReaderFor(MediaSource source) => model.ReaderFor(source);

    /// <inheritdoc />
    public BuiltTrack Built(Track track) => model.Built(track);

    /// <inheritdoc />
    public Task<CommandResult> RunAsync(DocumentCommand command) => Ui(() =>
    {
        var result = W.Execute(command with { Origin = CommandOrigin.Assistant });
        model.Refresh();
        return result;
    });

    /// <inheritdoc />
    public async Task<T> OnWorkspaceAsync<T>(Func<ProjectWorkspace, Task<T>> work)
    {
        var task = await Ui(() => work(W));
        var result = await task;
        await Ui(() =>
        {
            model.Refresh();
            return true;
        });
        return result;
    }

    /// <inheritdoc />
    public async Task SaveAsync() => await (await Ui(() => model.SaveAsync()));

    /// <inheritdoc />
    public void BeginChanges(string labelKey) => Ui(() => batch ??= W.Bus.BeginGroup(labelKey)).GetAwaiter().GetResult();

    /// <inheritdoc />
    public Task EndChangesAsync() => Ui(() =>
    {
        batch?.Dispose();
        batch = null;
        model.Refresh();
        return true;
    });
}

/// <summary>"Connect an AI assistant" (T09) and the window's endpoint for assistants.</summary>
public sealed partial class ShellModel
{
    private CancellationTokenSource? assistants;

    /// <summary>This executable, which serves a project to AI assistants when started with <c>--mcp</c>.</summary>
    public static string AssistantCommand => Environment.ProcessPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Jourfin.Desktop.exe" : "Jourfin.Desktop");

    /// <summary>The MCP client configuration for the open project, in the "mcpServers" format most assistants use.</summary>
    /// <param name="readOnly">Only the reading tools.</param>
    public string AssistantConfiguration(bool readOnly)
    {
        if (Workspace is not { } w) return "";
        var args = new JsonArray("--mcp", w.Path);
        if (readOnly) args.Add("--read-only");
        var root = new JsonObject { ["mcpServers"] = new JsonObject { [AssistantServerName(w.Document.Title)] = new JsonObject { ["command"] = AssistantCommand, ["args"] = args } } };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>A short ASCII server name such as "jourfin-spring-in-japan", which every MCP client accepts.</summary>
    /// <param name="title">The project's title.</param>
    public static string AssistantServerName(string title)
    {
        var slug = new StringBuilder();
        foreach (var c in title.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(c);
            else if (char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark && slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }
        var name = slug.ToString().Trim('-');
        return "jourfin-" + (name.Length == 0 ? "project" : name.Length > 40 ? name[..40].TrimEnd('-') : name);
    }

    /// <summary>The dialog.</summary>
    public Task ConnectAssistantAsync() => Workspace is null ? Task.CompletedTask : Interaction.ConnectAssistantAsync(this);

    /// <summary>Whether the window listens for assistants on its open project; tests turn it off.</summary>
    public bool ListenForAssistants { get; set; } = true;

    /// <summary>Starts listening for assistants on the open project, so <c>--mcp</c> attaches to this window.</summary>
    private void StartAssistants()
    {
        StopAssistants();
        if (!ListenForAssistants || Workspace is not { ReadOnly: false } w) return;
        assistants = new CancellationTokenSource();
        var token = assistants.Token;
        _ = Task.Run(() => AssistantEndpoint.ListenAsync(w.Path, Store.Root, new WindowHost(this), token), token);
    }

    private void StopAssistants()
    {
        assistants?.Cancel();
        assistants?.Dispose();
        assistants = null;
    }
}
