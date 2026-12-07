using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Jourfin.Rendering.Pdf;

/// <summary>One PDF page: its size in points, its trim box inside it, and how to draw it.</summary>
/// <param name="Width">The media box's width in points.</param>
/// <param name="Height">The media box's height in points.</param>
/// <param name="Trim">The trimmed page within the media box, in points from the top left; null when it is the whole page.</param>
/// <param name="Bleed">The bleed box within the media box, in points from the top left; null when it is the whole page.</param>
/// <param name="Draw">Draws the page in points, origin at the media box's top left.</param>
public sealed record PdfPage(float Width, float Height, SKRect? Trim, SKRect? Bleed, Action<SKCanvas> Draw)
{
    /// <summary>What the drawing placed where, for the structure tree; filled while it draws.</summary>
    public List<PdfTag> Tags { get; } = [];
}

/// <summary>Something drawn on a PDF page, for the structure tree (ADR-006).</summary>
/// <param name="Box">Where, in the drawing canvas's device space (its total matrix applied to the element's frame).</param>
/// <param name="Role">Figure, P, or Artifact for decoration.</param>
/// <param name="Alt">A figure's description.</param>
public sealed record PdfTag(SKRect Box, string Role, string? Alt);

/// <summary>What the document says about itself.</summary>
/// <param name="Title">The title.</param>
/// <param name="Language">The language, such as <c>en</c>.</param>
/// <param name="Created">The creation and modification time.</param>
/// <param name="RasterDpi">The resolution of anything Skia has to rasterize.</param>
public sealed record PdfInfo(string Title, string Language, DateTimeOffset Created, int RasterDpi = 300);

/// <summary>
/// The shared PDF writer (OUTPUTS.md §2): SkiaSharp's <c>SKDocument</c> with text and maps as vectors and subset fonts,
/// then a pass that adds what Skia does not write: the trim and bleed boxes print services read, the document's
/// language and the version 1.7 header. Deterministic for the same pages and time.
/// </summary>
public static partial class PdfWriter
{
    /// <summary>Writes the pages.</summary>
    /// <param name="stream">Where to write.</param>
    /// <param name="info">The document's title, language and time.</param>
    /// <param name="pages">The pages.</param>
    /// <param name="progress">Called after each page with how many are done.</param>
    /// <param name="cancellation">Stops between pages.</param>
    public static void Write(Stream stream, PdfInfo info, IReadOnlyList<PdfPage> pages, Action<int>? progress = null, CancellationToken cancellation = default)
    {
        using var raw = new MemoryStream();
        var metadata = new SKDocumentPdfMetadata
        {
            Title = info.Title,
            Creator = "Jourfin",
            Producer = "Jourfin",
            Creation = info.Created.UtcDateTime,
            Modified = info.Created.UtcDateTime,
            RasterDpi = info.RasterDpi,
            EncodingQuality = 92,
        };
        using (var managed = new SKManagedWStream(raw))
        using (var document = SKDocument.CreatePdf(managed, metadata))
        {
            for (var i = 0; i < pages.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var page = pages[i];
                var canvas = document.BeginPage(page.Width, page.Height);
                page.Draw(canvas);
                document.EndPage();
                progress?.Invoke(i + 1);
            }
            document.Close();
        }
        var boxes = pages.Select(p => (p.Height, p.Trim, p.Bleed)).ToList();
        stream.Write(Finish(raw.ToArray(), boxes, info.Language, [.. pages.Select(p => (IReadOnlyList<PdfTag>)p.Tags)]));
    }

    [GeneratedRegex(@"(\d+) 0 obj\s*<<")]
    private static partial Regex ObjectStart();

    /// <summary>Rewrites Skia's PDF with the boxes, the language and the 1.7 header, and a new cross-reference table.</summary>
    private static byte[] Finish(byte[] pdf, IReadOnlyList<(float Height, SKRect? Trim, SKRect? Bleed)> boxes, string language, IReadOnlyList<IReadOnlyList<PdfTag>> tags)
    {
        var latin = Encoding.Latin1;
        var text = latin.GetString(pdf);
        var xref = text.LastIndexOf("\nxref", StringComparison.Ordinal) + 1;
        var trailerAt = text.IndexOf("trailer", xref, StringComparison.Ordinal);
        var trailer = text[trailerAt..text.IndexOf("startxref", trailerAt, StringComparison.Ordinal)];
        var header = text[..text.IndexOf("1 0 obj", StringComparison.Ordinal)].Replace("%PDF-1.4", "%PDF-1.7", StringComparison.Ordinal);

        // The objects in order of their offsets, each up to the next one (or the table).
        var offsets = text[xref..trailerAt].Split('\n').Select(l => l.Trim()).Where(l => l.EndsWith(" n", StringComparison.Ordinal))
            .Select((l, _) => int.Parse(l[..10], CultureInfo.InvariantCulture)).ToList();
        var objects = new SortedDictionary<int, string>();
        var ordered = offsets.Order().ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var from = ordered[i];
            var to = i + 1 < ordered.Count ? ordered[i + 1] : xref;
            var body = text[from..to];
            var number = int.Parse(body[..body.IndexOf(' ', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
            objects[number] = body;
        }

        // The catalog names the page tree; its leaves, in order, are the pages as they were drawn.
        var root = int.Parse(RootReference().Match(trailer).Groups[1].Value, CultureInfo.InvariantCulture);
        var catalog = objects[root];
        var tree = int.Parse(PagesReference().Match(catalog).Groups[1].Value, CultureInfo.InvariantCulture);
        var leaves = new List<int>();
        void Walk(int number)
        {
            var body = objects[number];
            var head = body[..Dictionary(body)];
            if (KidsList().Match(head) is { Success: true } kids)
            {
                foreach (Match kid in Reference().Matches(kids.Groups[1].Value)) Walk(int.Parse(kid.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            else leaves.Add(number);
        }
        Walk(tree);
        for (var i = 0; i < leaves.Count && i < boxes.Count; i++)
        {
            var (height, trim, bleed) = boxes[i];
            var extra = new StringBuilder();
            if (trim is { } t) extra.Append(CultureInfo.InvariantCulture, $"/TrimBox {Box(t, height)}\n");
            if (bleed is { } b) extra.Append(CultureInfo.InvariantCulture, $"/BleedBox {Box(b, height)}\n");
            var body = objects[leaves[i]];
            var at = ObjectStart().Match(body);
            objects[leaves[i]] = body.Insert(at.Index + at.Length, "\n" + extra);
        }
        var structure = PdfTagging.Tag(objects, leaves, tags);
        catalog = objects[root];
        var opening = ObjectStart().Match(catalog);
        objects[root] = catalog.Insert(opening.Index + opening.Length, $"\n/Lang ({Escape(language)})\n/ViewerPreferences << /DisplayDocTitle true >>\n" + structure);

        var output = new StringBuilder(header);
        var positions = new Dictionary<int, int>();
        foreach (var (number, body) in objects)
        {
            positions[number] = output.Length;
            output.Append(body);
        }
        var table = output.Length;
        var size = objects.Keys.Max() + 1;
        output.Append(CultureInfo.InvariantCulture, $"xref\n0 {size}\n0000000000 65535 f \n");
        for (var n = 1; n < size; n++)
        {
            output.Append(positions.TryGetValue(n, out var at) ? $"{at:D10} 00000 n \n" : "0000000000 65535 f \n");
        }
        output.Append(trailer).Append(CultureInfo.InvariantCulture, $"startxref\n{table}\n%%EOF\n");
        return latin.GetBytes(output.ToString());
    }

    [GeneratedRegex(@"/Root (\d+) 0 R")]
    private static partial Regex RootReference();

    [GeneratedRegex(@"/Pages (\d+) 0 R")]
    private static partial Regex PagesReference();

    [GeneratedRegex(@"/Kids\s*\[([^\]]*)\]")]
    private static partial Regex KidsList();

    [GeneratedRegex(@"(\d+) 0 R")]
    private static partial Regex Reference();

    /// <summary>Where an object's dictionary ends: before its stream, if it has one.</summary>
    private static int Dictionary(string body) => body.IndexOf("stream", StringComparison.Ordinal) is var s and >= 0 ? s : body.Length;

    private static string Box(SKRect r, float height) =>
        string.Create(CultureInfo.InvariantCulture, $"[{r.Left:0.###} {height - r.Bottom:0.###} {r.Right:0.###} {height - r.Top:0.###}]");

    private static string Escape(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
}
