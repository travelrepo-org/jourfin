using Jourfin.Core.Model;

namespace Jourfin.Media;

/// <summary>Which files Jourfin takes as photos and videos, by extension (docs/MEDIA_SOURCES.md §2).</summary>
public static class MediaTypes
{
    private static readonly Dictionary<string, (string Type, MediaKind Kind)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = ("image/jpeg", MediaKind.Photo),
        [".jpeg"] = ("image/jpeg", MediaKind.Photo),
        [".png"] = ("image/png", MediaKind.Photo),
        [".webp"] = ("image/webp", MediaKind.Photo),
        [".gif"] = ("image/gif", MediaKind.Photo),
        [".bmp"] = ("image/bmp", MediaKind.Photo),
        [".tif"] = ("image/tiff", MediaKind.Photo),
        [".tiff"] = ("image/tiff", MediaKind.Photo),
        [".heic"] = ("image/heic", MediaKind.Photo),
        [".heif"] = ("image/heif", MediaKind.Photo),
        [".avif"] = ("image/avif", MediaKind.Photo),
        [".mp4"] = ("video/mp4", MediaKind.Video),
        [".m4v"] = ("video/mp4", MediaKind.Video),
        [".mov"] = ("video/quicktime", MediaKind.Video),
        [".mkv"] = ("video/x-matroska", MediaKind.Video),
        [".webm"] = ("video/webm", MediaKind.Video),
        [".avi"] = ("video/x-msvideo", MediaKind.Video),
        [".mts"] = ("video/mp2t", MediaKind.Video),
    };

    /// <summary>Camera raw formats: imported through a sidecar JPEG or their embedded preview (MEDIA_SOURCES §2).</summary>
    public static readonly IReadOnlySet<string> Raw = new HashSet<string>([".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".raf", ".rw2", ".pef", ".srw"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Raw 360° files that must be exported from the camera's app first (VIDEO_AND_360.md §1).</summary>
    public static readonly IReadOnlySet<string> Raw360 = new HashSet<string>([".osv", ".insv", ".insp", ".360"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The media type and kind of a file name, or null when it is no photo or video.</summary>
    /// <param name="fileName">A file name or path.</param>
    public static (string Type, MediaKind Kind)? Of(string fileName) =>
        Known.TryGetValue(Path.GetExtension(fileName), out var t) ? t : null;

    /// <summary>Whether Jourfin imports a file of this name.</summary>
    /// <param name="fileName">A file name or path.</param>
    public static bool IsMedia(string fileName) => Of(fileName) is not null;
}
