using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using Jourfin.Rendering.Pages;
using Jourfin.Templates;
using Jourfin.Tests.Geo;
using NodaTime;
using SkiaSharp;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.RenderTests;

/// <summary>
/// Reference renders of pages (T02): every built-in template with and without a trip, every element kind, the problems a
/// render reports, and that the same page renders the same pixels and the same layout at every size.
/// </summary>
public sealed class PageRenderTests
{
    /// <summary>Painted pictures for the sample media: a sky, hills and a sun in flat colours, never photographs.</summary>
    private sealed class PaintedImages : IMediaImages
    {
        public Func<MediaItem, bool> Missing { get; init; } = _ => false;

        public SKImage? Image(MediaItem item, int longestSide, Duration? still = null)
        {
            if (Missing(item)) return null;
            var landscape = item.Width >= item.Height;
            var (w, h) = landscape ? (480, 320) : (320, 480);
            var n = Math.Abs(item.Id.Value.GetHashCode()) % 6;
            using var surface = SKSurface.Create(new SKImageInfo(w, h));
            var c = surface.Canvas;
            SKColor[] skies = [new(0x9E, 0xC9, 0xE2), new(0xF2, 0xC1, 0x9E), new(0xB8, 0xD8, 0xC8), new(0xD6, 0xC6, 0xE8), new(0xA9, 0xC8, 0xD3), new(0xF0, 0xD9, 0x9C)];
            c.Clear(skies[n]);
            using var sun = new SKPaint { Color = new SKColor(0xFF, 0xF4, 0xD6), IsAntialias = true };
            c.DrawCircle(w * (0.25f + 0.1f * n), h * 0.3f, h * 0.1f, sun);
            using var far = new SKPaint { Color = new SKColor(0x6F, 0x8F, 0x7A), IsAntialias = true };
            using var near = new SKPaint { Color = new SKColor(0x3F, 0x6B, 0x55), IsAntialias = true };
            using var hills = new SKPath();
            hills.MoveTo(0, h * 0.7f);
            hills.QuadTo(w * 0.3f, h * (0.45f + 0.03f * n), w * 0.6f, h * 0.65f);
            hills.QuadTo(w * 0.85f, h * 0.55f, w, h * 0.62f);
            hills.LineTo(w, h);
            hills.LineTo(0, h);
            hills.Close();
            c.DrawPath(hills, far);
            c.DrawRect(0, h * 0.82f, w, h * 0.18f, near);
            // A stripe on the left, so orientation, mirroring and crops show.
            using var stripe = new SKPaint { Color = SKColors.White };
            c.DrawRect(0, 0, w * 0.06f, h, stripe);
            return surface.Snapshot();
        }
    }

    private static readonly TripPlace Frankfurt = new(new Guid("0195f36c-4d2c-7000-8000-000000020001"), "Frankfurt Airport", null, 50.0379, 8.5622, "Europe/Berlin");
    private static readonly TripPlace Haneda = new(new Guid("0195f36c-4d2c-7000-8000-000000020002"), "Haneda Airport", "羽田空港", 35.5494, 139.7798, "Asia/Tokyo");
    private static readonly TripPlace Kegon = new(new Guid("0195f36c-4d2c-7000-8000-000000020003"), "Kegon Falls", "華厳滝", 36.7383, 139.5014, "Asia/Tokyo");
    private static readonly TripPlace Chuzenji = new(new Guid("0195f36c-4d2c-7000-8000-000000020005"), "Chuzenji Onsen", "中禅寺温泉", 36.7448, 139.4931, "Asia/Tokyo");

    /// <summary>The sample trip with the Nikko day: the hike to Kegon Falls with its lunch, four photos along it, the flight there.</summary>
    private static Project Nikko(bool withTrip = true)
    {
        var japan = Japan();
        var (points, _) = RecordingSamples.Kegon();
        var recording = new Recording
        {
            Id = IdOf<Recording>(0x2100),
            Name = "Kegon Falls",
            SourceName = "kegon.gpx",
            SourceFormat = "gpx",
            Original = ContentHash.Sha256(new string('7', 64)),
            Segments = [new RecordingSegment(points.ToValueList())],
        };
        var chapter = new Chapter
        {
            Id = IdOf<Chapter>(0x2101),
            Title = Suggested<string>.Manual("Nikko"),
            Span = new Suggested<ChapterSpan>(new ChapterSpan([new LocalDate(2027, 4, 5)])),
            Trip = withTrip ? IdOf<TripLink>(4) : null,
        };
        var photos = new[] { 30, 95, 200, 250 }.Select((minutes, i) =>
        {
            var p = points[minutes * 2];
            return Photo(0x2110 + i, japan.Sources[0].Id, $"DSC0{i + 1}.JPG", i == 0 ? "On the way up" : null) with
            {
                Width = i == 2 ? 4000 : 6000,
                Height = i == 2 ? 6000 : 4000,
                Taken = new CaptureTime(null, null, p.Time, TimeConfidence.Exact, TimeBasis.Utc),
                Position = new TimelinePosition(p.Latitude, p.Longitude, null, Provenance.Measured, 10),
            };
        }).ToList();
        chapter = chapter with { Media = new([.. photos.Select(p => p.Id)]) };
        var track = new Track
        {
            Id = IdOf<Track>(0x2102),
            Name = "To Kegon Falls",
            Kind = "hike",
            Chapter = chapter.Id,
            Parts = [new RecordingPart { Id = IdOf<Track>(0x2103).Value, Recording = recording.Id }],
            Filters = TrackFilters.Default with { Decisions = [new PauseDecision(Instant.FromUtc(2027, 4, 5, 3, 20), PauseAction.Trim)] },
        };
        var snapshot = new TripSnapshot
        {
            Id = IdOf<TripLink>(4),
            Title = "Spring in Japan",
            Start = new LocalDate(2027, 4, 1),
            End = new LocalDate(2027, 4, 9),
            Zone = "Asia/Tokyo",
            People = [new TripPerson(Guid.Empty, "Alex"), new TripPerson(new Guid("0195f36c-4d2c-7000-8000-000000020009"), "Sam")],
            Places = [Frankfurt, Haneda, Kegon, Chuzenji],
            Legs = [new TripLeg(new Guid("0195f36c-4d2c-7000-8000-000000020004"), "flight", Frankfurt.Id, Haneda.Id, Instant.FromUtc(2027, 4, 1, 11, 30), Instant.FromUtc(2027, 4, 2, 1, 30))],
        };
        return japan with
        {
            Library = [.. japan.Library, .. photos],
            Recordings = [recording],
            Tracks = [track],
            TripSnapshots = withTrip ? [snapshot] : [],
            Trips = withTrip ? japan.Trips : [],
            Storyboard = new Storyboard([.. japan.Storyboard.Chapters.Select(c => withTrip ? c : c with { Trip = null }), chapter]),
        };
    }

    private static readonly Dictionary<string, BuiltTrack> Built = [];

    private static PageRenderContext Context(Project project, Production production, string theme = "jourfin.themes.calm", IMediaImages? images = null, Jourfin.Rendering.Maps.IVectorTileSource? tiles = null) => new()
    {
        VectorTiles = tiles,
        Project = project,
        Production = production,
        Theme = TemplateCatalog.BuiltIn.Theme(theme)!,
        Templates = TemplateCatalog.BuiltIn,
        Images = images ?? new PaintedImages(),
        Tracks = t => Built.TryGetValue(TrackBuilder.Key(t, project), out var b) ? b : Built[TrackBuilder.Key(t, project)] = TrackBuilder.Instance.Build(t, project),
    };

    private static Production Book(Size size) => new()
    {
        Id = IdOf<Production>(0x2200),
        Kind = ProductionKind.PhotoBook,
        Title = "Spring in Japan",
        Unit = PageUnit.Millimetres,
        PageSize = size,
        BleedMm = 3,
        Preset = "jourfin.presets.a4-landscape",
    };

    private static Page Build(Project project, Production production, string template, IReadOnlyList<MediaItem> photos)
    {
        var t = TemplateCatalog.BuiltIn.Page(template)!;
        // The cover and the summary show the whole trip; the other pages belong to the Nikko chapter.
        var whole = template is "jourfin.pages.cover" or "jourfin.pages.trip-summary";
        var page = new Page { Id = IdOf<Page>(0x2300), Chapter = whole ? null : IdOf<Chapter>(0x2101) };
        var c = project.Storyboard.Chapters.FirstOrDefault(x => x.Id == page.Chapter);
        var extra = new Dictionary<string, object?> { ["stats.distance_total_km"] = 23.3, ["chapter.distance_km"] = 23.3 };
        var scope = Bindings.For(project, production, c, 1, 1, null, extra);
        var built = PageBuilder.Build(t, project, page, new PageGeometry(production.PageSize, production.Unit, 3, PageSide.Single), scope, TemplateCatalog.BuiltIn.Theme("jourfin.themes.calm"), photos);
        Assert.Empty(built.Problems);
        return built.Page;
    }

    public static TheoryData<string, bool> Templates => new()
    {
        { "jourfin.pages.cover", true }, { "jourfin.pages.cover", false },
        { "jourfin.pages.chapter-opener", true }, { "jourfin.pages.chapter-opener", false },
        { "jourfin.pages.photos", true },
        { "jourfin.pages.text", true },
        { "jourfin.pages.trip-summary", true }, { "jourfin.pages.trip-summary", false },
    };

    [Theory]
    [MemberData(nameof(Templates))]
    public void EveryBuiltInTemplateRendersAsItsReference(string template, bool withTrip)
    {
        var project = Nikko(withTrip);
        var production = Book(new Size(297, 210));
        var photos = project.Library.Skip(project.Library.Count - 4).ToList();
        var counts = template == "jourfin.pages.photos" ? new[] { 1, 2, 3, 4 } : [4];
        foreach (var count in counts)
        {
            var page = Build(project, production, template, photos.Take(count).ToList());
            if (template == "jourfin.pages.text")
            {
                page = page with
                {
                    Elements = [.. page.Elements.Select(e => e is TextElement { Slot: "heading" } h ? h with { ResolvedText = "Nikko in the rain", Text = "Nikko in the rain" }
                        : e is TextElement { Slot: "body" } b ? b with { ResolvedText = "We took the bus up the winding road to Kegon Falls. Größer als gedacht, and loud.\nLunch by the water, then the long walk down.", Text = "x" } : e)],
                };
            }
            var (bitmap, problems) = PageRenderer.Render(Context(project, production with { Pages = [page] }), page, 594);
            using (bitmap)
            {
                Assert.Empty(problems);
                var name = template.Split('.')[^1] + (counts.Length > 1 ? $"-{count}" : "") + (withTrip ? "" : "-no-trip");
                RenderSupport.Matches(bitmap, $"pages/{name}");
            }
        }
    }

    [Fact]
    public void EachElementKindRendersAsItsReference()
    {
        var project = Nikko();
        var photo = project.Library[^1];
        var production = Book(new Size(210, 210));
        Element[] elements =
        [
            new PhotoElement { Id = IdOf<Element>(0x2401), Frame = new Rect(10, 10, 60, 40), Media = photo.Id },
            new PhotoElement { Id = IdOf<Element>(0x2402), Frame = new Rect(75, 10, 60, 40), Media = photo.Id, Crop = new Rect(0.5, 0.2, 0.5, 0.5), Transform = new PhotoTransform(8, true, 1.1, null), Mask = "rounded", CornerRadius = 4 },
            new PhotoElement { Id = IdOf<Element>(0x2403), Frame = new Rect(150, 10, 40, 40), Media = photo.Id, Mask = "circle" },
            new TextElement { Id = IdOf<Element>(0x2404), Frame = new Rect(10, 58, 90, 12), Text = "Kegon Falls", ResolvedText = "Kegon Falls", Style = new TextStyle("Outfit", 600, 24, "@text") },
            new TextElement { Id = IdOf<Element>(0x2405), Frame = new Rect(10, 72, 90, 10), Text = "x", ResolvedText = "Lunch by the water", Style = new TextStyle("Caveat", 400, 16, "@accent"), Align = new TextAlign(Alignment.Center, Alignment.Center) },
            new TextElement { Id = IdOf<Element>(0x2406), Frame = new Rect(105, 58, 95, 26), Text = "x", ResolvedText = "Der Wasserfall stürzt fast hundert Meter tief. Source Serif, right-aligned.", Style = new TextStyle("Source Serif 4", 400, 10, "@muted"), Align = new TextAlign(Alignment.End, Alignment.End) },
            new ShapeElement { Id = IdOf<Element>(0x2407), Frame = new Rect(10, 88, 40, 20), Shape = "rect", Fill = "@accent-soft", Stroke = "@accent" },
            new ShapeElement { Id = IdOf<Element>(0x2408), Frame = new Rect(55, 88, 30, 20), Shape = "ellipse", Fill = "@accent" },
            new ShapeElement { Id = IdOf<Element>(0x2409), Frame = new Rect(90, 88, 40, 20), Shape = "line", Stroke = "@muted" },
            new MapElement { Id = IdOf<Element>(0x2410), Frame = new Rect(10, 112, 120, 88), Style = "jourfin.maps.outline", Layers = ["land", "borders", "track", "legs", "media_markers", "attribution"] },
            new ElevationProfileElement { Id = IdOf<Element>(0x2411), Frame = new Rect(135, 112, 65, 40), Markers = ["highest", "photos"], Labels = ["start", "end", "highest"] },
            new ElevationProfileElement { Id = IdOf<Element>(0x2412), Frame = new Rect(135, 160, 65, 40), X = "time", Markers = ["pauses"], Labels = ["start", "end"], Units = "imperial" },
        ];
        var page = new Page { Id = IdOf<Page>(0x2400), Chapter = IdOf<Chapter>(0x2101), Elements = [.. elements] };
        foreach (var theme in new[] { "jourfin.themes.calm", "jourfin.themes.calm-night" })
        {
            var (bitmap, problems) = PageRenderer.Render(Context(project, production with { Pages = [page] }, theme), page, 630);
            using (bitmap)
            {
                Assert.Empty(problems);
                RenderSupport.Matches(bitmap, $"pages/elements-{(theme.EndsWith("night", StringComparison.Ordinal) ? "dark" : "light")}");
            }
        }
    }

    [Fact]
    public void AMissingPictureAFontNotBundledAndTextThatOverflowsAreReportedNotCrashed()
    {
        var project = Nikko();
        var photo = project.Library[^1];
        var production = Book(new Size(210, 210));
        var page = new Page
        {
            Id = IdOf<Page>(0x2500),
            Elements =
            [
                new PhotoElement { Id = IdOf<Element>(0x2501), Frame = new Rect(10, 10, 60, 40), Media = photo.Id },
                new TextElement { Id = IdOf<Element>(0x2502), Frame = new Rect(10, 60, 60, 10), Text = "x", ResolvedText = "Kegon", Style = new TextStyle("Acme Nowhere Sans", 400, 12, "@text") },
                new TextElement { Id = IdOf<Element>(0x2503), Frame = new Rect(10, 80, 20, 5), Text = "x", ResolvedText = "A text far too long for this small frame on the page", Style = new TextStyle("Plus Jakarta Sans", 400, 12, "@text") },
                new ElevationProfileElement { Id = IdOf<Element>(0x2504), Frame = new Rect(10, 100, 60, 30), Tracks = [] },
            ],
        };
        var flat = project with { Tracks = [], Recordings = [] };
        var (bitmap, problems) = PageRenderer.Render(Context(flat, production, images: new PaintedImages { Missing = _ => true }), page, 300);
        bitmap.Dispose();
        var codes = problems.Select(p => (p.Code, p.Element)).ToList();
        Assert.Contains(("media.missing", IdOf<Element>(0x2501).Value), codes);
        Assert.Contains(("font.missing", IdOf<Element>(0x2502).Value), codes);
        Assert.Contains(("text.overflow", IdOf<Element>(0x2503).Value), codes);
        Assert.Contains(("profile.no-elevation", IdOf<Element>(0x2504).Value), codes);
    }

    [Fact]
    public void TheExportedBookRendersPageByPageAsItsReference()
    {
        // The pages as the PDF export draws them: pictures resampled to the print resolution, with the bleed.
        var project = Nikko();
        var production = Book(new Size(297, 210));
        var photos = project.Library.Skip(project.Library.Count - 4).ToList();
        var pages = new[] { "jourfin.pages.cover", "jourfin.pages.chapter-opener", "jourfin.pages.photos", "jourfin.pages.trip-summary" }
            .Select((template, i) => Build(project, production, template, i == 2 ? photos.Take(3).ToList() : photos) with { Id = IdOf<Page>(0x2600 + i) }).ToList();
        var book = production with { Pages = [.. pages] };
        var context = Context(project, book) is var c ? new PageRenderContext { Project = c.Project, Production = c.Production, Theme = c.Theme, Templates = c.Templates, Images = c.Images, Tracks = c.Tracks, PixelsPerInch = 150 } : null!;
        for (var i = 0; i < pages.Count; i++)
        {
            var (bitmap, problems) = PageRenderer.Render(context, pages[i], 606, bleed: true);
            using (bitmap)
            {
                Assert.Empty(problems);
                RenderSupport.Matches(bitmap, $"book/page-{i + 1}");
            }
        }
    }

    [Fact]
    public void ThePageRendersTheSamePixelsTwiceAndTheSameLayoutAtEverySize()
    {
        var project = Nikko();
        var production = Book(new Size(297, 210));
        var page = Build(project, production, "jourfin.pages.chapter-opener", project.Library.Skip(project.Library.Count - 4).ToList());
        var context = Context(project, production with { Pages = [page] });
        using var a = PageRenderer.Render(context, page, 600).Bitmap;
        using var b = PageRenderer.Render(context, page, 600).Bitmap;
        Assert.True(a.Bytes.AsSpan().SequenceEqual(b.Bytes), "two renders of the same page differ");
        // Rendered for print at twice the size and scaled down, it is the same page.
        using var large = PageRenderer.Render(context, page, 1200).Bitmap;
        using var down = large.Resize(new SKImageInfo(600, a.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var differing = 0;
        for (var y = 0; y < a.Height; y += 2)
        {
            for (var x = 0; x < a.Width; x += 2)
            {
                var (p, q) = (a.GetPixel(x, y), down.GetPixel(x, y));
                if (Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue) > 120) differing++;
            }
        }
        Assert.True(differing < a.Width * a.Height / 4 * 0.03, $"{differing} sampled pixels differ between the sizes");
    }

    /// <summary>
    /// The stored test tiles (T10): made here, the same every time, so no test asks a server. Each tile has a lake in its
    /// lower left, a wood in its upper right, a main and a minor road across, a path, two houses and a place name.
    /// </summary>
    private sealed class TestTiles : Jourfin.Rendering.Maps.IVectorTileSource
    {
        private readonly Dictionary<(int, int, int), Jourfin.Geo.VectorTile> made = [];

        public int MaxZoom => 14;

        public List<(int, int, int)> Asked { get; } = [];

        public Jourfin.Geo.VectorTile? Tile(int zoom, int x, int y)
        {
            Asked.Add((zoom, x, y));
            if (made.TryGetValue((zoom, x, y), out var known)) return known;
            var w = new Jourfin.Geo.VectorTileWriter()
                .Add("water", Jourfin.Geo.VectorGeometry.Polygon, new() { ["class"] = "lake" }, [(-64, 2600), (1500, 2400), (1900, 4160), (-64, 4160), (-64, 2600)])
                .Add("landcover", Jourfin.Geo.VectorGeometry.Polygon, new() { ["class"] = "wood" }, [(2600, -64), (4160, -64), (4160, 1500), (2900, 1300), (2600, -64)])
                .Add("transportation", Jourfin.Geo.VectorGeometry.Line, new() { ["class"] = "primary" }, [(-64, 1800), (2000, 2000), (4160, 1700)])
                .Add("transportation", Jourfin.Geo.VectorGeometry.Line, new() { ["class"] = "minor" }, [(2100, -64), (2050, 2000), (2300, 4160)])
                .Add("transportation", Jourfin.Geo.VectorGeometry.Line, new() { ["class"] = "path" }, [(600, 600), (1400, 1200), (1900, 1900)])
                .Add("building", Jourfin.Geo.VectorGeometry.Polygon, new(), [(2300, 2200), (2500, 2200), (2500, 2400), (2300, 2400), (2300, 2200)], [(2600, 2250), (2750, 2250), (2750, 2380), (2600, 2380), (2600, 2250)])
                .Add("place", Jourfin.Geo.VectorGeometry.Point, new() { ["class"] = "town", ["name"] = "日光", ["name:latin"] = "Nikko" }, [(2048, 2048)]);
            return made[(zoom, x, y)] = Jourfin.Geo.VectorTile.Read(w.ToBytes());
        }
    }

    [Fact]
    public void AStreetMapIsDrawnFromVectorTilesWithItsCreditAndWithoutThemItsGroundOnly()
    {
        var project = Nikko();
        var production = Book(new Size(210, 150));
        var map = new MapElement { Id = IdOf<Element>(0x2501), Frame = new Rect(10, 10, 190, 130), Style = "jourfin.maps.street" };
        var page = new Page { Id = IdOf<Page>(0x2500), Chapter = IdOf<Chapter>(0x2101), Elements = [map] };
        var tiles = new TestTiles();
        var context = Context(project, production with { Pages = [page] }, tiles: tiles);
        var (bitmap, problems) = PageRenderer.Render(context, page, 630);
        using (bitmap)
        {
            Assert.Empty(problems);
            RenderSupport.Matches(bitmap, "maps/street-kegon");
        }
        // The tiles it asked for are those the export would fetch, at the same detail whatever the resolution.
        var needed = PageRenderer.VectorTilesFor(context, page, map, 14);
        Assert.NotEmpty(needed);
        Assert.All(tiles.Asked.Distinct(), t => Assert.Contains(t, needed));
        using var fine = PageRenderer.Render(context, page, 1260).Bitmap;
        Assert.All(tiles.Asked.Distinct(), t => Assert.Contains(t, needed));
    }

    [Fact]
    public void TheKegonHikeTiltedLiftsItsTrackWithACurtainAndStaysVectorInThePdf()
    {
        var project = Nikko();
        var production = Book(new Size(210, 150));
        var tilted = new MapPerspective(MapViewMode.Tilted, Bearing: 300, Pitch: 58, Lift: 3);
        var maps = new[]
        {
            new MapElement { Id = IdOf<Element>(0x2601), Frame = new Rect(10, 10, 92, 130), Style = "jourfin.maps.outline", View = tilted },
            new MapElement { Id = IdOf<Element>(0x2602), Frame = new Rect(108, 10, 92, 130), Style = "jourfin.maps.street", View = tilted with { Bearing = 30, Lift = 5 } },
        };
        var page = new Page { Id = IdOf<Page>(0x2600), Chapter = IdOf<Chapter>(0x2101), Elements = [.. maps] };
        var context = Context(project, production with { Pages = [page] }, tiles: new TestTiles());
        var (bitmap, problems) = PageRenderer.Render(context, page, 630);
        using (bitmap)
        {
            Assert.Empty(problems);
            RenderSupport.Matches(bitmap, "maps/tilted-kegon");
        }

        // In a PDF the plane, the curtain and the line are paths: no picture is embedded.
        using var pdf = new MemoryStream();
        var points = (float)(72 / 25.4);
        Jourfin.Rendering.Pdf.PdfWriter.Write(pdf, new Jourfin.Rendering.Pdf.PdfInfo("Nikko", "en", new DateTimeOffset(2027, 4, 20, 18, 0, 0, TimeSpan.Zero)),
            [new Jourfin.Rendering.Pdf.PdfPage(210 * points, 150 * points, null, null, canvas => PageRenderer.Draw(canvas, context, page, points))]);
        var text = System.Text.Encoding.Latin1.GetString(pdf.ToArray());
        Assert.DoesNotContain("/Subtype /Image", text, StringComparison.Ordinal);
    }

    public static TheoryData<string> CalendarTemplates =>
        ["jourfin.pages.calendar-cover", "jourfin.pages.calendar-month", "jourfin.pages.calendar-month-wide", "jourfin.pages.calendar-week", "jourfin.pages.calendar-week-wide"];

    /// <summary>
    /// Each calendar template as its reference: English names, weeks from Sunday, with marks, on the sheet it is made
    /// for (wide templates on landscape A4); the German Monday calendar with week numbers is checked in Jourfin.Tests.
    /// </summary>
    [Theory]
    [MemberData(nameof(CalendarTemplates))]
    public void EveryCalendarTemplateRendersAsItsReference(string template)
    {
        var project = Nikko();
        var wide = template.EndsWith("-wide", StringComparison.Ordinal);
        var size = wide ? new Size(297, 210) : new Size(210, 297);
        var calendar = new Production
        {
            Id = IdOf<Production>(0x2700),
            Kind = ProductionKind.Calendar,
            Title = "A year of trips",
            Unit = PageUnit.Millimetres,
            PageSize = size,
            Calendar = new CalendarSettings(new YearMonth(2027, 4), 12, template.Contains("week", StringComparison.Ordinal) ? CalendarLayout.Week : CalendarLayout.Month, IsoDayOfWeek.Sunday, "en"),
        };
        var t = TemplateCatalog.BuiltIn.Page(template)!;
        var page = new Page { Id = IdOf<Page>(0x2701), Month = new YearMonth(2027, 4), Week = template.Contains("week", StringComparison.Ordinal) ? new LocalDate(2027, 4, 4) : null };
        var scope = Bindings.For(project, calendar, null, 1, 1, page.Month, null, page.Week);
        var photos = project.Library.Skip(project.Library.Count - 3).ToList();
        var built = PageBuilder.Build(t, project, page, new PageGeometry(size, PageUnit.Millimetres, 3, PageSide.Single), scope, TemplateCatalog.BuiltIn.Theme("jourfin.themes.calm"), photos);
        Assert.Empty(built.Problems);
        // Two marks: the trip's first day in Nikko and a birthday, the second longer than its day.
        var marked = built.Page with
        {
            Elements = [.. built.Page.Elements.Select(e => e is CalendarGridElement g ? g with { Marks = [new CalendarMark(new LocalDate(2027, 4, 5), "Nikko"), new CalendarMark(new LocalDate(2027, 4, 8), "Sam's birthday dinner in Kyoto")] } : e)],
        };
        var (bitmap, problems) = PageRenderer.Render(Context(project, calendar with { Pages = [marked] }), marked, wide ? 594 : 420);
        using (bitmap)
        {
            Assert.Empty(problems);
            RenderSupport.Matches(bitmap, $"calendar/{template.Split('.')[^1]}");
        }
    }
}
