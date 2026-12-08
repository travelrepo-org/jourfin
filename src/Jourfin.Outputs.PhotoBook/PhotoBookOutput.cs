using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using Jourfin.Rendering.Pages;
using Jourfin.Rendering.Pdf;
using Jourfin.Templates;
using SkiaSharp;

namespace Jourfin.Outputs.PhotoBook;

/// <summary>What the photo book output needs from the composition root.</summary>
public sealed class PhotoBookServices
{
    /// <summary>The templates: built-in and the user's; the project's embedded ones are added per project.</summary>
    public required TemplateCatalog Templates { get; init; }

    /// <summary>The pictures of a project's media.</summary>
    public required Func<Project, IMediaImages> Images { get; init; }

    /// <summary>Whether an item's original can be read; a linked folder may have moved. Null takes every original as there.</summary>
    public Func<Project, MediaItem, bool>? OriginalAvailable { get; init; }

    /// <summary>The fonts of a project: bundled and its font files.</summary>
    public Func<Project, FontLibrary>? Fonts { get; init; }

    /// <summary>Vector tiles at hand for street maps; null prints them without streets.</summary>
    public Jourfin.Rendering.Maps.IVectorTileSource? VectorTiles { get; init; }
}

/// <summary>
/// The photo book (OUTPUTS.md §2): one PDF of the book block with bleed boxes, optional crop marks, and a second PDF
/// of the cover (back, spine and front with the wrap) when the preset has one; home printing without bleed and with
/// an even page count for duplex; a screen version without bleed and with smaller pictures. Everything is drawn by
/// <see cref="PageRenderer"/>.
/// </summary>
/// <param name="services">Templates, pictures and fonts.</param>
public sealed class PhotoBookOutput(PhotoBookServices services) : IOutputFormat
{
    /// <summary>Below this a photo is a warning (OUTPUTS.md §2).</summary>
    public const int WarnDpi = 200;

    /// <summary>Below this a photo is an error.</summary>
    public const int ErrorDpi = 120;

    private const float CropMarkMm = 8;
    private const float PointsPerMm = 72 / 25.4f;

    /// <inheritdoc />
    public string Id => "photobook";

    /// <inheritdoc />
    public ValueList<ProductionKind> Kinds { get; } = [ProductionKind.PhotoBook, ProductionKind.Calendar];

    /// <inheritdoc />
    public string IconKey => "Kind.PhotoBook";

    /// <inheritdoc />
    public OutputCapabilities Capabilities => OutputCapabilities.StaticPages | OutputCapabilities.Print;

    private TemplateCatalog Catalog(Project project) => services.Templates.For(project.Templates);

    /// <summary>The preset a production uses, or one made from its own page size.</summary>
    public Preset PresetOf(Project project, Production production) =>
        (production.Preset is { } id ? Catalog(project).Preset(id) : null)
        ?? new Preset("custom", "photobook", new Dictionary<string, string>(), production.Unit, production.PageSize, production.BleedMm ?? 0, 0, false, 0, 0, 0, null, new Dictionary<string, string>());

    /// <summary>The pages of the book block: all but a first page on the cover template, which goes on the cover.</summary>
    public static (Page? Cover, IReadOnlyList<Page> Block) Split(Production production, Preset preset)
    {
        var first = production.Pages.FirstOrDefault();
        var cover = first is not null && preset.CoverTemplate is { } template && first.Template == template ? first : null;
        return (cover, cover is null ? production.Pages : [.. production.Pages.Skip(1)]);
    }

    /// <inheritdoc />
    public ValueList<Diagnostic> Prepare(Project project, Id<Production> production, OutputOptions options)
    {
        var found = new List<Diagnostic>();
        if (project.Productions.FirstOrDefault(p => p.Id == production) is not { } book) return [DiagnosticCodes.Error(DiagnosticCodes.NotFound, production.Value)];
        var preset = PresetOf(project, book);
        if (book.Pages.Count == 0) found.Add(Diagnostic.Error(OutputCodes.NoPages, book.Id.Value, OutputCodes.Key(OutputCodes.NoPages), book.Title));
        var fonts = services.Fonts?.Invoke(project) ?? FontLibrary.Default;
        var mmPerUnit = 1 / Jourfin.Templates.LayoutResolver.Millimetres(1, book.Unit);
        var safe = preset.SafeMarginMm / mmPerUnit;
        var reported = new HashSet<string>();
        for (var i = 0; i < book.Pages.Count; i++)
        {
            var page = book.Pages[i];
            var number = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var element in page.Elements)
            {
                switch (element)
                {
                    case MediaElement media when media.Media is { } id && project.Library.FirstOrDefault(m => m.Id == id) is { } item:
                        if (services.OriginalAvailable is { } available && !available(project, item))
                        {
                            found.Add(Diagnostic.Error(OutputCodes.MissingOriginal, element.Id.Value, OutputCodes.Key(OutputCodes.MissingOriginal), item.Name, number));
                            break;
                        }
                        if (options.Screen) break;
                        var dpi = EffectiveDpi(media, item, mmPerUnit);
                        var is360 = item.Projection.Value == Projection.Equirectangular;
                        if (dpi < ErrorDpi) found.Add(Diagnostic.Error(is360 ? OutputCodes.ViewResolution : OutputCodes.LowResolution, element.Id.Value, OutputCodes.Key(OutputCodes.LowResolution), item.Name, number, Math.Round(dpi).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                        else if (dpi < WarnDpi) found.Add(Diagnostic.Warning(is360 ? OutputCodes.ViewResolution : OutputCodes.LowResolution, element.Id.Value, OutputCodes.Key(OutputCodes.LowResolution), item.Name, number, Math.Round(dpi).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                        break;
                    case TextElement text:
                        var (_, problem) = fonts.Resolve(text.Style.Font, text.Style.Weight);
                        if (problem is not null && reported.Add(problem + text.Style.Font))
                        {
                            var code = problem == "font.system" ? OutputCodes.SystemFont : OutputCodes.MissingFont;
                            found.Add(Diagnostic.Warning(code, element.Id.Value, OutputCodes.Key(code), text.Style.Font));
                        }
                        var f = text.Frame;
                        if (!string.IsNullOrWhiteSpace(text.ResolvedText ?? text.Text) && safe > 0
                            && (f.X < safe - 0.01 || f.Y < safe - 0.01 || f.X + f.Width > book.PageSize.Width - safe + 0.01 || f.Y + f.Height > book.PageSize.Height - safe + 0.01))
                        {
                            found.Add(Diagnostic.Warning(OutputCodes.OutsideSafeArea, element.Id.Value, OutputCodes.Key(OutputCodes.OutsideSafeArea), number));
                        }
                        break;
                }
            }
        }
        if (!options.Screen) found.Add(new Diagnostic(OutputCodes.Srgb, Severity.Info, book.Id.Value, OutputCodes.Key(OutputCodes.Srgb), []));
        return found.ToValueList();
    }

    /// <summary>
    /// The pixels per inch a photo has in its frame: the visible part of its pixels (a video's frame, a 360° view's
    /// projection) over the frame's width in inches.
    /// </summary>
    public static double EffectiveDpi(MediaElement element, MediaItem item, double mmPerUnit)
    {
        var inches = element.Frame.Width * mmPerUnit / 25.4;
        if (inches <= 0 || item.Width <= 0) return double.PositiveInfinity;
        double pixels;
        if (item.Projection.Value == Projection.Equirectangular)
        {
            pixels = Spherical.SourcePixelsAcross(item.Width, SphericalViews.For(element, item), element.Frame.Width / element.Frame.Height);
        }
        else
        {
            // The part a "fill the frame" crop keeps, or the crop someone chose.
            var frameAspect = element.Frame.Width / element.Frame.Height;
            var imageAspect = (double)item.Width / Math.Max(1, item.Height);
            var visible = element.Crop == new Rect(0, 0, 1, 1) ? imageAspect > frameAspect ? item.Height * frameAspect : item.Width : item.Width * element.Crop.Width;
            pixels = visible / Math.Max(1, element.Transform.Scale);
        }
        return pixels / inches;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> RenderAsync(Project project, Id<Production> production, OutputOptions options, OutputTarget target, IProgress<OutputProgress>? progress, CancellationToken cancellation)
    {
        var book = project.Productions.First(p => p.Id == production);
        var preset = PresetOf(project, book);
        var catalog = Catalog(project);
        var tracks = new Dictionary<string, BuiltTrack>();
        var context = new PageRenderContext
        {
            Project = project,
            Production = book,
            Theme = catalog.ThemeFor(project, book),
            Templates = catalog,
            Images = services.Images(project),
            Fonts = services.Fonts?.Invoke(project) ?? FontLibrary.Default,
            VectorTiles = services.VectorTiles,
            PixelsPerInch = options.Dpi,
            Tracks = t => tracks.TryGetValue(TrackBuilder.Key(t, project), out var b) ? b : tracks[TrackBuilder.Key(t, project)] = TrackBuilder.Instance.Build(t, project),
        };
        var home = preset.BleedMm == 0 && !options.Screen && preset.Id.Contains("home", StringComparison.Ordinal);
        var (cover, block) = options.Screen || home ? (null, book.Pages) : Split(book, preset);
        var interior = BlockPages(context, book, block, options, home);
        var coverPages = cover is null ? [] : CoverPages(context, book, preset, cover, block.Count, options);
        var total = interior.Count + coverPages.Count;
        var info = new PdfInfo(book.Title, options.Language, (options.Timestamp ?? NodaTime.SystemClock.Instance.GetCurrentInstant()).ToDateTimeOffset(), options.Dpi);

        var files = new List<string> { target.Path };
        if (coverPages.Count > 0) files.Add(CoverPath(target.Path));
        var temps = files.Select(f => f + ".part").ToList();
        try
        {
            await Task.Run(() =>
            {
                using (var stream = File.Create(temps[0])) PdfWriter.Write(stream, info, interior, done => progress?.Report(new OutputProgress(done, total)), cancellation);
                if (coverPages.Count > 0)
                {
                    using var stream = File.Create(temps[1]);
                    PdfWriter.Write(stream, info with { Title = info.Title }, coverPages, done => progress?.Report(new OutputProgress(interior.Count + done, total)), cancellation);
                }
            }, cancellation);
            for (var i = 0; i < files.Count; i++) File.Move(temps[i], files[i], overwrite: true);
            return files;
        }
        finally
        {
            foreach (var temp in temps.Where(File.Exists)) File.Delete(temp);
        }
    }

    /// <summary>The cover's file next to the book's: <c>Spring in Japan-cover.pdf</c>.</summary>
    /// <param name="path">The book's file.</param>
    public static string CoverPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "-cover" + Path.GetExtension(path));

    private static List<PdfPage> BlockPages(PageRenderContext context, Production book, IReadOnlyList<Page> pages, OutputOptions options, bool home)
    {
        var unitPt = (float)(PointsPerMm / Jourfin.Templates.LayoutResolver.Millimetres(1, book.Unit));
        var bleedMm = options.Screen || home ? 0 : (float)(book.BleedMm ?? 0);
        var marks = options.CropMarks && !options.Screen && !home ? CropMarkMm : 0;
        var (w, h) = ((float)book.PageSize.Width * unitPt, (float)book.PageSize.Height * unitPt);
        var outer = (bleedMm + marks) * PointsPerMm;
        var bleed = bleedMm * PointsPerMm;
        var result = new List<PdfPage>();
        foreach (var page in pages)
        {
            var trim = SKRect.Create(outer, outer, w, h);
            PdfPage? made = null;
            made = new PdfPage(w + 2 * outer, h + 2 * outer, outer > 0 ? trim : null, bleed > 0 ? SKRect.Inflate(trim, bleed, bleed) : null, canvas =>
            {
                canvas.Save();
                canvas.Translate(outer - bleed, outer - bleed);
                PageRenderer.Draw(canvas, context, page, unitPt, bleed: bleed > 0, tags: made!.Tags);
                canvas.Restore();
                if (marks > 0) DrawCropMarks(canvas, trim, bleed);
            });
            result.Add(made);
        }
        // Printing both sides at home wants an even number of pages.
        if (home && result.Count % 2 == 1)
        {
            result.Add(new PdfPage(w, h, null, null, canvas => { }));
        }
        return result;
    }

    private static List<PdfPage> CoverPages(PageRenderContext context, Production book, Preset preset, Page cover, int blockPages, OutputOptions options)
    {
        var unitPt = (float)(PointsPerMm / Jourfin.Templates.LayoutResolver.Millimetres(1, book.Unit));
        var (w, h) = ((float)book.PageSize.Width * unitPt, (float)book.PageSize.Height * unitPt);
        var spine = (float)preset.SpineMm(blockPages) * PointsPerMm;
        var wrap = (float)preset.CoverWrapMm * PointsPerMm;
        var bleed = (float)(book.BleedMm ?? 0) * PointsPerMm;
        var marks = options.CropMarks ? CropMarkMm * PointsPerMm : 0;
        var edge = wrap + bleed + marks;
        var trim = SKRect.Create(edge, edge, 2 * w + spine, h);
        PdfPage? page = null;
        page = new PdfPage(trim.Width + 2 * edge, trim.Height + 2 * edge, trim, SKRect.Inflate(trim, wrap + bleed, wrap + bleed), canvas =>
        {
            var background = PageRenderer.Color(context.Theme, "@bg") ?? SKColors.White;
            canvas.Clear(SKColors.White);
            using (var paint = new SKPaint { Color = background }) canvas.DrawRect(SKRect.Inflate(trim, wrap + bleed, wrap + bleed), paint);
            // The front on the right, drawn with its own bleed reaching into the wrap; the back stays the theme's background.
            canvas.Save();
            canvas.ClipRect(SKRect.Create(trim.Left + w + spine, trim.Top - wrap - bleed, w + wrap + bleed, h + 2 * (wrap + bleed)));
            canvas.Translate(trim.Left + w + spine, trim.Top);
            PageRenderer.Draw(canvas, context, cover, unitPt, tags: page!.Tags);
            canvas.Restore();
            // The spine carries the title, read from the top down, when it is wide enough for a line.
            if (spine >= 6 * PointsPerMm)
            {
                var role = context.Theme.Role("caption");
                var (face, _) = context.Fonts.Resolve(role.Font, 600);
                var size = Math.Min(spine * 0.5f, 11);
                using var layout = new TextLayout(book.Title, face, size, h * 0.8f, 1.1f);
                using var ink = new SKPaint { Color = PageRenderer.Color(context.Theme, "@text") ?? SKColors.Black, IsAntialias = true };
                canvas.Save();
                canvas.Translate(trim.Left + w + spine / 2 + size * 0.55f, trim.Top + h / 2);
                canvas.RotateDegrees(90);
                layout.Draw(canvas, SKRect.Create(-h * 0.4f, -size * 0.6f, h * 0.8f, size * 1.2f), 0.5f, 0.5f, ink);
                canvas.Restore();
            }
            using (var fold = new SKPaint { Color = new SKColor(0, 0, 0, 40), Style = SKPaintStyle.Stroke, StrokeWidth = 0.3f, PathEffect = SKPathEffect.CreateDash([2, 2], 0) })
            {
                canvas.DrawLine(trim.Left + w, trim.Top, trim.Left + w, trim.Bottom, fold);
                canvas.DrawLine(trim.Left + w + spine, trim.Top, trim.Left + w + spine, trim.Bottom, fold);
            }
            if (marks > 0) DrawCropMarks(canvas, trim, wrap + bleed);
        });
        return [page];
    }

    /// <summary>Thin marks at the corners of the trimmed page, outside the bleed.</summary>
    private static void DrawCropMarks(SKCanvas canvas, SKRect trim, float bleed)
    {
        using var ink = new SKPaint { Color = SKColors.Black, StrokeWidth = 0.25f, Style = SKPaintStyle.Stroke };
        var gap = bleed + 2 * PointsPerMm;
        var length = 5 * PointsPerMm;
        foreach (var x in new[] { trim.Left, trim.Right })
        {
            foreach (var y in new[] { trim.Top, trim.Bottom })
            {
                var dx = x == trim.Left ? -1 : 1;
                var dy = y == trim.Top ? -1 : 1;
                canvas.DrawLine(x + dx * gap, y, x + dx * (gap + length), y, ink);
                canvas.DrawLine(x, y + dy * gap, x, y + dy * (gap + length), ink);
            }
        }
    }
}

/// <summary>The stable codes of the photo book's diagnostics, with their message keys.</summary>
public static class OutputCodes
{
    /// <summary>A production without pages.</summary>
    public const string NoPages = "output.no-pages";

    /// <summary>A photo with too few pixels for its frame.</summary>
    public const string LowResolution = "output.low-resolution";

    /// <summary>A 360° view with too few pixels for its frame.</summary>
    public const string ViewResolution = "output.view-resolution";

    /// <summary>A linked original that cannot be found.</summary>
    public const string MissingOriginal = "output.missing-original";

    /// <summary>A text in a font that is neither bundled nor in the project.</summary>
    public const string MissingFont = "output.missing-font";

    /// <summary>A text in a system font, which other computers substitute.</summary>
    public const string SystemFont = "output.system-font";

    /// <summary>A text outside the safe area.</summary>
    public const string OutsideSafeArea = "output.outside-safe-area";

    /// <summary>Colours are sRGB; print services may convert them.</summary>
    public const string Srgb = "output.srgb";

    /// <summary>The message key of a code: <c>Diagnostic.Output.LowResolution</c>.</summary>
    /// <param name="code">The code.</param>
    public static string Key(string code) => "Diagnostic.Output." + string.Concat(code["output.".Length..].Split('-').Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
}
