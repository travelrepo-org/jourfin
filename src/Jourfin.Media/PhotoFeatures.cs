using System.Numerics;
using SkiaSharp;

namespace Jourfin.Media;

/// <summary>What the suggestion scoring reads from a photo's thumbnail (MEDIA_SOURCES.md §5): how sharp it is and a hash to find near-duplicates.</summary>
/// <param name="Sharpness">The variance of the Laplacian of the grey image, about 0 (blurred) to several thousand (crisp).</param>
/// <param name="Hash">A 64-bit difference hash; near-duplicates differ in few bits.</param>
public readonly record struct PhotoFeatures(double Sharpness, ulong Hash)
{
    /// <summary>How many bits two hashes differ in.</summary>
    /// <param name="other">The other photo's features.</param>
    public int Distance(PhotoFeatures other) => BitOperations.PopCount(Hash ^ other.Hash);

    /// <summary>Near-duplicates: at most 6 of 64 bits differ.</summary>
    /// <param name="other">The other photo's features.</param>
    public bool LooksLike(PhotoFeatures other) => Distance(other) <= 6;

    /// <summary>The features of an encoded thumbnail, or null when it cannot be decoded.</summary>
    /// <param name="encoded">The thumbnail's bytes.</param>
    public static PhotoFeatures? Of(byte[] encoded)
    {
        using var bitmap = SKBitmap.Decode(encoded);
        return bitmap is null ? null : Of(bitmap);
    }

    /// <summary>The features of a picture: sharpness on a 256-pixel copy, the hash on a 9 × 8 copy.</summary>
    /// <param name="bitmap">The picture.</param>
    public static PhotoFeatures Of(SKBitmap bitmap)
    {
        static double[,] Grey(SKBitmap source, int width, int height)
        {
            using var small = source.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            var grey = new double[width, height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var c = small.GetPixel(x, y);
                    grey[x, y] = 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
                }
            }
            return grey;
        }

        var scale = 256.0 / Math.Max(bitmap.Width, bitmap.Height);
        var (w, h) = (Math.Max(3, (int)Math.Round(bitmap.Width * scale)), Math.Max(3, (int)Math.Round(bitmap.Height * scale)));
        var g = Grey(bitmap, w, h);
        double sum = 0, squares = 0;
        var n = 0;
        for (var y = 1; y < h - 1; y++)
        {
            for (var x = 1; x < w - 1; x++)
            {
                var laplacian = g[x - 1, y] + g[x + 1, y] + g[x, y - 1] + g[x, y + 1] - 4 * g[x, y];
                sum += laplacian;
                squares += laplacian * laplacian;
                n++;
            }
        }
        var mean = sum / n;
        var sharpness = squares / n - mean * mean;

        var d = Grey(bitmap, 9, 8);
        ulong hash = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                hash = (hash << 1) | (d[x, y] < d[x + 1, y] ? 1UL : 0UL);
            }
        }
        return new PhotoFeatures(sharpness, hash);
    }
}
