using System.Collections.Concurrent;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using Jourfin.Media;
using Jourfin.Rendering.Pages;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Application.Media;

/// <summary>
/// The pictures the renderer draws (T02, T03): thumbnails from the cache where they are large enough, the original where
/// a frame needs more (print), and stills of videos and motion clips decoded by ffmpeg and cached by hash, time and
/// size. Decoded pictures are kept in memory up to a budget, the least recently used going first.
/// </summary>
/// <param name="workspace">The open project, for originals and assets.</param>
/// <param name="cache">The local cache.</param>
/// <param name="decoder">ffmpeg for stills; without it a video shows its poster thumbnail.</param>
public sealed class MediaPictures(ProjectWorkspace workspace, IMediaCache cache, IVideoDecoder? decoder = null) : IMediaImages, IDisposable
{
    private const long Budget = 512L * 1024 * 1024;
    private readonly ConcurrentDictionary<(ContentHash, long, int), (SKImage Image, long Used)> images = [];
    private readonly Lock gate = new();
    private long bytes;
    private long tick;

    /// <inheritdoc />
    public SKImage? Image(MediaItem item, int longestSide, Duration? still = null)
    {
        var size = Bucket(item, longestSide);
        var key = (item.Hash, still is { } s ? (long)s.TotalMilliseconds : -1, size);
        if (images.TryGetValue(key, out var known))
        {
            images[key] = (known.Image, Interlocked.Increment(ref tick));
            return known.Image;
        }
        var image = still is { } at ? Still(item, at, size) : Picture(item, size);
        if (image is null) return null;
        Remember(key, image);
        return image;
    }

    /// <summary>The sizes pictures are made in: the thumbnails, then the original's own size.</summary>
    private static int Bucket(MediaItem item, int longestSide)
    {
        foreach (var size in Thumbnails.Sizes)
        {
            if (longestSide <= size) return size;
        }
        return Math.Max(Thumbnails.Sizes[^1], Math.Max(item.Width, item.Height));
    }

    private SKImage? Picture(MediaItem item, int size)
    {
        if (size <= Thumbnails.Sizes[^1] || item.Kind == MediaKind.Video)
        {
            var thumbnail = Thumbnails.Sizes.Where(s => s >= size).Append(Thumbnails.Sizes[^1]).First();
            if (cache.HasThumbnail(item.Hash, thumbnail)) return SKImage.FromEncodedData(cache.ThumbnailPath(item.Hash, thumbnail));
            if (item.Kind == MediaKind.Video) return null;
        }
        using var original = workspace.OpenOriginalAsync(item).GetAwaiter().GetResult();
        if (original is null)
        {
            // The original is gone (a moved folder): the largest thumbnail is better than nothing.
            var largest = Thumbnails.Sizes[^1];
            return cache.HasThumbnail(item.Hash, largest) ? SKImage.FromEncodedData(cache.ThumbnailPath(item.Hash, largest)) : null;
        }
        using var codec = SKCodec.Create(original);
        if (codec is null) return null;
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null) return null;
        var orientation = (int)codec.EncodedOrigin;
        using var upright = orientation is > 1 and <= 8 ? Thumbnails.Orient(bitmap, orientation) : bitmap.Copy();
        return SKImage.FromBitmap(upright);
    }

    private SKImage? Still(MediaItem item, Duration at, int size)
    {
        var clip = item.Motion?.Hash ?? item.Hash;
        var path = cache.StillPath(clip, at, size);
        if (File.Exists(path)) return SKImage.FromEncodedData(path);
        if (decoder is null || LocalClip(item) is not { } file) return item.Motion is null ? Picture(item, Thumbnails.Sizes[^1]) : Picture(item, size);
        try
        {
            var frame = decoder.FrameAtAsync(file, at, size, CancellationToken.None).GetAwaiter().GetResult();
            var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var image = SKImage.FromPixelCopy(info, frame.Rgba.Span);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllBytes(temp, png.ToArray());
            File.Move(temp, path, overwrite: true);
            return SKImage.FromEncodedData(path);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return null;
        }
    }

    /// <summary>A file ffmpeg can read with the video or the motion clip: the linked original, or a copy in the cache.</summary>
    private string? LocalClip(MediaItem item)
    {
        var hash = item.Motion?.Hash ?? item.Hash;
        var copy = cache.ClipPath(hash);
        if (File.Exists(copy)) return copy;
        if (item.Motion is null && workspace.Document.Sources.FirstOrDefault(s => s.Id == item.Source) is { Root: { } root } && item.SourceRef is { } relative)
        {
            var linked = Path.GetFullPath(Path.Combine(root, relative));
            if (File.Exists(linked)) return linked;
        }
        using var stream = item.Motion is null ? workspace.OpenOriginalAsync(item).GetAwaiter().GetResult() : workspace.OpenAssetAsync(hash).GetAwaiter().GetResult();
        if (stream is null) return null;
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        var temp = copy + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        using (var file = File.Create(temp)) stream.CopyTo(file);
        File.Move(temp, copy, overwrite: true);
        return copy;
    }

    private void Remember((ContentHash, long, int) key, SKImage image)
    {
        images[key] = (image, Interlocked.Increment(ref tick));
        lock (gate)
        {
            bytes += (long)image.Width * image.Height * 4;
            while (bytes > Budget && images.Count > 1)
            {
                var oldest = images.MinBy(p => p.Value.Used);
                if (!images.TryRemove(oldest.Key, out var gone)) break;
                bytes -= (long)gone.Image.Width * gone.Image.Height * 4;
                // A picture handed out a moment ago may still be drawn; it is left to the collector instead of disposed here.
            }
        }
    }

    /// <summary>Forgets the decoded pictures.</summary>
    public void Dispose()
    {
        foreach (var (_, value) in images) value.Image.Dispose();
        images.Clear();
    }
}
