using System.Text;
using System.Text.RegularExpressions;

namespace Jourfin.Media;

/// <summary>
/// The video inside a motion photo (docs/VIDEO_AND_360.md §1): Google and Samsung phones append an MP4 to the
/// JPEG or HEIC and describe it in XMP (<c>GCamera:MicroVideoOffset</c>, or a <c>Container:Directory</c> item with
/// the semantic <c>MotionPhoto</c> and its length). Older Samsung files only append it after a
/// <c>MotionPhoto_Data</c> marker. The photo stays as it is; the clip becomes the item's motion clip.
/// </summary>
public static partial class MotionPhotos
{
    /// <summary>Where the embedded video starts and how long it is, or null when the file is no motion photo.</summary>
    /// <param name="file">The whole photo file.</param>
    public static (int Offset, int Length)? Find(ReadOnlySpan<byte> file)
    {
        var head = Encoding.UTF8.GetString(file[..Math.Min(file.Length, 256 * 1024)]);
        // Container:Directory, the current form: the item with the MotionPhoto semantic and its length, at the end of the file.
        foreach (Match item in ContainerItem().Matches(head))
        {
            if (item.Value.Contains("MotionPhoto", StringComparison.Ordinal) && LengthAttribute().Match(item.Value) is { Success: true } length && int.TryParse(length.Groups[1].Value, out var n) && n > 0 && n < file.Length)
            {
                return Check(file, file.Length - n, n);
            }
        }
        // GCamera:MicroVideoOffset, the older Google form: the distance of the video from the end of the file.
        if (MicroVideoOffset().Match(head) is { Success: true } micro && int.TryParse(micro.Groups[1].Success ? micro.Groups[1].Value : micro.Groups[2].Value, out var offset) && offset > 0 && offset < file.Length)
        {
            return Check(file, file.Length - offset, offset);
        }
        // Samsung: the clip follows a marker.
        var marker = file.IndexOf("MotionPhoto_Data"u8);
        if (marker > 0) return Check(file, marker + 16, file.Length - marker - 16);
        return null;
    }

    /// <summary>Where in the clip the photo was taken, when the file says (<c>GCamera:MotionPhotoPresentationTimestampUs</c>).</summary>
    /// <param name="file">The whole photo file.</param>
    public static NodaTime.Duration? StillTime(ReadOnlySpan<byte> file)
    {
        var head = Encoding.UTF8.GetString(file[..Math.Min(file.Length, 256 * 1024)]);
        return PresentationTimestamp().Match(head) is { Success: true } m && long.TryParse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var us) && us >= 0
            ? NodaTime.Duration.FromTicks(us * 10)
            : null;
    }

    [GeneratedRegex(@"(?:GCamera:MotionPhotoPresentationTimestampUs|GCamera:MicroVideoPresentationTimestampUs)=""(-?\d+)""|<GCamera:MotionPhotoPresentationTimestampUs>(-?\d+)<")]
    private static partial Regex PresentationTimestamp();

    private static (int, int)? Check(ReadOnlySpan<byte> file, int offset, int length) =>
        offset > 0 && length > 16 && offset + length <= file.Length && file.Slice(offset + 4, 4).SequenceEqual("ftyp"u8) ? (offset, length) : null;

    [GeneratedRegex(@"<Container:Item\b[^>]*>|<rdf:li\b[^>]*Item:Semantic=""MotionPhoto""[^>]*>", RegexOptions.Singleline)]
    private static partial Regex ContainerItem();

    [GeneratedRegex(@"Item:Length=""(\d+)""")]
    private static partial Regex LengthAttribute();

    [GeneratedRegex(@"GCamera:MicroVideoOffset=""(\d+)""|<GCamera:MicroVideoOffset>(\d+)<")]
    private static partial Regex MicroVideoOffset();
}
