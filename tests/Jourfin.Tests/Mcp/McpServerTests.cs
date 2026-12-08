using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Jourfin.Infrastructure;
using Jourfin.Mcp;
using Jourfin.Media;
using Jourfin.Templates;
using Jourfin.Tests.Desktop;
using Jourfin.Tests.Format;
using Jourfin.Tests.Media;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Tests.Mcp;

/// <summary>The MCP server (T09): every tool through the protocol, headless and attached to the window, with the same result.</summary>
public sealed partial class McpServerTests
{
    private static async Task<McpClient> Connect(IProjectHost host, bool readOnly, CancellationToken stop)
    {
        var toServer = new Pipe();
        var toClient = new Pipe();
        var server = ProjectServer.Create(new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()), host, readOnly);
        _ = server.RunAsync(stop);
        return await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: stop);
    }

    private static async Task<JsonNode> Call(McpClient client, string tool, object? arguments = null, bool error = false)
    {
        var args = arguments is null ? new Dictionary<string, object?>() : JsonSerializer.SerializeToElement(arguments).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
        var result = await client.CallToolAsync(tool, args);
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
        Assert.True(error == (result.IsError == true), tool + ": " + text);
        return error ? JsonValue.Create(text) : JsonNode.Parse(text)!;
    }

    /// <summary>Kyoto Station.</summary>
    private static readonly (double Lat, double Lon) Kyoto = (34.9858, 135.7588);

    /// <summary>Six painted photos in a folder, in two chapters of the person's own (no trip).</summary>
    private static async Task Fill(ProjectWorkspace workspace, IMediaCache cache, string folder)
    {
        for (var i = 1; i <= 6; i++)
        {
            SyntheticPhoto.Write(folder, $"DSC0{4800 + i}.JPG", SyntheticPhoto.Jpeg(300, 200, new SKColor((byte)(30 * i), 120, 160), new SyntheticPhoto.Exif(new DateTime(2027, 4, 4, 9 + i, 0, 0), "+09:00", "SONY", "ILCE-7M4", 1, Kyoto.Lat + i * 0.001, Kyoto.Lon)));
        }
        await new MediaImport(workspace, cache).ImportAsync([folder]);
        var ids = workspace.Document.Library.OrderBy(m => m.Name).Select(m => m.Id).ToList();
        workspace.Execute(new AddChapter(new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual("Kyoto"), Media = Suggested<ValueList<Id<MediaItem>>>.Manual([.. ids.Take(4)]) }));
        workspace.Execute(new AddChapter(new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual("Nara"), Media = Suggested<ValueList<Id<MediaItem>>>.Manual([.. ids.Skip(4)]) }));
    }

    /// <summary>The acceptance's session: a first draft, a moved photo, a caption, a look at a page, the PDF. Returns what it made.</summary>
    private static async Task<string> Session(McpClient client, string pdf)
    {
        var project = await Call(client, "get_project");
        Assert.Equal(6, (int)project["counts"]!["photos"]!);
        var guide = await client.CallToolAsync("read_guide", new Dictionary<string, object?>());
        Assert.Contains("render_preview", string.Concat(guide.Content.OfType<TextContentBlock>().Select(t => t.Text)), StringComparison.Ordinal);

        var draft = await Call(client, "build_draft");
        var book = (string)draft["production"]!;
        var pages = draft["pages"]!.AsArray();
        var production = await Call(client, "get_production", new { id = book });
        var photoPage = production["pages"]!.AsArray().First(p => (string?)p!["template"] == "jourfin.pages.photos")!;
        var photo = photoPage["elements"]!.AsArray().First(e => (string)e!["type"]! == "photo")!;
        var x = (double)photo["frame"]!["x"]!;
        var moved = await Call(client, "update_element", new { id = (string)photo["id"]!, patch = new { frame = new { x = x + 5 } } });
        Assert.Equal(x + 5, (double)moved["frame"]!["x"]!);

        var media = (string)photo["media"]!;
        var captioned = await Call(client, "set_caption", new { id = media, caption = "Fushimi Inari Taisha in the morning" });
        Assert.Equal("Fushimi Inari Taisha in the morning", (string)captioned["caption"]!);

        var preview = await client.CallToolAsync("render_preview", new Dictionary<string, object?> { ["page"] = (string)photoPage["id"]!, ["width"] = 400 });
        var image = Assert.Single(preview.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        using (var bitmap = SKBitmap.Decode(image.DecodedData.ToArray())) Assert.Equal(400, bitmap.Width);

        var check = await Call(client, "prepare_export", new { production = book });
        Assert.NotNull(check["diagnostics"]);
        var export = await Call(client, "export", new { production = book, path = pdf, screen = true });
        Assert.True((bool)export["exported"]!, export.ToJsonString());
        Assert.True(File.Exists(pdf));

        var after = await Call(client, "get_production", new { id = book });
        var element = after["pages"]!.AsArray().SelectMany(p => p!["elements"]!.AsArray()).First(e => (string)e!["id"]! == (string)photo["id"]!)!;
        return string.Join("|", pages.Count, after["pages"]!.AsArray().Select(p => (string?)p!["template"]).Aggregate((a, b) => a + "," + b), (double)element["frame"]!["x"]!,
            after["pages"]!.AsArray().Count(p => (bool)p!["edited"]!));
    }

    [Fact]
    public async Task HeadlessTheAssistantBuildsADraftMovesAPhotoWritesACaptionLooksAndExports()
    {
        using var temp = new TempFolder();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var file = temp.File("Odds and ends.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Odds and ends", StorageMode.Portable, new FixedClock(TestWindow.Now))).Value!;
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        await Fill(workspace, cache, Path.Combine(temp.Path, "Camera"));
        await workspace.SaveAsync(TestContext.Current.CancellationToken);
        using var host = new HeadlessHost(workspace, cache, cache, TemplateCatalog.BuiltIn, _ => new FolderSource(), null);
        var client = await Connect(host, readOnly: false, stop.Token);
        var made = await Session(client, temp.File("book.pdf"));

        // Headless, each change is in the file already.
        var reopened = await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken);
        Assert.Single(reopened.Document!.Productions);
        Assert.Contains(reopened.Document.Library, m => m.Caption == "Fushimi Inari Taisha in the morning");

        // A refused call changes nothing and names the rule.
        var shown = reopened.Document.Productions[0].Pages.SelectMany(p => p.Elements.OfType<PhotoElement>()).First().Media!.Value;
        var before = host.Document;
        var refused = await Call(client, "remove_media", new { ids = new[] { shown.Value.ToString() } }, error: true);
        Assert.Contains("media.in-use", refused.GetValue<string>(), StringComparison.Ordinal);
        Assert.Same(before, host.Document);
        await stop.CancelAsync();
        Assert.Equal(Expected, made);
    }

    /// <summary>Five pages (cover, and per chapter an opener and a photo page; no trip, so no summary), the photo moved from 20 to 25 mm, one page edited.</summary>
    private const string Expected = "5|jourfin.pages.cover,jourfin.pages.chapter-opener,jourfin.pages.photos,jourfin.pages.chapter-opener,jourfin.pages.photos|25|1";

    [AvaloniaFact]
    public async Task AttachedTheSameSessionShowsInTheWindowAndUndoesThere()
    {
        using var t = new TestWindow();
        await t.CreateAsync("Odds and ends");
        var m = t.Model;
        await Fill(m.Workspace!, m.Cache, t.File("Camera"));
        // Through the real endpoint, as `jourfin --mcp` would connect.
        using var stop = new CancellationTokenSource();
        var state = t.File("state-endpoint");
        var listening = Task.Run(() => AssistantEndpoint.ListenAsync(m.Workspace!.Path, state, new WindowHost(m), stop.Token));
        Stream? pipe = null;
        for (var i = 0; i < 50 && pipe is null; i++)
        {
            await Task.Delay(50);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            pipe = await AssistantEndpoint.TryConnectAsync(m.Workspace!.Path, state, readOnly: false, stop.Token);
        }
        Assert.NotNull(pipe);
        var client = await McpClient.CreateAsync(new StreamClientTransport(pipe!, pipe!), cancellationToken: stop.Token);
        var project = await Pump(Call(client, "get_project"));
        Assert.Equal("attached", (string)project["mode"]!);
        var made = await Pump(Session(client, t.File("book.pdf")));
        Assert.Equal(Expected, made);

        // The window shows the assistant's steps and undoes them.
        Assert.Single(m.Workspace!.Document.Productions);
        Assert.Equal("Undo: Assistant: Change photo details", m.UndoLabel);
        m.Undo();
        Assert.DoesNotContain(m.Workspace.Document.Library, x => x.Caption == "Fushimi Inari Taisha in the morning");

        // A token that is not the card's gets nothing.
        await stop.CancelAsync();
        await listening;
        Assert.False(File.Exists(Path.Combine(state, "assistants")) && Directory.GetFiles(Path.Combine(state, "assistants")).Length > 0);
    }

    [AvaloniaFact]
    public async Task AHeadlessServerHandsTheFileToTheWindowThatOpensItAndKeepsItsSession()
    {
        using var t = new TestWindow();
        await t.CreateAsync("Odds and ends");
        var m = t.Model;
        await Fill(m.Workspace!, m.Cache, t.File("Camera"));
        var path = m.Workspace!.Path;
        await m.Workspace.SaveAsync(TestContext.Current.CancellationToken);
        await m.CloseAsync();
        m.ListenForAssistants = true;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // An assistant works headless on the closed file.
        var workspace = (await ProjectWorkspace.OpenAsync(path, new FixedClock(TestWindow.Now))).Value!;
        Assert.False(workspace.ReadOnly);
        using var host = new HeadlessHost(workspace, m.Cache, m.Cache, TemplateCatalog.BuiltIn, _ => new FolderSource(), null);
        await using var session = new HeadlessSession(path, m.Store.Root, host, readOnly: false);
        var toServer = new Pipe();
        var toClient = new Pipe();
        var server = McpServer.Create(new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()), session.Options);
        _ = server.RunAsync(stop.Token);
        var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: stop.Token);
        var first = workspace.Document.Library[0].Id.Value.ToString();
        await Call(client, "set_caption", new { id = first, caption = "Before the window opened" });
        Assert.Equal("headless", (string)(await Call(client, "get_project"))["mode"]!);

        // The person opens the file: the server lets go, the window holds it, and the same session goes on there.
        await Pump(m.OpenAsync(path).ContinueWith(_ => true, TaskScheduler.Default));
        Assert.True(host.Released);
        Assert.False(m.Workspace!.ReadOnly);
        Assert.Contains(m.Workspace.Document.Library, x => x.Caption == "Before the window opened");
        Assert.Contains(t.Answers.Toasts, x => x == m.Strings["AssistantHandedOver"]);
        var project = await Pump(Call(client, "get_project"));
        Assert.Equal("attached", (string)project["mode"]!);
        Assert.True(session.Forwarding);
        var second = m.Workspace.Document.Library[1].Id.Value.ToString();
        await Pump(Call(client, "set_caption", new { id = second, caption = "After the window opened" }));
        Assert.Contains(m.Workspace.Document.Library, x => x.Caption == "After the window opened");
        Assert.Equal("Undo: Assistant: Change photo details", m.UndoLabel);
        await stop.CancelAsync();
    }

    /// <summary>Runs the UI thread while a call that needs it is under way.</summary>
    private static async Task<T> Pump<T>(Task<T> call)
    {
        while (!call.IsCompleted)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
        return await call;
    }

    [Fact]
    public async Task ReadOnlyOffersOnlyTheReadingToolsAndTheDocsListExactlyTheTools()
    {
        using var temp = new TempFolder();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Odds and ends.jourfin"), "Odds and ends", StorageMode.Portable, new FixedClock(TestWindow.Now))).Value!;
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        using var host = new HeadlessHost(workspace, cache, cache, TemplateCatalog.BuiltIn, _ => new FolderSource(), null);
        var reading = await (await Connect(host, readOnly: true, stop.Token)).ListToolsAsync();
        var all = await (await Connect(host, readOnly: false, stop.Token)).ListToolsAsync();
        Assert.Equal(ProjectServer.ToolNames(readOnly: true).Order(), reading.Select(x => x.Name).Order());
        Assert.Equal(14, reading.Count);
        Assert.Equal(ProjectServer.ToolNames().Order(), all.Select(x => x.Name).Order());

        // docs/mcp.md's tables and the guide's lists name exactly these tools.
        var docs = File.ReadAllText(Path.Combine(FormatSupport.Root, "docs", "mcp.md"));
        var section = docs[docs.IndexOf("## 3. Tools", StringComparison.Ordinal)..docs.IndexOf("## 4. Safety", StringComparison.Ordinal)];
        var tabled = TableNames().Matches(section).SelectMany(x => BacktickNames().Matches(x.Groups[1].Value).Select(y => y.Groups[1].Value)).ToHashSet();
        Assert.Equal(ProjectServer.ToolNames().Order(), tabled.Order());
        var guide = ProjectServer.Guide[ProjectServer.Guide.IndexOf("## Tools", StringComparison.Ordinal)..];
        Assert.Equal(ProjectServer.ToolNames().Order(), BacktickNames().Matches(guide).Select(x => x.Groups[1].Value).Where(n => n != "--read-only").Distinct().Order());
        await stop.CancelAsync();
    }

    [Fact]
    public async Task TheAssistantFiltersPagesAndLooksAtPhotosAsAContactSheet()
    {
        using var temp = new TempFolder();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Odds and ends.jourfin"), "Odds and ends", StorageMode.Portable, new FixedClock(TestWindow.Now))).Value!;
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        await Fill(workspace, cache, Path.Combine(temp.Path, "Camera"));
        var ids = workspace.Document.Library.OrderBy(m => m.Name).Select(m => m.Id).ToList();
        workspace.Execute(new UpdateMedia(ids[1], Rating: 4));
        workspace.Execute(new UpdateMedia(ids[3], Rating: 5));
        using var host = new HeadlessHost(workspace, cache, cache, TemplateCatalog.BuiltIn, _ => new FolderSource(), null);
        var client = await Connect(host, readOnly: true, stop.Token);

        // Taken 10:00 to 15:00 on 4 April: two in the morning, the rest in the afternoon.
        Assert.Equal(2, (int)(await Call(client, "list_media", new { timeOfDay = "morning" }))["total"]!);
        Assert.Equal(2, (int)(await Call(client, "list_media", new { minRating = 4 }))["total"]!);
        Assert.Equal(6, (int)(await Call(client, "list_media", new { from = "2027-04-04", to = "2027-04-04", kind = "photo" }))["total"]!);
        Assert.Equal(0, (int)(await Call(client, "list_media", new { withoutPlace = true }))["total"]!);
        Assert.Equal(6, (int)(await Call(client, "list_media", new { provenance = "measured" }))["total"]!);
        var page = await Call(client, "list_media", new { offset = 4, limit = 4 });
        Assert.Equal(2, page["media"]!.AsArray().Count);
        Assert.Null(page["next_offset"]);
        Assert.Equal(4, (int)(await Call(client, "list_media", new { limit = 4 }))["next_offset"]!);

        // Four photos as a sheet of 2 × 2 tiles of 256 pixels, and the legend says which is which.
        var shown = await client.CallToolAsync("view_media", new Dictionary<string, object?> { ["ids"] = ids.Take(4).Select(i => i.Value.ToString()).ToArray() });
        var sheet = Assert.Single(shown.Content.OfType<ImageContentBlock>());
        using (var bitmap = SKBitmap.Decode(sheet.DecodedData.ToArray())) Assert.Equal(2 * 256 + 3 * 8, bitmap.Width);
        var legend = JsonNode.Parse(Assert.Single(shown.Content.OfType<TextContentBlock>()).Text)!["tiles"]!.AsArray();
        Assert.Equal(ids.Take(4).Select(i => i.Value.ToString()), legend.Select(t => (string)t!["id"]!));
        var one = await client.CallToolAsync("view_media", new Dictionary<string, object?> { ["ids"] = new[] { ids[0].Value.ToString() } });
        using (var bitmap = SKBitmap.Decode(Assert.Single(one.Content.OfType<ImageContentBlock>()).DecodedData.ToArray())) Assert.Equal(1024 + 2 * 8, bitmap.Width);
        await stop.CancelAsync();
    }

    [GeneratedRegex(@"^\| ([^|]+) \|", RegexOptions.Multiline)]
    private static partial Regex TableNames();

    [GeneratedRegex(@"`([a-z_-]+)`")]
    private static partial Regex BacktickNames();
}
