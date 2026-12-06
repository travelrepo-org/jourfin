using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Jourfin.Rendering.Pages;

/// <summary>One line of laid-out text and its width.</summary>
/// <param name="Text">The line.</param>
/// <param name="Width">Its shaped width.</param>
public readonly record struct TextLine(string Text, float Width);

/// <summary>
/// Text laid out in a frame: shaped by HarfBuzz (kerning, ligatures, any script the font has), wrapped at spaces and
/// broken inside a word only when a word alone is wider than the frame; explicit line breaks kept.
/// </summary>
public sealed class TextLayout : IDisposable
{
    private readonly SKShaper shaper;

    /// <summary>The lines.</summary>
    public IReadOnlyList<TextLine> Lines { get; }

    /// <summary>The font, in the units the layout was made in.</summary>
    public SKFont Font { get; }

    /// <summary>The distance between baselines.</summary>
    public float LineHeight { get; }

    /// <summary>The height of all lines.</summary>
    public float Height => Lines.Count * LineHeight;

    /// <summary>Lays out a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="face">The typeface.</param>
    /// <param name="size">The font size in the drawing units.</param>
    /// <param name="width">The frame's width.</param>
    /// <param name="lineHeight">Line height as a multiple of the size.</param>
    public TextLayout(string text, SKTypeface face, float size, float width, float lineHeight)
    {
        shaper = new SKShaper(face);
        Font = new SKFont(face, size) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None };
        LineHeight = size * lineHeight;
        Lines = Wrap(text, width);
    }

    private float Measure(string text) => text.Length == 0 ? 0 : shaper.Shape(text, Font).Width;

    private List<TextLine> Wrap(string text, float width)
    {
        var lines = new List<TextLine>();
        foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var words = paragraph.Split(' ');
            var current = "";
            foreach (var word in words)
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (Measure(candidate) <= width || current.Length == 0 && Measure(word) <= width)
                {
                    current = candidate;
                    continue;
                }
                if (current.Length > 0) lines.Add(new TextLine(current, Measure(current)));
                current = word;
                // A word wider than the frame is broken where it no longer fits.
                while (current.Length > 1 && Measure(current) > width)
                {
                    var cut = current.Length - 1;
                    while (cut > 1 && Measure(current[..cut]) > width) cut--;
                    lines.Add(new TextLine(current[..cut], Measure(current[..cut])));
                    current = current[cut..];
                }
            }
            lines.Add(new TextLine(current, Measure(current)));
        }
        return lines;
    }

    /// <summary>Draws the lines in a frame with an alignment.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="horizontal">0 start, 0.5 center, 1 end.</param>
    /// <param name="vertical">0 top, 0.5 middle, 1 bottom.</param>
    /// <param name="paint">The paint.</param>
    public void Draw(SKCanvas canvas, SKRect frame, float horizontal, float vertical, SKPaint paint)
    {
        var metrics = Font.Metrics;
        var glyphHeight = metrics.Descent - metrics.Ascent;
        var top = frame.Top + (frame.Height - Height) * vertical;
        for (var i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            var x = frame.Left + (frame.Width - line.Width) * horizontal;
            var baseline = top + i * LineHeight + (LineHeight - glyphHeight) / 2 - metrics.Ascent;
            canvas.DrawShapedText(shaper, line.Text, x, baseline, SKTextAlign.Left, Font, paint);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        shaper.Dispose();
        Font.Dispose();
    }
}
