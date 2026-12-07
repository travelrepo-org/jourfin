using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Jourfin.Application.Media;
using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Outputs.PhotoBook;
using Jourfin.Rendering.Pages;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using Jourfin.Tests.Media;
using NodaTime;
using SkiaSharp;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Outputs;

/// <summary>The photo book PDF (T04): boxes, fonts, spine, determinism, diagnostics, cancellation and privacy.</summary>
public sealed partial class PhotoBookTests
{
    private static readonly Instant Pinned = Instant.FromUtc(2027, 4, 20, 18, 0);

    /// <summary>Flat painted pictures at the size asked for, never photographs.</summary>
    private sealed class Painted : IMediaImages
    {
        public SKImage? Image(MediaItem item, int longestSide, Duration? still = null)
        {
            var size = Math.Min(longestSide, 1200);
            var (w, h) = item.Width >= item.Height ? (size, size * 2 / 3) : (size * 2 / 3, size);
            using var surface = SKSurface.Create(new SKImageInfo(w, h));
            surface.Canvas.Clear(new SKColor(0x9E, 0xC9, 0xE2));
            using var hill = new SKPaint { Color = new SKColor(0x3F, 0x6B, 0x55) };
            surface.Canvas.DrawRect(0, h * 0.7f, w, h * 0.3f, hill);
            return surface.Snapshot();
        }
    }

    private static PhotoBookOutput Output() => new(new PhotoBookServices { Templates = TemplateCatalog.BuiltIn, Images = _ => new Painted() });

    /// <summary>The sample book with a cover page first, as the first draft makes it.</summary>
    private static Project WithCover()
    {
        var project = Japan();
        var book = project.Productions[0];
        var cover = new Page
        {
            Id = IdOf<Page>(0x4000),
            Template = "jourfin.pages.cover",
            Elements =
            [
                new PhotoElement { Id = IdOf<Element>(0x4001), Slot = "photo", Frame = new Rect(0, 0, 297, 150), Media = project.Library[2].Id },
                new TextElement { Id = IdOf<Element>(0x4002), Slot = "title", Frame = new Rect(20, 160, 200, 20), Text = "Spring in Japan", Style = new TextStyle("Outfit", 600, 30, "@text") },
            ],
        };
        return project with { Productions = [book with { Pages = [cover, .. book.Pages] }] };
    }

    [GeneratedRegex(@"/(MediaBox|TrimBox|BleedBox) \[([-\d. ]+)\]")]
    private static partial Regex BoxPattern();

    private static string Text(string path) => Encoding.Latin1.GetString(File.ReadAllBytes(path));

    private static double[] Numbers(string s) => [.. s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, CultureInfo.InvariantCulture))];

    /// <summary>Every offset in the cross-reference table points at its object, and the trailer at the table.</summary>
    private static void AssertReadable(string pdf)
    {
        Assert.StartsWith("%PDF-1.7", pdf, StringComparison.Ordinal);
        var startxref = int.Parse(Regex.Match(pdf, @"startxref\s+(\d+)\s+%%EOF\s*$").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref", pdf[startxref..], StringComparison.Ordinal);
        var lines = pdf[startxref..].Split('\n');
        var count = int.Parse(lines[1].Split(' ')[1], CultureInfo.InvariantCulture);
        for (var n = 1; n < count; n++)
        {
            var entry = lines[2 + n];
            if (!entry.EndsWith("n ", StringComparison.Ordinal)) continue;
            var offset = int.Parse(entry[..10], CultureInfo.InvariantCulture);
            Assert.StartsWith($"{n} 0 obj", pdf[offset..], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheBookExportsWithBleedBoxesSubsetFontsAndTheSpineFromThePreset()
    {
        using var temp = new TempFolder();
        var project = WithCover();
        var book = project.Productions[0];
        var output = Output();
        var options = new OutputOptions { Timestamp = Pinned };
        Assert.DoesNotContain(output.Prepare(project, book.Id, options), d => d.Severity == Severity.Error);
        var files = await output.RenderAsync(project, book.Id, options, new OutputTarget(temp.File("Spring in Japan.pdf")), null, TestContext.Current.CancellationToken);
        Assert.Equal([temp.File("Spring in Japan.pdf"), temp.File("Spring in Japan-cover.pdf")], files);

        var pdf = Text(files[0]);
        AssertReadable(pdf);
        Assert.Contains("/Lang (en)", pdf, StringComparison.Ordinal);
        Assert.Contains("/Title (Spring in Japan)", pdf, StringComparison.Ordinal);
        Assert.Matches(@"/FontFile2 \d+ 0 R", pdf);
        Assert.Matches(@"/BaseFont /[A-Z]{6}\+", pdf);
        var mm = 72 / 25.4;
        var boxes = BoxPattern().Matches(pdf).GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.Select(m => Numbers(m.Groups[2].Value)).ToList());
        // The book block: the two pages without the cover, each 297 × 210 mm trimmed with 3 mm of bleed around.
        Assert.Equal(2, boxes["TrimBox"].Count);
        Assert.All(boxes["MediaBox"], b => Assert.Equal((303 * mm, 216 * mm), (b[2], b[3]), (a, e) => Math.Abs(a.Item1 - e.Item1) < 0.1 && Math.Abs(a.Item2 - e.Item2) < 0.1));
        Assert.All(boxes["TrimBox"], b => Assert.Equal([3 * mm, 3 * mm, 300 * mm, 213 * mm], b, (a, e) => Math.Abs(a - e) < 0.01));
        Assert.All(boxes["BleedBox"], b => Assert.Equal([0, 0, 303 * mm, 216 * mm], b, (a, e) => Math.Abs(a - e) < 0.01));

        // The cover: back, spine and front, the spine 2 mm + 0.1 mm per page of the block, the wrap and bleed around.
        var cover = Text(files[1]);
        AssertReadable(cover);
        var trim = Numbers(BoxPattern().Matches(cover).First(m => m.Groups[1].Value == "TrimBox").Groups[2].Value);
        var spine = 2 + 0.1 * 2;
        Assert.Equal((2 * 297 + spine) * mm, trim[2] - trim[0], 0.01);
        Assert.Equal(210 * mm, trim[3] - trim[1], 0.01);
        Assert.Equal((15 + 3) * mm, trim[0], 0.01);

        // The same inputs give the same bytes.
        var again = await output.RenderAsync(project, book.Id, options, new OutputTarget(temp.File("again.pdf")), null, TestContext.Current.CancellationToken);
        Assert.Equal(File.ReadAllBytes(files[0]), File.ReadAllBytes(again[0]));
    }

    [Fact]
    public async Task HomePrintingHasNoBleedAndAnEvenNumberOfPagesTheScreenVersionNoCover()
    {
        using var temp = new TempFolder();
        var project = WithCover();
        var book = project.Productions[0] with { Preset = "jourfin.presets.home-a4" };
        project = project with { Productions = [book] };
        var files = await Output().RenderAsync(project, book.Id, new OutputOptions { Timestamp = Pinned }, new OutputTarget(temp.File("home.pdf")), null, TestContext.Current.CancellationToken);
        var pdf = Text(Assert.Single(files));
        AssertReadable(pdf);
        Assert.DoesNotContain("/TrimBox", pdf, StringComparison.Ordinal);
        Assert.Equal(4, BoxPattern().Matches(pdf).Count(m => m.Groups[1].Value == "MediaBox"));

        var screen = await Output().RenderAsync(WithCover(), book.Id, new OutputOptions { Timestamp = Pinned, Screen = true }, new OutputTarget(temp.File("screen.pdf")), null, TestContext.Current.CancellationToken);
        var shown = Text(Assert.Single(screen));
        Assert.Equal(3, BoxPattern().Matches(shown).Count(m => m.Groups[1].Value == "MediaBox"));
        Assert.DoesNotContain("/BleedBox", shown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APhotoTooSmallForItsFrameIsAnErrorAndCancellingLeavesNoFile()
    {
        using var temp = new TempFolder();
        var project = Japan();
        var small = project.Library[2] with { Width = 640, Height = 427 };
        project = project with { Library = project.Library.Replace(m => m.Id == small.Id, _ => small) };
        var book = project.Productions[0];
        var found = Output().Prepare(project, book.Id, new OutputOptions());
        var error = Assert.Single(found, d => d.Severity == Severity.Error);
        Assert.Equal((OutputCodes.LowResolution, IdOf<Element>(53).Value), (error.Code, error.Subject!.Value));
        // Filling the wider frame keeps 604 of the 640 × 427 pixels across 297 mm: about 52 dpi.
        Assert.Equal("52", error.Arguments[2]);
        Assert.DoesNotContain(Output().Prepare(project, book.Id, new OutputOptions { Screen = true }), d => d.Severity == Severity.Error);

        // The same frame at 1000 pixels is a warning, a 360° view of 30° across it an error.
        var middling = project with { Library = project.Library.Replace(m => m.Id == small.Id, _ => small with { Width = 2000, Height = 1333 }) };
        Assert.Contains(Output().Prepare(middling, book.Id, new OutputOptions()), d => d.Severity == Severity.Warning && d.Code == OutputCodes.LowResolution);
        var sphere = project with
        {
            Library = project.Library.Replace(m => m.Id == small.Id, _ => small with { Width = 5760, Height = 2880, Projection = new Suggested<Projection>(Projection.Equirectangular) }),
            Productions = [book with { Pages = book.Pages.Replace(p => p.Id == IdOf<Page>(41), p => p with { Elements = p.Elements.Replace(e => e.Id == IdOf<Element>(53), e => ((PhotoElement)e) with { View = new SphericalView(ViewMode.Flat, default, 30, []) }) }) }],
        };
        Assert.Contains(Output().Prepare(sphere, book.Id, new OutputOptions()), d => d.Severity == Severity.Error && d.Code == OutputCodes.ViewResolution);

        using var stop = new CancellationTokenSource();
        var progress = new SynchronousProgress(p => { if (p.Page == 1) stop.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Output().RenderAsync(WithCover(), book.Id, new OutputOptions(), new OutputTarget(temp.File("stopped.pdf")), progress, stop.Token));
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    private sealed class SynchronousProgress(Action<OutputProgress> report) : IProgress<OutputProgress>
    {
        public void Report(OutputProgress value) => report(value);
    }

    [Fact]
    public async Task NoPictureInThePdfCarriesItsLocation()
    {
        using var temp = new TempFolder();
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, new Jourfin.Tests.Desktop.FixedClock(Pinned))).Value!;
        using var _ = workspace;
        using var cache = new Jourfin.Infrastructure.MediaCache(Path.Combine(temp.Path, "cache"));
        var photo = Path.Combine(temp.Path, "camera", "DSC01001.JPG");
        Directory.CreateDirectory(Path.GetDirectoryName(photo)!);
        var jpeg = SyntheticPhoto.Jpeg(2400, 1600, SKColors.Teal, MediaLibraryTests.KegonFalls);
        Assert.Contains("Exif", Encoding.Latin1.GetString(jpeg), StringComparison.Ordinal);
        File.WriteAllBytes(photo, jpeg);
        await new MediaImport(workspace, cache).ImportAsync([photo], cancellation: TestContext.Current.CancellationToken);
        var item = Assert.Single(workspace.Document.Library);
        Assert.NotNull(item.Position);

        var book = IdOf<Production>(0x4100);
        Assert.True(workspace.Execute(new AddProduction(new Production
        {
            Id = book,
            Kind = ProductionKind.PhotoBook,
            Title = "Spring in Japan",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(200, 150),
            BleedMm = 3,
        })).Succeeded);
        Assert.True(workspace.Execute(new AddPage(book, new Page
        {
            Id = IdOf<Page>(0x4101),
            Elements = [new PhotoElement { Id = IdOf<Element>(0x4102), Frame = new Rect(0, 0, 200, 150), Media = item.Id }],
        })).Succeeded);

        using var exports = new Exports(workspace, cache, null, TemplateCatalog.BuiltIn);
        var outcome = await exports.ExportAsync(book, new OutputOptions { Timestamp = Pinned }, temp.File("book.pdf"), cancellation: TestContext.Current.CancellationToken);
        var file = Assert.Single(outcome.Value!);
        var pdf = Text(file);
        AssertReadable(pdf);
        Assert.Matches(@"/Subtype /Image", pdf);
        Assert.DoesNotContain("Exif", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("GPS", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePdfIsTaggedPhotosAsFiguresWithTheirDescriptionTextsAsParagraphsInReadingOrder()
    {
        using var temp = new TempFolder();
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, new Jourfin.Tests.Desktop.FixedClock(Pinned))).Value!;
        using var _ = workspace;
        using var cache = new Jourfin.Infrastructure.MediaCache(Path.Combine(temp.Path, "cache"));
        var photos = new[] { ("DSC01001.JPG", SKColors.Teal), ("DSC01002.JPG", SKColors.Coral) }
            .Select(x => SyntheticPhoto.Write(Path.Combine(temp.Path, "camera"), x.Item1, SyntheticPhoto.Jpeg(1600, 1200, x.Item2))).ToList();
        await new MediaImport(workspace, cache).ImportAsync(photos, cancellation: TestContext.Current.CancellationToken);
        var (first, second) = (workspace.Document.Library.Single(m => m.Name == "DSC01001.JPG"), workspace.Document.Library.Single(m => m.Name == "DSC01002.JPG"));
        // One described by its item, one by the element itself, in Japanese, so the description is UTF-16 in the file.
        Assert.True(workspace.Execute(new UpdateMedia(first.Id, Alt: "Vermilion gates at Fushimi Inari Taisha")).Succeeded);
        var book = IdOf<Production>(0x4200);
        Assert.True(workspace.Execute(new AddProduction(new Production { Id = book, Kind = ProductionKind.PhotoBook, Title = "Spring in Japan", Unit = PageUnit.Millimetres, PageSize = new Size(200, 150) })).Succeeded);
        Assert.True(workspace.Execute(new AddPage(book, new Page
        {
            Id = IdOf<Page>(0x4201),
            Elements =
            [
                new TextElement { Id = IdOf<Element>(0x4202), Frame = new Rect(10, 8, 180, 12), Text = "Kyoto", ResolvedText = "Kyoto", Style = new TextStyle("Plus Jakarta Sans", 700, 18, "@text") },
                new PhotoElement { Id = IdOf<Element>(0x4203), Frame = new Rect(10, 24, 88, 66), Media = first.Id, Alt = "{{media.alt}}" },
                new PhotoElement { Id = IdOf<Element>(0x4204), Frame = new Rect(102, 24, 88, 66), Media = second.Id, Alt = "嵐山の竹林" },
                new MapElement { Id = IdOf<Element>(0x4205), Frame = new Rect(10, 94, 180, 50), Style = "jourfin.maps.outline" },
            ],
        })).Succeeded);

        using var exports = new Exports(workspace, cache, null, TemplateCatalog.BuiltIn);
        var outcome = await exports.ExportAsync(book, new OutputOptions { Timestamp = Pinned }, temp.File("book.pdf"), cancellation: TestContext.Current.CancellationToken);
        var pdf = Text(Assert.Single(outcome.Value!));
        AssertReadable(pdf);
        if (Environment.GetEnvironmentVariable("JOURFIN_KEEP_PDF") is { Length: > 0 } keep) File.Copy(outcome.Value![0], keep, true);
        Assert.Contains("/MarkInfo << /Marked true >>", pdf, StringComparison.Ordinal);
        Assert.Matches(@"/StructTreeRoot \d+ 0 R", pdf);
        Assert.Contains("/StructParents 0", pdf, StringComparison.Ordinal);
        Assert.Contains("/DisplayDocTitle true", pdf, StringComparison.Ordinal);

        // The structure in reading order: the heading, then both photos with their descriptions.
        static string Hex(string s) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)) + ">";
        var elements = Regex.Matches(pdf, @"/S /(P|Figure)\n/P \d+ 0 R\n/Pg \d+ 0 R\n(?:/Alt (<[0-9A-F]+>)\n)?/K \[([\d ]+)\]").Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value)).ToList();
        Assert.Equal(["P", "Figure", "Figure"], elements.Select(e => e.Item1));
        Assert.Equal(Hex("Vermilion gates at Fushimi Inari Taisha"), elements[1].Item2);
        Assert.Equal(Hex("嵐山の竹林"), elements[2].Item2);

        // In the page's content, each photo's image is marked with its id, and the map's labels are decoration.
        var content = Regex.Matches(pdf, @"/Filter /FlateDecode\s*/Length (\d+)>> stream\n").Select(m =>
        {
            var start = m.Index + m.Length;
            var bytes = Encoding.Latin1.GetBytes(pdf.Substring(start, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)));
            try
            {
                using var z = new System.IO.Compression.ZLibStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
                using var o = new MemoryStream();
                z.CopyTo(o);
                return Encoding.Latin1.GetString(o.ToArray());
            }
            catch (InvalidDataException)
            {
                return "";
            }
        }).Single(c => c.Contains("BDC", StringComparison.Ordinal));
        var figures = Regex.Matches(content, @"/Figure <</MCID (\d+)>> BDC\n/\w+ Do \nEMC").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(2, figures.Count);
        Assert.Matches(@"/P <</MCID 0>> BDC\n", content);
        Assert.Equal(Regex.Matches(content, "BDC|BMC").Count, Regex.Matches(content, "EMC").Count);
    }
}
