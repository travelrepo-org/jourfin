using Jourfin.Core.Model;
using Jourfin.Rendering.Pages;
using SkiaSharp;

namespace Jourfin.Mcp;

/// <summary>
/// Pictures of library items for an assistant (<c>view_media</c>): one at up to 1024 pixels, or a contact sheet of
/// up to 16 tiles of 256 pixels, each labelled with its number and the start of its id. Made from the local
/// thumbnails only; an item without one shows as an empty tile saying so.
/// </summary>
public static class ContactSheet
{
    /// <summary>The PNG.</summary>
    /// <param name="items">The items, 1 to 16.</param>
    /// <param name="thumbnail">The path of an item's thumbnail, or null.</param>
    public static byte[] Render(IReadOnlyList<MediaItem> items, Func<MediaItem, string?> thumbnail)
    {
        var single = items.Count == 1;
        var tile = single ? 1024 : 256;
        var columns = single ? 1 : (int)Math.Ceiling(Math.Sqrt(items.Count));
        var rows = (int)Math.Ceiling(items.Count / (double)columns);
        const int Gap = 8;
        const int Label = 22;
        var width = columns * tile + (columns + 1) * Gap;
        var height = rows * (tile + Label) + (rows + 1) * Gap;
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xF3, 0xF5, 0xF6));
        var (face, _) = FontLibrary.Default.Resolve("Plus Jakarta Sans", 600);
        using var ink = new SKPaint { Color = new SKColor(0x0F, 0x2A, 0x3D), IsAntialias = true };
        using var empty = new SKPaint { Color = new SKColor(0xDD, 0xE3, 0xE7) };
        for (var i = 0; i < items.Count; i++)
        {
            var (x, y) = (Gap + i % columns * (tile + Gap), Gap + i / columns * (tile + Label + Gap));
            var frame = SKRect.Create(x, y, tile, tile);
            using var bitmap = thumbnail(items[i]) is { } path && File.Exists(path) ? SKBitmap.Decode(path) : null;
            if (bitmap is null)
            {
                canvas.DrawRect(frame, empty);
                using var none = new TextLayout("no preview yet", face, 14, tile, 1.2f);
                none.Draw(canvas, frame, 0.5f, 0.5f, ink);
            }
            else
            {
                // The whole picture, letterboxed, so nothing the assistant judges is cut off.
                var scale = Math.Min(tile / (float)bitmap.Width, tile / (float)bitmap.Height);
                var (w, h) = (bitmap.Width * scale, bitmap.Height * scale);
                using var image = SKImage.FromBitmap(bitmap);
                canvas.DrawImage(image, SKRect.Create(x + (tile - w) / 2, y + (tile - h) / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }
            var label = single ? items[i].Name : $"{i + 1}  {items[i].Id.Value.ToString()[..8]}";
            using var text = new TextLayout(label, face, 13, tile, 1.2f);
            text.Draw(canvas, SKRect.Create(x, y + tile + 3, tile, Label), 0, 0, ink);
        }
        using var snapshot = surface.Snapshot();
        using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
