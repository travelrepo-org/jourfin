using SkiaSharp;

namespace Jourfin.Media;

/// <summary>
/// Small JPEG previews of photos for grids and the inspector, upright by their EXIF orientation. The cache keeps
/// them; the project never does (docs/tasks/0.2/T02). Formats Skia cannot decode (HEIC on Linux, videos) return
/// null here; T03 adds them through ffmpeg.
/// </summary>
public static class Thumbnails
{
    /// <summary>The two sizes kept, by their longest side in pixels.</summary>
    public static readonly int[] Sizes = [256, 1024];

    /// <summary>A JPEG of the image with its longest side at most <paramref name="longestSide"/>, or null when it cannot be decoded.</summary>
    /// <param name="original">The original file.</param>
    /// <param name="longestSide">The longest side in pixels.</param>
    /// <param name="orientation">The EXIF orientation, 1 to 8.</param>
    public static byte[]? Make(Stream original, int longestSide, int orientation = 1)
    {
        using var data = SKData.Create(original);
        if (data is null) return null;
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;
        var info = codec.Info;
        // Decode at a reduced scale where the codec can, which makes large JPEGs fast.
        var scale = Math.Min(1f, (float)longestSide / Math.Max(info.Width, info.Height));
        var size = codec.GetScaledDimensions(Math.Max(scale, 1f / 8));
        using var decoded = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var result = codec.GetPixels(decoded.Info, decoded.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
        var factor = Math.Min(1.0, (double)longestSide / Math.Max(size.Width, size.Height));
        var (w, h) = (Math.Max(1, (int)Math.Round(size.Width * factor)), Math.Max(1, (int)Math.Round(size.Height * factor)));
        using var resized = decoded.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell)) ?? decoded;
        using var upright = Orient(resized, orientation);
        using var image = SKImage.FromBitmap(upright);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 82);
        return jpeg?.ToArray();
    }

    /// <summary>The bitmap turned and mirrored so that it shows upright for an EXIF orientation.</summary>
    /// <param name="bitmap">The decoded image as stored.</param>
    /// <param name="orientation">1 to 8.</param>
    public static SKBitmap Orient(SKBitmap bitmap, int orientation)
    {
        var swap = orientation >= 5;
        var result = new SKBitmap(new SKImageInfo(swap ? bitmap.Height : bitmap.Width, swap ? bitmap.Width : bitmap.Height, bitmap.ColorType, bitmap.AlphaType));
        using var canvas = new SKCanvas(result);
        var (w, h) = ((float)bitmap.Width, (float)bitmap.Height);
        // x' = a·x + b·y + c, y' = d·x + e·y + f, for each EXIF orientation.
        var (ma, mb, mc, md, me, mf) = orientation switch
        {
            2 => (-1f, 0f, w, 0f, 1f, 0f),
            3 => (-1f, 0f, w, 0f, -1f, h),
            4 => (1f, 0f, 0f, 0f, -1f, h),
            5 => (0f, 1f, 0f, 1f, 0f, 0f),
            6 => (0f, -1f, h, 1f, 0f, 0f),
            7 => (0f, -1f, h, -1f, 0f, w),
            8 => (0f, 1f, 0f, -1f, 0f, w),
            _ => (1f, 0f, 0f, 0f, 1f, 0f),
        };
        canvas.SetMatrix(new SKMatrix(ma, mb, mc, md, me, mf, 0, 0, 1));
        canvas.DrawBitmap(bitmap, 0, 0);
        return result;
    }
}
