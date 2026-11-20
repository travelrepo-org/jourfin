using SkiaSharp;

namespace Jourfin.RenderTests;

/// <summary>
/// Compares renders with committed references (docs/ARCHITECTURE.md, "Output rendering is deterministic"). Skia
/// rasterises edges and glyphs a little differently on each system, so the comparison allows small differences:
/// at most <c>maxShare</c> of the pixels may differ by more than <c>threshold</c> in any channel.
/// <c>JOURFIN_UPDATE_REFERENCES=1</c> writes the references instead.
/// </summary>
public static class RenderSupport
{
    public static string Root { get; } = FindRoot();

    public static string References => Path.Combine(Root, "tests", "Jourfin.RenderTests", "References");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Jourfin.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    public static void Matches(SKBitmap actual, string name, double maxShare = 0.02, int threshold = 48)
    {
        var path = Path.Combine(References, name + ".png");
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_REFERENCES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var file = File.Create(path);
            actual.Encode(file, SKEncodedImageFormat.Png, 100);
            return;
        }
        Assert.True(File.Exists(path), $"No reference {name}.png; run with JOURFIN_UPDATE_REFERENCES=1 and review it.");
        using var expected = SKBitmap.Decode(path);
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        var differing = 0;
        for (var y = 0; y < actual.Height; y++)
        {
            for (var x = 0; x < actual.Width; x++)
            {
                var (a, e) = (actual.GetPixel(x, y), expected.GetPixel(x, y));
                if (Math.Abs(a.Red - e.Red) > threshold || Math.Abs(a.Green - e.Green) > threshold || Math.Abs(a.Blue - e.Blue) > threshold) differing++;
            }
        }
        var share = (double)differing / (actual.Width * actual.Height);
        if (share > maxShare)
        {
            var failed = Path.Combine(Path.GetTempPath(), "jourfin-render-failures", name + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(failed)!);
            using (var file = File.Create(failed)) actual.Encode(file, SKEncodedImageFormat.Png, 100);
            Assert.Fail($"{name}: {share:P2} of the pixels differ from the reference (allowed {maxShare:P0}); the render is at {failed}.");
        }
    }
}
