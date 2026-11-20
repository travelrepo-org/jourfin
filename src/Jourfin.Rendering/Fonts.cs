using SkiaSharp;

namespace Jourfin.Rendering;

/// <summary>Typefaces bundled with the renderer, so a render looks the same on every system.</summary>
public static class Fonts
{
    private static readonly Lazy<SKTypeface> RegularFace = new(() => Load("PlusJakartaSans-Regular.ttf"));
    private static readonly Lazy<SKTypeface> SemiBoldFace = new(() => Load("PlusJakartaSans-SemiBold.ttf"));

    /// <summary>Plus Jakarta Sans Regular.</summary>
    public static SKTypeface Regular => RegularFace.Value;

    /// <summary>Plus Jakarta Sans SemiBold.</summary>
    public static SKTypeface SemiBold => SemiBoldFace.Value;

    private static SKTypeface Load(string file)
    {
        using var stream = typeof(Fonts).Assembly.GetManifestResourceStream("Jourfin.Rendering.Fonts." + file)
            ?? throw new InvalidOperationException("Missing bundled font " + file);
        return SKTypeface.FromStream(stream) ?? throw new InvalidOperationException("Unreadable bundled font " + file);
    }
}
