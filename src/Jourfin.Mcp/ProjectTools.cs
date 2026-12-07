using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jourfin.Application;
using Jourfin.Application.Media;
using Jourfin.Application.Story;
using Jourfin.Application.Templates;
using Jourfin.Application.Timeline;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Core.Serialization;
using Jourfin.Geo;
using Jourfin.Rendering.Pages;
using Jourfin.Templates;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NodaTime;
using NodaTime.Text;
using SkiaSharp;
using Page = Jourfin.Core.Model.Page;

namespace Jourfin.Mcp;

/// <summary>A refused call: the rule's code and a readable message. Nothing changed.</summary>
internal sealed class ProjectToolException(string code, string message) : McpException(code + ": " + message)
{
    public string Code { get; } = code;
}

/// <summary>
/// The tools of the project server (mcp.md §3). Every change is a document command with the same validation as the
/// window; results are compact JSON; geometry is in the production's unit; times are local wall times with the zone.
/// </summary>
internal sealed class ProjectTools(IProjectHost host, bool readOnly)
{
    private static readonly JsonSerializerOptions Output = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Strings English = Strings.For("en");
    private readonly SemaphoreSlim gate = new(1, 1);

    private Project D => host.Document;

    // ---- plumbing ----

    private async Task<string> Run(Func<Task<JsonNode>> action)
    {
        await gate.WaitAsync();
        try
        {
            return (await action()).ToJsonString(Output);
        }
        catch (IOException e)
        {
            throw new ProjectToolException("io.failed", e.Message);
        }
        finally
        {
            gate.Release();
        }
    }

    private Task<string> Run(Func<JsonNode> action) => Run(() => Task.FromResult(action()));

    private static string Message(Diagnostic d) => English.Has(d.MessageKey) ? English.Format(d.MessageKey, d.Arguments.Cast<object?>().ToArray()) : d.Code + " " + string.Join(", ", d.Arguments);

    private async Task Do(DocumentCommand command)
    {
        if (readOnly) throw new ProjectToolException("server.read-only", "This server is read-only.");
        var result = await host.RunAsync(command);
        if (!result.Succeeded) throw Refused(result.Diagnostics);
    }

    private static ProjectToolException Refused(IEnumerable<Diagnostic> diagnostics)
    {
        var first = diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) ?? diagnostics.First();
        return new ProjectToolException(first.Code, Message(first));
    }

    private static Guid Guid(string value, string what) =>
        System.Guid.TryParse(value, out var g) ? g : throw new ProjectToolException("argument.id", $"{what} is not an id: {value}");

    private MediaItem Media(string id) => D.Library.FirstOrDefault(m => m.Id.Value == Guid(id, "media")) ?? throw new ProjectToolException(DiagnosticCodes.NotFound, "No media item " + id);

    private Chapter Chapter(string id) => D.Storyboard.Chapters.FirstOrDefault(c => c.Id.Value == Guid(id, "chapter")) ?? throw new ProjectToolException(DiagnosticCodes.NotFound, "No chapter " + id);

    private Production Production(string id) => D.Productions.FirstOrDefault(p => p.Id.Value == Guid(id, "production")) ?? throw new ProjectToolException(DiagnosticCodes.NotFound, "No production " + id);

    private (Production Production, Page Page) PageOf(string id)
    {
        var g = Guid(id, "page");
        foreach (var p in D.Productions)
        {
            if (p.Pages.FirstOrDefault(x => x.Id.Value == g) is { } page) return (p, page);
        }
        throw new ProjectToolException(DiagnosticCodes.NotFound, "No page " + id);
    }

    private DayZones Zones => ChapterPhotos.Zones(D);

    private JsonNode? When(MediaItem m)
    {
        if (m.Taken?.Instant is { } at)
        {
            var local = Zones.Local(at);
            return new JsonObject { ["local"] = LocalDateTimePattern.ExtendedIso.Format(local.LocalDateTime), ["zone"] = local.Zone.Id, ["confidence"] = m.Taken.Confidence.ToString().ToLowerInvariant() };
        }
        return m.Taken?.Wall is { } wall ? new JsonObject { ["local"] = LocalDateTimePattern.ExtendedIso.Format(wall), ["zone"] = null, ["confidence"] = "uncalibrated" } : null;
    }

    private JsonObject MediaJson(MediaItem m, bool full = false)
    {
        var chapters = D.Storyboard.Chapters.Where(c => c.Media.Value.Contains(m.Id)).Select(c => (JsonNode)c.Id.Value.ToString()).ToArray();
        var usages = D.UsedIn(m.Id).Select(u => (JsonNode)new JsonObject { ["production"] = u.Production.Value.ToString(), ["page"] = u.Page.Value.ToString() }).ToArray();
        var o = new JsonObject
        {
            ["id"] = m.Id.Value.ToString(),
            ["name"] = m.Name,
            ["kind"] = m.Kind.ToString().ToLowerInvariant(),
            ["taken"] = When(m),
            ["position"] = m.Position is { } p ? new JsonObject { ["lat"] = p.Latitude, ["lon"] = p.Longitude, ["provenance"] = p.Provenance.ToString().ToLowerInvariant() } : null,
            ["camera"] = m.Camera,
            ["rating"] = m.Rating,
            ["tags"] = new JsonArray([.. m.Tags.Select(t => (JsonNode)t)]),
            ["caption"] = m.Caption,
            ["chapters"] = new JsonArray(chapters),
            ["used_on"] = new JsonArray(usages),
        };
        if (!full) return o;
        o["alt"] = m.Alt;
        o["size"] = new JsonObject { ["width"] = m.Width, ["height"] = m.Height };
        o["projection"] = m.Projection.Value.ToString().ToLowerInvariant();
        o["motion"] = m.Motion is not null;
        o["duration_s"] = m.Duration?.TotalSeconds;
        var chapter = D.Storyboard.Chapters.FirstOrDefault(c => c.Media.Value.Contains(m.Id) || c.Candidates.Contains(m.Id));
        if (chapter is not null && ChapterPhotos.Score(D, chapter, Zones, _ => null, new SuggestionOptions()).FirstOrDefault(s => s.Item.Id == m.Id) is { } scored)
        {
            o["suggestion"] = new JsonObject
            {
                ["picked"] = scored.Picked,
                ["reasons"] = new JsonArray([.. scored.Reasons.Select(r => (JsonNode)(r.Argument is null ? English[r.Key] : English.Format(r.Key, r.Argument)))]),
            };
        }
        return o;
    }

    private static JsonNode ElementJson(Element e) => JsonSerializer.SerializeToNode(e, CoreJson.Options)!;

    private JsonObject PageJson(Production p, Page page, int number) => new()
    {
        ["id"] = page.Id.Value.ToString(),
        ["number"] = number,
        ["template"] = page.Template,
        ["chapter"] = page.Chapter?.Value.ToString(),
        ["edited"] = page.Edited,
        ["elements"] = new JsonArray([.. page.Elements.Select(ElementJson)]),
    };

    // ---- reading ----

    [McpServerTool(Name = "read_guide", Title = "Read the guide", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("How a Jourfin project is built (media, chapters, productions, pages, slots, elements, bindings), the units, and how to work well. Read it once before making changes.")]
    public string ReadGuide() => ProjectServer.Guide;

    [McpServerTool(Name = "get_project", Title = "Project overview", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Title, mode (attached to the open window or headless), linked trips, sources, cameras with their clock, counts, outputs (productions), problems and unsaved changes.")]
    public Task<string> GetProject() => Run(() =>
    {
        var problems = Jourfin.Format.Semantics.Check(D, new HashSet<ContentHash>());
        return new JsonObject
        {
            ["id"] = D.Id.Value.ToString(),
            ["title"] = D.Title,
            ["mode"] = host.Mode,
            ["read_only"] = readOnly,
            ["storage"] = D.Mode == StorageMode.Portable ? "portable" : "linked",
            ["language"] = D.Language,
            ["trips"] = new JsonArray([.. D.TripSnapshots.Select(t => (JsonNode)new JsonObject { ["title"] = t.Title, ["start"] = t.Start?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["end"] = t.End?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["zone"] = t.Zone })]),
            ["sources"] = new JsonArray([.. D.Sources.Select(s => (JsonNode)new JsonObject { ["id"] = s.Id.Value.ToString(), ["kind"] = s.Kind.Value, ["name"] = s.Name })]),
            ["cameras"] = new JsonArray([.. Fusion.Cameras(D).Select(c => (JsonNode)new JsonObject
            {
                ["camera"] = c.Camera, ["photos"] = c.Photos, ["with_gps"] = c.WithGps, ["with_offset"] = c.WithOffset,
                ["offset"] = c.Clock?.Offset is { } o ? o.ToString("-H:mm", CultureInfo.InvariantCulture) : null, ["zone"] = c.Clock?.Zone,
            })]),
            ["counts"] = new JsonObject
            {
                ["photos"] = D.Library.Count(m => m.Kind == MediaKind.Photo),
                ["videos"] = D.Library.Count(m => m.Kind == MediaKind.Video),
                ["chapters"] = D.Storyboard.Chapters.Count,
                ["tracks"] = D.Tracks.Count,
                ["recordings"] = D.Recordings.Count,
                ["unplaced"] = D.Library.Count(m => m.Position is null),
            },
            ["productions"] = new JsonArray([.. D.Productions.Select(p => (JsonNode)new JsonObject { ["id"] = p.Id.Value.ToString(), ["kind"] = p.Kind.Value, ["title"] = p.Title, ["pages"] = p.Pages.Count })]),
            ["problems"] = new JsonObject { ["errors"] = problems.Count(x => x.Severity == Severity.Error), ["warnings"] = problems.Count(x => x.Severity == Severity.Warning) },
            ["unsaved_changes"] = host.Dirty,
        };
    });

    [McpServerTool(Name = "get_timeline", Title = "Timeline by day", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The days of the project: the trip's plan, photos per day, unplaced photos, and the tracks of each day, each day in the zone where the trip was.")]
    public Task<string> GetTimeline() => Run(() =>
    {
        var zones = Zones;
        var byDay = D.Library.Where(m => m.Taken?.Instant is not null).GroupBy(m => zones.DateOf(m.Taken!.Instant!.Value)).ToDictionary(g => g.Key, g => g.ToList());
        var plan = D.TripSnapshots.SelectMany(t => t.Days).GroupBy(d => d.Date).ToDictionary(g => g.Key, g => g.SelectMany(d => d.Items).ToList());
        var days = byDay.Keys.Concat(plan.Keys).Distinct().Order();
        var trackDays = D.Tracks.Select(t => (t.Name, Points: host.Built(t).Points.Where(p => p.Time is not null).Select(p => zones.DateOf(p.Time!.Value)).ToHashSet())).ToList();
        return new JsonObject
        {
            ["days"] = new JsonArray([.. days.Select(day => (JsonNode)new JsonObject
            {
                ["date"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["zone"] = zones.ZoneOf(day).Id,
                ["plan"] = new JsonArray([.. plan.GetValueOrDefault(day, []).Select(i => (JsonNode)i.Title)]),
                ["photos"] = byDay.GetValueOrDefault(day, []).Count,
                ["unplaced"] = byDay.GetValueOrDefault(day, []).Count(m => m.Position is null),
                ["tracks"] = new JsonArray([.. trackDays.Where(t => t.Points.Contains(day)).Select(t => (JsonNode)t.Name)]),
            })]),
            ["without_time"] = D.Library.Count(m => m.Taken?.Instant is null),
            ["provenance"] = new JsonObject(D.Library.Where(m => m.Position is not null).GroupBy(m => m.Position!.Provenance.ToString().ToLowerInvariant()).Select(g => KeyValuePair.Create(g.Key, (JsonNode?)g.Count()))),
        };
    });

    [McpServerTool(Name = "list_media", Title = "List library media", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Media in the library with time, place, provenance, rating, tags, caption, chapters and the pages that use them. Filters combine; page through with offset and limit.")]
    public Task<string> ListMedia(
        [Description("A day, yyyy-mm-dd, where the trip was that day.")] string? day = null,
        [Description("From this day on, yyyy-mm-dd.")] string? from = null,
        [Description("Up to and including this day, yyyy-mm-dd.")] string? to = null,
        [Description("A chapter id: its chosen photos, in order.")] string? chapter = null,
        [Description("Text in the name, caption or tags.")] string? text = null,
        [Description("Only this camera.")] string? camera = null,
        [Description("Only media no page uses.")] bool unused = false,
        [Description("At least this rating, 1 to 5.")] int? minRating = null,
        [Description("photo, video, 360 or live (a photo with its clip).")] string? kind = null,
        [Description("Only media without a time.")] bool withoutTime = false,
        [Description("Only media without a place.")] bool withoutPlace = false,
        [Description("morning (5–12), afternoon (12–17), evening (17–21) or night, local time.")] string? timeOfDay = null,
        [Description("Only positions known this way: measured, interpolated, inferred or manual.")] string? provenance = null,
        [Description("Near this latitude, with longitude and radius.")] double? lat = null,
        [Description("Near this longitude.")] double? lon = null,
        [Description("Radius in km around lat/lon (default 5).")] double radiusKm = 5,
        [Description("Skip this many (for paging).")] int offset = 0,
        [Description("At most this many (default 200, at most 2000).")] int limit = 200) => Run(() =>
    {
        IEnumerable<MediaItem> found = D.Library;
        var zones = Zones;
        LocalDate? Date(string? text) => text is { Length: > 0 } ? LocalDatePattern.Iso.Parse(text).GetValueOrThrow() : null;
        LocalDate? DayOf(MediaItem m) => m.Taken?.Instant is { } at ? zones.DateOf(at) : m.Taken?.Wall?.Date;
        if (Date(day) is { } one) found = found.Where(m => DayOf(m) == one);
        if (Date(from) is { } first) found = found.Where(m => DayOf(m) is { } d && d >= first);
        if (Date(to) is { } last) found = found.Where(m => DayOf(m) is { } d && d <= last);
        if (chapter is { Length: > 0 })
        {
            var chosen = Chapter(chapter).Media.Value.ToList();
            found = found.Where(m => chosen.Contains(m.Id)).OrderBy(m => chosen.IndexOf(m.Id));
        }
        if (text is { Length: > 0 }) found = found.Where(m => (m.Name + " " + m.Caption + " " + string.Join(" ", m.Tags)).Contains(text, StringComparison.OrdinalIgnoreCase));
        if (camera is { Length: > 0 }) found = found.Where(m => m.Camera == camera);
        if (unused) found = found.Where(m => D.UsedIn(m.Id).Count == 0);
        if (minRating is { } rating) found = found.Where(m => m.Rating >= rating);
        found = kind switch
        {
            null or "" => found,
            "photo" => found.Where(m => m.Kind == MediaKind.Photo),
            "video" => found.Where(m => m.Kind == MediaKind.Video),
            "360" => found.Where(m => m.Projection.Value == Projection.Equirectangular),
            "live" => found.Where(m => m.Motion is not null),
            _ => throw new ProjectToolException("argument.kind", "kind is photo, video, 360 or live."),
        };
        if (withoutTime) found = found.Where(m => m.Taken?.Instant is null);
        if (withoutPlace) found = found.Where(m => m.Position is null);
        if (timeOfDay is { Length: > 0 })
        {
            (int From, int To) hours = timeOfDay switch
            {
                "morning" => (5, 12),
                "afternoon" => (12, 17),
                "evening" => (17, 21),
                "night" => (21, 29),
                _ => throw new ProjectToolException("argument.time-of-day", "timeOfDay is morning, afternoon, evening or night."),
            };
            found = found.Where(m => (m.Taken?.Instant is { } at ? zones.Local(at).Hour : m.Taken?.Wall?.Hour) is { } h && (h >= hours.From && h < hours.To || h + 24 >= hours.From && h + 24 < hours.To));
        }
        if (provenance is { Length: > 0 }) found = found.Where(m => m.Position is { } p && p.Provenance.ToString().Equals(provenance, StringComparison.OrdinalIgnoreCase));
        if (lat is { } a && lon is { } b) found = found.Where(m => m.Position is { } p && Geodesy.DistanceKm(new GeoPoint(a, b), new GeoPoint(p.Latitude, p.Longitude)) <= radiusKm);
        var list = found.ToList();
        var skip = Math.Max(0, offset);
        var take = Math.Clamp(limit, 1, 2000);
        return new JsonObject
        {
            ["total"] = list.Count,
            ["offset"] = skip,
            ["next_offset"] = skip + take < list.Count ? skip + take : null,
            ["media"] = new JsonArray([.. list.Skip(skip).Take(take).Select(m => (JsonNode)MediaJson(m))]),
        };
    });

    [McpServerTool(Name = "view_media", Title = "Look at photos", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Shows library photos as pictures: one large, or up to 16 as a contact sheet with each tile labelled by its number and the start of its id. From the thumbnails on this computer; nothing is downloaded.")]
    public async Task<IEnumerable<ContentBlock>> ViewMedia([Description("Media ids, 1 to 16.")] string[] ids)
    {
        await gate.WaitAsync();
        try
        {
            if (ids.Length is 0 or > 16) throw new ProjectToolException("argument.ids", "Give 1 to 16 media ids.");
            var items = ids.Select(Media).ToList();
            var png = ContactSheet.Render(items, item => host.Cache.HasThumbnail(item.Hash, 1024) ? host.Cache.ThumbnailPath(item.Hash, 1024)
                : host.Cache.HasThumbnail(item.Hash, 256) ? host.Cache.ThumbnailPath(item.Hash, 256) : null);
            var legend = new JsonArray([.. items.Select((m, i) => (JsonNode)new JsonObject { ["tile"] = i + 1, ["id"] = m.Id.Value.ToString(), ["name"] = m.Name, ["caption"] = m.Caption })]);
            return [ImageContentBlock.FromBytes(png, "image/png"), new TextContentBlock { Text = new JsonObject { ["tiles"] = legend }.ToJsonString(Output) }];
        }
        finally
        {
            gate.Release();
        }
    }

    [McpServerTool(Name = "search_sources", Title = "Search the sources", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("What the project's sources have and the library does not, from the catalogue: by default suggested for the trip (its days, near its places). Scans folder sources first; server sources answer from what was last browsed in Jourfin.")]
    public Task<string> SearchSources(
        [Description("First day, yyyy-mm-dd.")] string? from = null,
        [Description("Last day, yyyy-mm-dd.")] string? to = null,
        [Description("Near this latitude.")] double? lat = null,
        [Description("Near this longitude.")] double? lon = null,
        [Description("Radius in km (default 25).")] double radiusKm = 25,
        [Description("Only this camera.")] string? camera = null,
        [Description("Only this source id.")] string? source = null,
        [Description("Use the trip's days and places (default true when there is a trip and no dates are given).")] bool? suggested = null,
        [Description("Only items with at least this many stars (a favourite counts as five).")] int? minRating = null,
        [Description("Order: best (stars, favourites, near the trip's places, bursts last; the default with suggested) or time.")] string? order = null,
        [Description("At most this many (default 200).")] int limit = 200) => Run(async () =>
    {
        var items = new List<CatalogItem>();
        foreach (var s in D.Sources.Where(x => x.Kind == SourceKind.Folder && x.Root is not null && Directory.Exists(x.Root) || x.Kind == SourceKind.Immich))
        {
            if (s.Kind == SourceKind.Folder) items.AddRange(await SourceCatalog.ScanAsync(s, host.ReaderFor(s), host.Catalog));
            else items.AddRange(host.Catalog.Catalog(s.Id.Value));
        }
        var trip = (suggested ?? (from is null && to is null)) && D.TripSnapshots.Count > 0;
        var filter = trip ? CatalogFilter.ForTrips(D) : new CatalogFilter(HideImported: true);
        if (from is { Length: > 0 }) filter = filter with { From = LocalDatePattern.Iso.Parse(from).GetValueOrThrow() };
        if (to is { Length: > 0 }) filter = filter with { To = LocalDatePattern.Iso.Parse(to).GetValueOrThrow() };
        if (lat is { } a && lon is { } b) filter = filter with { Places = [(new GeoPoint(a, b), radiusKm)] };
        if (camera is { Length: > 0 }) filter = filter with { Camera = camera };
        if (source is { Length: > 0 }) filter = filter with { Source = Guid(source, "source") };
        if (minRating is { } stars) filter = filter with { MinRating = Math.Clamp(stars, 0, 5) };
        var found = SourceCatalog.Filter(items, filter, D);
        var best = order is null ? trip : order == "best";
        var listed = best ? SourceCatalog.Rank(found, D) : [.. found.Select(i => (i, 0.0, (IReadOnlyList<string>)[]))];
        return new JsonObject
        {
            ["total"] = found.Count,
            ["order"] = best ? "best" : "time",
            ["items"] = new JsonArray([.. listed.Take(Math.Clamp(limit, 1, 2000)).Select(r => (JsonNode)new JsonObject
            {
                ["source"] = r.Item1.Source.ToString(), ["ref"] = r.Item1.Ref, ["name"] = r.Item1.Name, ["video"] = r.Item1.IsVideo,
                ["taken"] = r.Item1.Taken is { } t ? InstantPattern.ExtendedIso.Format(t) : r.Item1.Wall is { } w ? LocalDateTimePattern.ExtendedIso.Format(w) : null,
                ["lat"] = r.Item1.Latitude, ["lon"] = r.Item1.Longitude, ["camera"] = r.Item1.Camera, ["place"] = r.Item1.Place,
                ["rating"] = r.Item1.Rating, ["favorite"] = r.Item1.Favorite ? true : null,
                ["reasons"] = r.Item3.Count == 0 ? null : new JsonArray([.. r.Item3.Select(x => (JsonNode)x)]),
            })]),
        };
    });

    [McpServerTool(Name = "get_media", Title = "One media item", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("One library item in full: time, place, size, projection, clip, usage, and why Jourfin suggests it for its chapter.")]
    public Task<string> GetMedia([Description("The media id.")] string id) => Run(() => (JsonNode)MediaJson(Media(id), full: true));

    [McpServerTool(Name = "get_storyboard", Title = "Storyboard", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The chapters in order with their days, chosen photos (whether suggested or chosen by the person) and further candidates.")]
    public Task<string> GetStoryboard() => Run(() => new JsonObject
    {
        ["chapters"] = new JsonArray([.. D.Storyboard.Chapters.Select(c => (JsonNode)new JsonObject
        {
            ["id"] = c.Id.Value.ToString(),
            ["title"] = c.Title.Value,
            ["title_suggested"] = !c.Title.IsOverridden && c.Title.Suggestion is not null,
            ["days"] = new JsonArray([.. c.Span.Value.Days.Select(d => (JsonNode)d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))]),
            ["media"] = new JsonArray([.. c.Media.Value.Select(m => (JsonNode)m.Value.ToString())]),
            ["media_suggested"] = !c.Media.IsOverridden,
            ["candidates"] = new JsonArray([.. c.Candidates.Select(m => (JsonNode)m.Value.ToString())]),
            ["notes"] = c.Notes,
        })]),
        ["unsorted"] = ChapterPhotos.Unsorted(D).Count,
    });

    [McpServerTool(Name = "list_templates", Title = "Templates", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Templates by kind (page, theme, preset, map-style) with name, origin and, for pages, their aspects and parameters.")]
    public Task<string> ListTemplates([Description("Only this kind, such as page.")] string? kind = null) => Run(() =>
    {
        var catalog = host.Templates;
        var kinds = kind is { Length: > 0 } ? [kind] : new[] { "page", "theme", "preset", "map-style" };
        return new JsonObject
        {
            ["templates"] = new JsonArray([.. kinds.SelectMany(k => catalog.All(k)).Select(t =>
            {
                var o = new JsonObject { ["id"] = t.Id, ["kind"] = t.Kind, ["origin"] = t.Origin.ToString().ToLowerInvariant(), ["version"] = t.Version };
                if (t.Kind == "page" && catalog.Page(t.Id) is { } page)
                {
                    o["name"] = page.Name("en");
                    o["parameters"] = new JsonArray([.. page.Parameters.Keys.Select(p => (JsonNode)p)]);
                }
                if (t.Kind == "preset" && catalog.Preset(t.Id) is { } preset)
                {
                    o["name"] = preset.Name("en");
                    o["page_size"] = new JsonObject { ["width"] = preset.PageSize.Width, ["height"] = preset.PageSize.Height, ["unit"] = preset.Unit == PageUnit.Pixels ? "px" : "mm" };
                }
                return (JsonNode)o;
            })]),
        };
    });

    [McpServerTool(Name = "get_production", Title = "A production with its pages", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("A production (photo book, calendar, ...) with its pages and their elements as JSON, geometry in the production's unit.")]
    public Task<string> GetProduction([Description("The production id.")] string id) => Run(() =>
    {
        var p = Production(id);
        return new JsonObject
        {
            ["id"] = p.Id.Value.ToString(),
            ["kind"] = p.Kind.Value,
            ["title"] = p.Title,
            ["preset"] = p.Preset,
            ["unit"] = p.Unit == PageUnit.Pixels ? "px" : "mm",
            ["page_size"] = new JsonObject { ["width"] = p.PageSize.Width, ["height"] = p.PageSize.Height },
            ["bleed_mm"] = p.BleedMm,
            ["theme"] = p.Theme?.Value.ToString(),
            ["pages"] = new JsonArray([.. p.Pages.Select((page, i) => (JsonNode)PageJson(p, page, i + 1))]),
        };
    });

    [McpServerTool(Name = "render_preview", Title = "Look at a page", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("A PNG of a page as it will print, at a width in pixels (default 900), with the problems the render found. Use it after changing a layout.")]
    public async Task<IEnumerable<ContentBlock>> RenderPreview([Description("The page id.")] string page, [Description("Width in pixels, 200 to 2000.")] int width = 900)
    {
        await gate.WaitAsync();
        try
        {
            var (p, found) = PageOf(page);
            var catalog = host.Templates;
            var context = new PageRenderContext { Project = D, Production = p, Theme = catalog.ThemeFor(D, p), Templates = catalog, Images = host.Exports.Pictures, Tracks = host.Built };
            var (bitmap, problems) = PageRenderer.Render(context, found, Math.Clamp(width, 200, 2000));
            using (bitmap)
            using (var image = SKImage.FromBitmap(bitmap))
            using (var png = image.Encode(SKEncodedImageFormat.Png, 100))
            {
                var note = new JsonObject
                {
                    ["page"] = p.Pages.ToList().FindIndex(x => x.Id == found.Id) + 1,
                    ["problems"] = new JsonArray([.. problems.Select(x => (JsonNode)new JsonObject { ["code"] = x.Code, ["element"] = x.Element?.ToString(), ["detail"] = x.Detail })]),
                };
                return [ImageContentBlock.FromBytes(png.ToArray(), "image/png"), new TextContentBlock { Text = note.ToJsonString(Output) }];
            }
        }
        finally
        {
            gate.Release();
        }
    }

    [McpServerTool(Name = "list_outputs", Title = "Output formats", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The output formats this Jourfin can export, the production kinds they take and their capabilities.")]
    public Task<string> ListOutputs() => Run(() => new JsonObject
    {
        ["outputs"] = new JsonArray([.. host.Exports.Registry.All.Select(f => (JsonNode)new JsonObject
        {
            ["id"] = f.Id, ["kinds"] = new JsonArray([.. f.Kinds.Select(k => (JsonNode)k.Value)]), ["capabilities"] = f.Capabilities.ToString(),
        })]),
    });

    [McpServerTool(Name = "prepare_export", Title = "Check an export", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The problems an export of a production would show (resolution, fonts, safe area, missing originals), without writing anything.")]
    public Task<string> PrepareExport([Description("The production id.")] string production, [Description("Screen version instead of print.")] bool screen = false) => Run(() =>
    {
        var p = Production(production);
        var found = host.Exports.Prepare(p.Id, new OutputOptions { Screen = screen });
        return new JsonObject { ["diagnostics"] = Diagnostics(found), ["can_export"] = found.All(d => d.Severity != Severity.Error) };
    });

    private static JsonArray Diagnostics(IEnumerable<Diagnostic> found) =>
        [.. found.Select(d => (JsonNode)new JsonObject { ["code"] = d.Code, ["severity"] = d.Severity.ToString().ToLowerInvariant(), ["subject"] = d.Subject?.ToString(), ["message"] = Message(d) })];

    [McpServerTool(Name = "validate", Title = "Problems in the project", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Problems in the whole project: references, clocks, positions, tracks.")]
    public Task<string> Validate() => Run(() => new JsonObject { ["diagnostics"] = Diagnostics(Jourfin.Format.Semantics.Check(D, new HashSet<ContentHash>()).Where(d => d.Code != "asset.missing")) });

    // ---- writing ----

    [McpServerTool(Name = "set_caption", Title = "Caption and alt text", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Sets a media item's caption and/or alt text; an empty string removes it.")]
    public Task<string> SetCaption([Description("The media id.")] string id, [Description("The caption.")] string? caption = null, [Description("The alt text, for screen readers.")] string? alt = null) =>
        Run(async () => { await Do(new UpdateMedia(Media(id).Id, Caption: caption, Alt: alt)); return MediaJson(Media(id)); });

    [McpServerTool(Name = "set_rating", Title = "Rating", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Sets a media item's rating, 0 to 5.")]
    public Task<string> SetRating([Description("The media id.")] string id, [Description("0 to 5.")] int rating) =>
        Run(async () => { await Do(new UpdateMedia(Media(id).Id, Rating: rating)); return MediaJson(Media(id)); });

    [McpServerTool(Name = "tag_media", Title = "Tags", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Adds and removes tags on media items.")]
    public Task<string> TagMedia([Description("Media ids.")] string[] ids, [Description("Tags to add.")] string[]? add = null, [Description("Tags to remove.")] string[]? remove = null) => Run(async () =>
    {
        host.BeginChanges("Command.UpdateMedia");
        try
        {
            foreach (var id in ids)
            {
                var m = Media(id);
                var tags = m.Tags.Concat(add ?? []).Where(t => !(remove ?? []).Contains(t)).ToValueList();
                await Do(new UpdateMedia(m.Id, Tags: tags));
            }
        }
        finally
        {
            await host.EndChangesAsync();
        }
        return new JsonObject { ["media"] = new JsonArray([.. ids.Select(i => (JsonNode)MediaJson(Media(i)))]) };
    });

    [McpServerTool(Name = "place_media", Title = "Place media by hand", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Gives media a position by hand (provenance manual), which every rebuild keeps.")]
    public Task<string> PlaceMedia([Description("Media ids.")] string[] ids, [Description("Latitude.")] double lat, [Description("Longitude.")] double lon) =>
        Run(async () => { await Do(new Core.Commands.PlaceMedia([.. ids.Select(i => Media(i).Id)], new GeoPosition(lat, lon))); return new JsonObject { ["placed"] = ids.Length }; });

    [McpServerTool(Name = "clear_placement", Title = "Back to the derived position", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Takes a hand-set position back to the one Jourfin derives from GPS, tracks and the trip.")]
    public Task<string> ClearPlacement([Description("Media ids.")] string[] ids) =>
        Run(async () => { await Do(new Core.Commands.ClearPlacement([.. ids.Select(i => Media(i).Id)])); return new JsonObject { ["cleared"] = ids.Length }; });

    [McpServerTool(Name = "calibrate_camera", Title = "Set a camera's clock", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Sets a camera's clock: an offset such as +09:00 in a zone, or an anchor photo taken at a known local time (yyyy-mm-ddThh:mm:ss in the zone of that day).")]
    public Task<string> CalibrateCamera(
        [Description("The camera, as get_project lists it.")] string camera,
        [Description("Offset of the camera's clock from UTC, such as +09:00.")] string? offset = null,
        [Description("The zone the offset was meant for, such as Asia/Tokyo.")] string? zone = null,
        [Description("An anchor photo's id.")] string? photo = null,
        [Description("The anchor's real local time.")] string? at = null) => Run(async () =>
    {
        var clock = D.Clocks.FirstOrDefault(c => c.Camera == camera)?.Id ?? Id<ClockOffset>.New();
        if (photo is { Length: > 0 } && at is { Length: > 0 })
        {
            var local = LocalDateTimePattern.ExtendedIso.Parse(at).GetValueOrThrow();
            var instant = local.InZoneLeniently(Zones.ZoneOf(local.Date)).ToInstant();
            await Do(new AnchorPhoto(Media(photo).Id, clock, instant));
        }
        else
        {
            var parsed = offset is { Length: > 0 } ? OffsetPattern.GeneralInvariant.Parse(offset).GetValueOrThrow().ToTimeSpan() : (TimeSpan?)null;
            await Do(new SetCameraOffset(camera, clock, parsed is { } span ? Duration.FromTimeSpan(span) : null, zone));
        }
        return new JsonObject { ["camera"] = camera, ["clock"] = clock.Value.ToString() };
    });

    [McpServerTool(Name = "create_chapter", Title = "New chapter", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Adds a chapter with a title, optional days and photos, before another chapter or at the end.")]
    public Task<string> CreateChapter([Description("The title.")] string title, [Description("Days, yyyy-mm-dd.")] string[]? days = null, [Description("Media ids, in order.")] string[]? media = null, [Description("Put it before this chapter id.")] string? before = null) => Run(async () =>
    {
        var chapter = new Chapter
        {
            Id = Id<Chapter>.New(),
            Title = Suggested<string>.Manual(title, CommandOrigin.Assistant),
            Span = days is { Length: > 0 } ? Suggested<ChapterSpan>.Manual(new ChapterSpan([.. days.Select(d => LocalDatePattern.Iso.Parse(d).GetValueOrThrow())]), CommandOrigin.Assistant) : new(ChapterSpan.None),
            Media = Suggested<ValueList<Id<MediaItem>>>.Manual([.. (media ?? []).Select(m => Media(m).Id)], CommandOrigin.Assistant),
        };
        await Do(new AddChapter(chapter, before is { Length: > 0 } ? Chapter(before).Id : null));
        return new JsonObject { ["id"] = chapter.Id.Value.ToString() };
    });

    [McpServerTool(Name = "update_chapter", Title = "Change a chapter", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Renames a chapter, moves it before another chapter, or splits it at a photo position into a new chapter with a title.")]
    public Task<string> UpdateChapter([Description("The chapter id.")] string id, [Description("A new title.")] string? title = null, [Description("Move it before this chapter id; 'end' for the end.")] string? before = null,
        [Description("Split before the photo at this position (0-based).")] int? splitAt = null, [Description("The title of the new chapter when splitting.")] string? splitTitle = null) => Run(async () =>
    {
        var chapter = Chapter(id);
        host.BeginChanges("Command.RenameChapter");
        try
        {
            if (title is { Length: > 0 }) await Do(new RenameChapter(chapter.Id, title));
            if (before is { Length: > 0 }) await Do(new MoveChapter(chapter.Id, before == "end" ? null : Chapter(before).Id));
            if (splitAt is { } at) await Do(new SplitChapter(chapter.Id, at, Id<Chapter>.New(), splitTitle ?? chapter.Title.Value, ChapterPhotos.DaysFrom(D, Chapter(id), at)));
        }
        finally
        {
            await host.EndChangesAsync();
        }
        return new JsonObject { ["chapters"] = new JsonArray([.. D.Storyboard.Chapters.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id.Value.ToString(), ["title"] = c.Title.Value })]) };
    });

    [McpServerTool(Name = "merge_chapters", Title = "Merge chapters", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Merges a chapter into another: its photos follow, its days join, and it goes.")]
    public Task<string> MergeChapters([Description("The chapter that stays.")] string into, [Description("The chapter merged into it.")] string other) =>
        Run(async () => { await Do(new Core.Commands.MergeChapters(Chapter(into).Id, Chapter(other).Id)); return new JsonObject { ["id"] = into }; });

    [McpServerTool(Name = "choose_media", Title = "Choose a chapter's photos", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Sets a chapter's photos in order. From then on they are chosen, and rebuilding suggestions keeps them.")]
    public Task<string> ChooseMedia([Description("The chapter id.")] string chapter, [Description("Media ids in order.")] string[] media) =>
        Run(async () => { await Do(new SetChapterMedia(Chapter(chapter).Id, [.. media.Select(m => Media(m).Id)])); return new JsonObject { ["chapter"] = chapter, ["media"] = media.Length }; });

    [McpServerTool(Name = "build_draft", Title = "Build a first draft", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Suggests photos for chapters that have none chosen, then lays out a photo book from the storyboard: a cover, an opener and photo pages per chapter, the trip summary. A later call rebuilds pages nobody edited.")]
    public Task<string> BuildDraft([Description("The photo book to build into; a new one when omitted.")] string? production = null, [Description("Photos per photo page, 1 to 4.")] int photosPerPage = 3,
        [Description("The preset of a new book, such as jourfin.presets.a4-landscape.")] string? preset = null) => Run(async () =>
    {
        host.BeginChanges("Command.BuildDraft");
        Id<Production> built;
        try
        {
            foreach (var command in ChapterPhotos.Rebuild(D, _ => null, new SuggestionOptions())) await Do(command);
            var (commands, id) = FirstDraft.Build(host.Templates, D, production is { Length: > 0 } ? Production(production).Id : null, D.Title,
                new DraftOptions(preset ?? "jourfin.presets.a4-landscape", photosPerPage), host.Built);
            foreach (var command in commands) await Do(command);
            built = id;
        }
        finally
        {
            await host.EndChangesAsync();
        }
        var p = D.Productions.First(x => x.Id == built);
        return new JsonObject { ["production"] = built.Value.ToString(), ["pages"] = new JsonArray([.. p.Pages.Select((page, i) => (JsonNode)new JsonObject { ["id"] = page.Id.Value.ToString(), ["number"] = i + 1, ["template"] = page.Template, ["edited"] = page.Edited })]) };
    });

    [McpServerTool(Name = "create_production", Title = "New production", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Adds a production: photobook or calendar, with a title and a preset.")]
    public Task<string> CreateProduction([Description("photobook or calendar.")] string kind, [Description("The title.")] string title, [Description("A preset id, such as jourfin.presets.a4-landscape.")] string? preset = null) => Run(async () =>
    {
        var presetId = preset ?? (kind == "calendar" ? "jourfin.presets.a3-portrait" : "jourfin.presets.a4-landscape");
        var found = host.Templates.Preset(presetId) ?? throw new ProjectToolException("template.not-found", "No preset " + presetId);
        var p = new Production
        {
            Id = Id<Production>.New(),
            Kind = kind == "calendar" ? ProductionKind.Calendar : ProductionKind.PhotoBook,
            Title = title,
            Preset = presetId,
            Unit = found.Unit,
            PageSize = found.PageSize,
            BleedMm = found.BleedMm,
        };
        await Do(new AddProduction(p));
        return new JsonObject { ["id"] = p.Id.Value.ToString() };
    });

    [McpServerTool(Name = "update_production", Title = "Change a production", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Changes a production's title, preset (with its page size and bleed) or theme; the pages stay.")]
    public Task<string> UpdateProduction([Description("The production id.")] string id, [Description("A new title.")] string? title = null, [Description("A preset id.")] string? preset = null, [Description("A theme id from the project.")] string? theme = null) => Run(async () =>
    {
        var p = Production(id);
        if (title is { Length: > 0 }) p = p with { Title = title };
        if (preset is { Length: > 0 })
        {
            var found = host.Templates.Preset(preset) ?? throw new ProjectToolException("template.not-found", "No preset " + preset);
            p = p with { Preset = preset, Unit = found.Unit, PageSize = found.PageSize, BleedMm = found.BleedMm };
        }
        if (theme is { Length: > 0 }) p = p with { Theme = new Id<Core.Model.Theme>(Guid(theme, "theme")) };
        await Do(new Core.Commands.UpdateProduction(p));
        return new JsonObject { ["id"] = id };
    });

    [McpServerTool(Name = "add_page", Title = "Add a page", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Adds a page from a page template, filled with the given photos (or the chapter's photos not yet on a page), after a page or at the end.")]
    public Task<string> AddPage([Description("The production id.")] string production, [Description("A page template id, such as jourfin.pages.photos.")] string template,
        [Description("Media ids to fill it with.")] string[]? media = null, [Description("The chapter it belongs to.")] string? chapter = null, [Description("Put it after this page id.")] string? after = null) => Run(async () =>
    {
        var p = Production(production);
        var page = new Page { Id = Id<Page>.New(), Chapter = chapter is { Length: > 0 } ? Chapter(chapter).Id : null, Template = template };
        var index = after is { Length: > 0 } ? p.Pages.ToList().FindIndex(x => x.Id == PageOf(after).Page.Id) : p.Pages.Count - 1;
        var before = index + 1 < p.Pages.Count ? p.Pages[index + 1].Id : (Id<Page>?)null;
        var shown = p.Pages.SelectMany(x => x.Elements.OfType<MediaElement>()).Select(e => e.Media).ToHashSet();
        var photos = media is { Length: > 0 } ? [.. media.Select(Media)] : page.Chapter is { } c ? Chapter(c.Value.ToString()).Media.Value.Where(m => !shown.Contains(m)).Select(m => D.Library.First(x => x.Id == m)).ToList() : new List<MediaItem>();
        var placed = new AddPage(p.Id, page, before).Apply(D).Document;
        var built = PageLayouts.Build(host.Templates, placed, placed.Productions.First(x => x.Id == p.Id), page, template, photos, host.Built) ?? throw new ProjectToolException("template.not-found", "No page template " + template);
        await Do(new AddPage(p.Id, built.Page with { Template = template }, before));
        return PageJson(Production(production), PageOf(page.Id.Value.ToString()).Page, index + 2);
    });

    [McpServerTool(Name = "remove_page", Title = "Remove a page", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Removes a page; its photos stay in the library.")]
    public Task<string> RemovePage([Description("The page id.")] string page) => Run(async () => { await Do(new Core.Commands.RemovePage(PageOf(page).Page.Id)); return new JsonObject { ["removed"] = page }; });

    [McpServerTool(Name = "move_page", Title = "Move a page", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Moves a page before another page, or to the end.")]
    public Task<string> MovePage([Description("The page id.")] string page, [Description("The page id to put it before; omit for the end.")] string? before = null) =>
        Run(async () => { await Do(new Core.Commands.MovePage(PageOf(page).Page.Id, before is { Length: > 0 } ? PageOf(before).Page.Id : null)); return new JsonObject { ["moved"] = page }; });

    [McpServerTool(Name = "apply_template", Title = "Lay out a page with a template", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Lays out a page again with a page template, keeping its photos; elements the person moved stay unless reset is true.")]
    public Task<string> ApplyTemplate([Description("The page id.")] string page, [Description("A page template id.")] string template, [Description("Put every element back where the template puts it.")] bool reset = false) => Run(async () =>
    {
        var (p, found) = PageOf(page);
        var photos = found.Elements.OfType<MediaElement>().Select(e => e.Media).OfType<Id<MediaItem>>().Select(id => D.Library.First(m => m.Id == id)).ToList();
        var basis = reset ? found with { Edited = false } : found;
        var built = PageLayouts.Build(host.Templates, D, p, basis, template, photos, host.Built) ?? throw new ProjectToolException("template.not-found", "No page template " + template);
        await Do(new ReplacePage(built.Page with { Template = template, Edited = !reset && found.Edited }));
        var now = PageOf(page);
        return PageJson(now.Production, now.Page, now.Production.Pages.ToList().FindIndex(x => x.Id == now.Page.Id) + 1);
    });

    [McpServerTool(Name = "add_element", Title = "Add an element", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Adds an element to a page from JSON as get_production shows it (type photo, text, shape, map, elevation_profile; frame in the production's unit). A new id is given.")]
    public Task<string> AddElement([Description("The page id.")] string page, [Description("The element as JSON.")] JsonElement element) => Run(async () =>
    {
        var node = JsonNode.Parse(element.GetRawText())!.AsObject();
        node["id"] = System.Guid.CreateVersion7().ToString();
        var parsed = Parse(node);
        await Do(new Core.Commands.AddElement(PageOf(page).Page.Id, parsed));
        return ElementJson(parsed);
    });

    [McpServerTool(Name = "update_element", Title = "Change an element", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Changes an element with a JSON merge patch on its JSON from get_production, such as {\"frame\":{\"x\":20}} or {\"text\":\"Kyoto\"}. The page then counts as edited.")]
    public Task<string> UpdateElement([Description("The element id.")] string id, [Description("A JSON merge patch.")] JsonElement patch) => Run(async () =>
    {
        var g = Guid(id, "element");
        var current = D.Productions.SelectMany(p => p.Pages).SelectMany(p => p.Elements).FirstOrDefault(e => e.Id.Value == g) ?? throw new ProjectToolException(DiagnosticCodes.NotFound, "No element " + id);
        var node = ElementJson(current).AsObject();
        Merge(node, JsonNode.Parse(patch.GetRawText()));
        node["id"] = current.Id.Value.ToString();
        var changed = Parse(node);
        await Do(new ReplaceElement(changed));
        return ElementJson(changed);
    });

    [McpServerTool(Name = "remove_element", Title = "Remove an element", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Removes an element from its page; a photo stays in the library.")]
    public Task<string> RemoveElement([Description("The element id.")] string id) =>
        Run(async () => { await Do(new Core.Commands.RemoveElement(new Id<Element>(Guid(id, "element")))); return new JsonObject { ["removed"] = id }; });

    private static Element Parse(JsonObject node)
    {
        try
        {
            return JsonSerializer.Deserialize<Element>(node.ToJsonString(), CoreJson.Options) ?? throw new ProjectToolException("argument.element", "No element in the JSON.");
        }
        catch (JsonException e)
        {
            throw new ProjectToolException("argument.element", "The element JSON is not valid: " + e.Message);
        }
    }

    /// <summary>RFC 7396: objects merge, null removes, anything else replaces.</summary>
    private static void Merge(JsonObject target, JsonNode? patch)
    {
        if (patch is not JsonObject p) return;
        foreach (var (key, value) in p.ToList())
        {
            if (value is null) target.Remove(key);
            else if (value is JsonObject o && target[key] is JsonObject t) Merge(t, o);
            else target[key] = value.DeepClone();
        }
    }

    [McpServerTool(Name = "import_media", Title = "Import from the sources", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Imports items search_sources returned into the library (from a server, their originals are downloaded).")]
    public Task<string> ImportMedia([Description("The source id.")] string source, [Description("The items' refs from search_sources.")] string[] refs) => Run(async () =>
    {
        if (readOnly) throw new ProjectToolException("server.read-only", "This server is read-only.");
        var s = D.Sources.FirstOrDefault(x => x.Id.Value == Guid(source, "source")) ?? throw new ProjectToolException(DiagnosticCodes.NotFound, "No source " + source);
        var known = host.Catalog.Catalog(s.Id.Value).ToDictionary(i => i.Ref, StringComparer.Ordinal);
        var items = refs.Select(r => known.GetValueOrDefault(r) ?? throw new ProjectToolException(DiagnosticCodes.NotFound, "Not in the catalogue: " + r)).ToList();
        var result = await host.OnWorkspaceAsync(async w =>
        {
            var import = new MediaImport(w, host.Cache, host.Decoder);
            return host.ReaderFor(s) is IServerSource server
                ? await ServerImport.ImportAsync(import, server, s, items, host.Cache.Downloads)
                : await import.ImportAsync([.. items.Select(i => Path.Combine(s.Root!, i.Ref))], s.Id);
        });
        return new JsonObject { ["added"] = result.Added, ["duplicates"] = result.Duplicates, ["failed"] = new JsonArray([.. result.Failed.Select(f => (JsonNode)(f.Path + ": " + f.Reason))]) };
    });

    [McpServerTool(Name = "remove_media", Title = "Remove from the library", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Removes items from the library; refused for an item a page shows, naming the pages. The files stay where they are.")]
    public Task<string> RemoveMedia([Description("Media ids.")] string[] ids) => Run(async () =>
    {
        foreach (var id in ids) await Do(new Core.Commands.RemoveMedia(Media(id).Id));
        return new JsonObject { ["removed"] = ids.Length };
    });

    [McpServerTool(Name = "import_folder", Title = "Add a folder", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Adds a folder this computer can read as a source and catalogues it; nothing is imported until import_media.")]
    public Task<string> ImportFolder([Description("The folder's full path.")] string path) => Run(async () =>
    {
        if (!Directory.Exists(path)) throw new ProjectToolException("path.missing", "No folder " + path);
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Folder, Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), Root = Path.GetFullPath(path) };
        await Do(new AddSource(source));
        var items = await SourceCatalog.ScanAsync(source, host.ReaderFor(source), host.Catalog);
        return new JsonObject { ["source"] = source.Id.Value.ToString(), ["items"] = items.Count };
    });

    [McpServerTool(Name = "import_tracks", Title = "Add recordings", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Imports GPX, FIT, TCX, KML, GeoJSON, Dawarich or OwnTracks files as recordings; tracks are suggested from them.")]
    public Task<string> ImportTracks([Description("Full paths of the files.")] string[] paths) => Run(async () =>
    {
        if (readOnly) throw new ProjectToolException("server.read-only", "This server is read-only.");
        var missing = paths.FirstOrDefault(p => !File.Exists(p));
        if (missing is not null) throw new ProjectToolException("path.missing", "No file " + missing);
        var result = await host.OnWorkspaceAsync(w => new Jourfin.Application.Recordings.RecordingImport(w).ImportAsync(paths));
        return new JsonObject { ["recordings"] = D.Recordings.Count, ["tracks"] = D.Tracks.Count, ["result"] = result.ToString() };
    });

    [McpServerTool(Name = "export", Title = "Export a production", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Exports a production to a file path, such as a photo book PDF; errors from prepare_export stop it. Returns the diagnostics and the files written.")]
    public Task<string> Export([Description("The production id.")] string production, [Description("The PDF's full path.")] string path, [Description("Screen version.")] bool screen = false, [Description("Crop marks.")] bool cropMarks = false) => Run(async () =>
    {
        var p = Production(production);
        var outcome = await host.Exports.ExportAsync(p.Id, new OutputOptions { Screen = screen, CropMarks = cropMarks }, path);
        return new JsonObject { ["files"] = new JsonArray([.. (outcome.Value ?? []).Select(f => (JsonNode)f)]), ["diagnostics"] = Diagnostics(outcome.Diagnostics), ["exported"] = outcome.Value is not null };
    });

    [McpServerTool(Name = "save", Title = "Save", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Saves the project. Save only when the person asks; headless, every change is saved already.")]
    public Task<string> Save() => Run(async () => { await host.SaveAsync(); return new JsonObject { ["saved"] = true }; });

    [McpServerTool(Name = "begin_changes", Title = "Begin one step", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Groups the following changes into one undo step until end_changes.")]
    public Task<string> BeginChanges() => Run(() => { host.BeginChanges("Command.AssistantChanges"); return new JsonObject { ["grouping"] = true }; });

    [McpServerTool(Name = "end_changes", Title = "End the step", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Ends the step begin_changes started; headless, the project is saved.")]
    public Task<string> EndChanges() => Run(async () => { await host.EndChangesAsync(); return new JsonObject { ["grouping"] = false }; });
}
