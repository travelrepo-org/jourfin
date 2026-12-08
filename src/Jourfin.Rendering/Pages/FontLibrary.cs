using Jourfin.Core;
using Jourfin.Core.Model;
using SkiaSharp;

namespace Jourfin.Rendering.Pages;

/// <summary>
/// The fonts a page can use (PROJECT_FORMAT §4, OPEN_QUESTIONS #51): the bundled families first, then the font files the
/// project carries, then a system font with a problem saying other computers will substitute it, then the default font
/// with a problem saying the font is missing. A render never changes typeface silently.
/// </summary>
public sealed class FontLibrary
{
    private static readonly (string Family, int Weight, bool Italic, string File)[] Bundled =
    [
        ("Plus Jakarta Sans", 400, false, "PlusJakartaSans-Regular.ttf"),
        ("Plus Jakarta Sans", 500, false, "PlusJakartaSans-Medium.ttf"),
        ("Plus Jakarta Sans", 600, false, "PlusJakartaSans-SemiBold.ttf"),
        ("Plus Jakarta Sans", 700, false, "PlusJakartaSans-Bold.ttf"),
        ("Outfit", 600, false, "Outfit-SemiBold.ttf"),
        ("Source Serif 4", 400, false, "SourceSerif4-Regular.ttf"),
        ("Source Serif 4", 600, false, "SourceSerif4-Semibold.ttf"),
        ("Source Serif 4", 400, true, "SourceSerif4-It.ttf"),
        ("Caveat", 400, false, "Caveat-Regular.ttf"),
    ];

    private static readonly Dictionary<string, SKTypeface> BundledFaces = [];
    private static readonly Lock Gate = new();

    private readonly IReadOnlyList<(string Family, int Weight, bool Italic, Func<Stream?> Open)> projectFonts;
    private readonly Dictionary<(string, int, bool), (SKTypeface, string?)> cache = [];

    /// <summary>A library with the bundled fonts and a project's font files.</summary>
    /// <param name="project">The project's fonts, or none.</param>
    /// <param name="open">Opens a font file's bytes from the project's assets.</param>
    public FontLibrary(IEnumerable<FontFile>? project = null, Func<ContentHash, Stream?>? open = null)
    {
        projectFonts = [.. (project ?? []).Select(f => (f.Family, WeightOf(f.Style), f.Style.Contains("Italic", StringComparison.OrdinalIgnoreCase), (Func<Stream?>)(() => open?.Invoke(f.File))))];
    }

    /// <summary>Only the bundled fonts.</summary>
    public static FontLibrary Default { get; } = new();

    /// <summary>The bundled families, for font choosers.</summary>
    public static IReadOnlyList<string> BundledFamilies => [.. Bundled.Select(b => b.Family).Distinct()];

    /// <summary>
    /// The typeface for a family and weight, and the problem with it, if any: <c>font.system</c> when it is a system font
    /// that is not copied into the file, <c>font.missing</c> when it was not found and the default stands in.
    /// </summary>
    /// <param name="family">The family, such as <c>Plus Jakarta Sans</c>.</param>
    /// <param name="weight">100 to 900.</param>
    /// <param name="italic">Whether italic.</param>
    public (SKTypeface Face, string? Problem) Resolve(string family, int weight, bool italic = false)
    {
        if (cache.TryGetValue((family, weight, italic), out var known)) return known;
        var result = Find(family, weight, italic);
        cache[(family, weight, italic)] = result;
        return result;
    }

    private (SKTypeface, string?) Find(string family, int weight, bool italic)
    {
        var bundled = Bundled.Where(b => string.Equals(b.Family, family, StringComparison.OrdinalIgnoreCase)).ToList();
        if (bundled.Count > 0)
        {
            var best = bundled.OrderBy(b => b.Italic == italic ? 0 : 1).ThenBy(b => Math.Abs(b.Weight - weight)).First();
            return (Load(best.File), null);
        }
        var mine = projectFonts.Where(f => string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Italic == italic ? 0 : 1).ThenBy(f => Math.Abs(f.Weight - weight)).ToList();
        foreach (var font in mine)
        {
            using var stream = font.Open();
            if (stream is not null && SKTypeface.FromStream(stream) is { } face) return (face, null);
        }
        var style = new SKFontStyle(weight, (int)SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        if (SKFontManager.Default.MatchFamily(family, style) is { } system && string.Equals(system.FamilyName, family, StringComparison.OrdinalIgnoreCase))
        {
            return (system, "font.system");
        }
        return (Load(Bundled[weight >= 600 ? 2 : 0].File), "font.missing");
    }

    private static SKTypeface Load(string file)
    {
        lock (Gate)
        {
            if (BundledFaces.TryGetValue(file, out var face)) return face;
            using var stream = typeof(FontLibrary).Assembly.GetManifestResourceStream("Jourfin.Rendering.Fonts." + file)
                ?? throw new InvalidOperationException("Missing bundled font " + file);
            face = SKTypeface.FromStream(stream) ?? throw new InvalidOperationException("Unreadable bundled font " + file);
            BundledFaces[file] = face;
            return face;
        }
    }

    private static int WeightOf(string style) => style.ToLowerInvariant() switch
    {
        var s when s.Contains("thin", StringComparison.Ordinal) => 100,
        var s when s.Contains("extralight", StringComparison.Ordinal) => 200,
        var s when s.Contains("light", StringComparison.Ordinal) => 300,
        var s when s.Contains("medium", StringComparison.Ordinal) => 500,
        var s when s.Contains("semibold", StringComparison.Ordinal) => 600,
        var s when s.Contains("extrabold", StringComparison.Ordinal) => 800,
        var s when s.Contains("bold", StringComparison.Ordinal) => 700,
        var s when s.Contains("black", StringComparison.Ordinal) => 900,
        _ => 400,
    };
}
