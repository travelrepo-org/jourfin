using System.Globalization;
using Jourfin.Core;
using Jourfin.Core.Model;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Iptc;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Png;
using MetadataExtractor.Formats.Xmp;
using NodaTime;
using NodaTime.Text;
using Directory = MetadataExtractor.Directory;

namespace Jourfin.Media;

/// <summary>
/// What a photo's file says about itself (docs/GEO.md §1–2): the camera's wall time and its offset when the camera
/// wrote one, the camera, GPS, size, orientation, caption and keywords. Nothing is guessed: what the file does not
/// say stays null.
/// </summary>
/// <param name="Width">Width in pixels as displayed (after orientation).</param>
/// <param name="Height">Height in pixels as displayed.</param>
/// <param name="Orientation">The EXIF orientation, 1 to 8; 1 when none.</param>
/// <param name="Wall">The capture time on the camera's clock.</param>
/// <param name="Offset">The offset the camera recorded with it (<c>OffsetTimeOriginal</c>), if any.</param>
/// <param name="Camera">Make and model, such as <c>Sony ILCE-7M4</c>.</param>
/// <param name="Serial">The camera's serial number, which tells two cameras of one model apart.</param>
/// <param name="Latitude">GPS latitude.</param>
/// <param name="Longitude">GPS longitude.</param>
/// <param name="Altitude">GPS altitude in metres.</param>
/// <param name="AccuracyMetres">GPS horizontal error, when recorded.</param>
/// <param name="Caption">Caption or description.</param>
/// <param name="Keywords">Keywords, which become tags.</param>
/// <param name="Rating">The XMP rating, 0 to 5.</param>
/// <param name="Panorama">Whether GPano says the image is an equirectangular panorama (360°).</param>
public sealed record MediaMetadata(
    int Width, int Height, int Orientation, LocalDateTime? Wall, Offset? Offset, string? Camera, string? Serial,
    double? Latitude, double? Longitude, double? Altitude, double? AccuracyMetres, string? Caption, IReadOnlyList<string> Keywords, int Rating, bool Panorama)
{
    /// <summary>Nothing known.</summary>
    public static readonly MediaMetadata Empty = new(0, 0, 1, null, null, null, null, null, null, null, null, null, [], 0, false);

    /// <summary>The capture time as the model keeps it: an instant when the camera recorded its offset; otherwise only the wall time, to be calibrated (GEO.md §3).</summary>
    public CaptureTime? Taken => Wall is not { } wall
        ? null
        : Offset is { } o
            ? new CaptureTime(wall, null, wall.WithOffset(o).ToInstant(), TimeConfidence.Exact, TimeBasis.Zoned, o)
            : new CaptureTime(wall, null, null, TimeConfidence.Hour, TimeBasis.LocalUncalibrated);

    /// <summary>The GPS position, measured, or null.</summary>
    public TimelinePosition? Position => Latitude is { } lat && Longitude is { } lon && (lat != 0 || lon != 0)
        ? new TimelinePosition(Math.Round(lat, 6), Math.Round(lon, 6), Altitude is { } a ? Math.Round(a, 1) : null, Provenance.Measured, AccuracyMetres ?? 10)
        : null;

    /// <summary>Reads what the file says; an unreadable file gives <see cref="Empty"/>.</summary>
    /// <param name="stream">The file, seekable or not.</param>
    public static MediaMetadata Read(Stream stream)
    {
        IReadOnlyList<Directory> dirs;
        try
        {
            dirs = ImageMetadataReader.ReadMetadata(stream);
        }
        catch (Exception e) when (e is ImageProcessingException or IOException or ArgumentException or NotSupportedException)
        {
            return Empty;
        }
        var ifd0 = dirs.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var gps = dirs.OfType<GpsDirectory>().FirstOrDefault();
        var xmp = dirs.OfType<XmpDirectory>().FirstOrDefault()?.GetXmpProperties() ?? new Dictionary<string, string>();
        var iptc = dirs.OfType<IptcDirectory>().FirstOrDefault();

        var orientation = ifd0?.TryGetInt32(ExifDirectoryBase.TagOrientation, out var o) == true && o is >= 1 and <= 8 ? o : 1;
        var (w, h) = Size(dirs, sub);
        if (orientation >= 5) (w, h) = (h, w);

        var wall = Time(sub?.GetString(ExifDirectoryBase.TagDateTimeOriginal) ?? sub?.GetString(ExifDirectoryBase.TagDateTimeDigitized) ?? ifd0?.GetString(ExifDirectoryBase.TagDateTime)
            ?? Xmp(xmp, "exif:DateTimeOriginal", "photoshop:DateCreated", "xmp:CreateDate"));
        if (wall is { } w0 && sub?.GetString(ExifDirectoryBase.TagSubsecondTimeOriginal) is { Length: > 0 } sub0 && int.TryParse(sub0[..Math.Min(3, sub0.Length)].PadRight(3, '0'), out var ms))
        {
            wall = w0.PlusMilliseconds(ms);
        }
        var offset = Zone(sub?.GetString(ExifDirectoryBase.TagTimeZoneOriginal) ?? sub?.GetString(ExifDirectoryBase.TagTimeZone));

        var make = ifd0?.GetString(ExifDirectoryBase.TagMake)?.Trim();
        var model = ifd0?.GetString(ExifDirectoryBase.TagModel)?.Trim();
        var camera = model is null ? make : make is null || model.StartsWith(make, StringComparison.OrdinalIgnoreCase) || model.Contains(make.Split(' ')[0], StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}";
        var serial = sub?.GetString(ExifDirectoryBase.TagBodySerialNumber) ?? Xmp(xmp, "aux:SerialNumber", "exifEX:BodySerialNumber");

        double? lat = null, lon = null, alt = null, accuracy = null;
        if (gps?.GetGeoLocation() is { IsZero: false } location)
        {
            (lat, lon) = (location.Latitude, location.Longitude);
            if (gps.TryGetRational(GpsDirectory.TagAltitude, out var a)) alt = (gps.TryGetInt32(GpsDirectory.TagAltitudeRef, out var r) && r == 1 ? -1 : 1) * a.ToDouble();
            if (gps.TryGetRational(GpsDirectory.TagHPositioningError, out var e)) accuracy = e.ToDouble();
        }

        var caption = Clean(ifd0?.GetString(ExifDirectoryBase.TagImageDescription)) ?? Clean(iptc?.GetString(IptcDirectory.TagCaption)) ?? Clean(Xmp(xmp, "dc:description[1]", "dc:description"));
        var keywords = (iptc?.GetStringArray(IptcDirectory.TagKeywords) ?? [])
            .Concat(xmp.Where(p => p.Key.StartsWith("dc:subject[", StringComparison.Ordinal)).Select(p => p.Value))
            .Select(k => k.Trim()).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var rating = int.TryParse(Xmp(xmp, "xmp:Rating"), out var rt) ? Math.Clamp(rt, 0, 5) : 0;
        var panorama = Xmp(xmp, "GPano:ProjectionType") is { } pt && pt.Equals("equirectangular", StringComparison.OrdinalIgnoreCase);
        return new MediaMetadata(w, h, orientation, wall, offset, camera, serial, lat, lon, alt, accuracy, caption, keywords, rating, panorama);
    }

    private static (int, int) Size(IReadOnlyList<Directory> dirs, ExifSubIfdDirectory? sub)
    {
        if (dirs.OfType<JpegDirectory>().FirstOrDefault() is { } jpeg && jpeg.TryGetInt32(JpegDirectory.TagImageWidth, out var jw) && jpeg.TryGetInt32(JpegDirectory.TagImageHeight, out var jh)) return (jw, jh);
        if (dirs.OfType<PngDirectory>().FirstOrDefault(d => d.GetPngChunkType() == PngChunkType.IHDR) is { } png && png.TryGetInt32(PngDirectory.TagImageWidth, out var pw) && png.TryGetInt32(PngDirectory.TagImageHeight, out var ph)) return (pw, ph);
        if (sub is not null && sub.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out var ew) && sub.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out var eh)) return (ew, eh);
        foreach (var d in dirs)
        {
            var width = d.Tags.FirstOrDefault(t => t.Name is "Image Width" or "Width");
            var height = d.Tags.FirstOrDefault(t => t.Name is "Image Height" or "Height");
            if (width is not null && height is not null && int.TryParse(width.Description?.Split(' ')[0], out var a) && int.TryParse(height.Description?.Split(' ')[0], out var b)) return (a, b);
        }
        return (0, 0);
    }

    private static LocalDateTime? Time(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith("0000", StringComparison.Ordinal)) return null;
        foreach (var pattern in new[] { "uuuu:MM:dd HH:mm:ss", "uuuu-MM-dd'T'HH:mm:ss", "uuuu-MM-dd'T'HH:mm", "uuuu-MM-dd HH:mm:ss" })
        {
            var parsed = LocalDateTimePattern.CreateWithInvariantCulture(pattern).Parse(text.Trim()[..Math.Min(text.Trim().Length, 19)]);
            if (parsed.Success) return parsed.Value;
        }
        return null;
    }

    private static Offset? Zone(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parsed = OffsetPattern.CreateWithInvariantCulture("+HH:mm").Parse(text.Trim());
        return parsed.Success ? parsed.Value : null;
    }

    private static string? Xmp(IDictionary<string, string> xmp, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (xmp.TryGetValue(k, out var v) && v.Length > 0) return v;
        }
        return null;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) || text.Trim() is "" or "OLYMPUS DIGITAL CAMERA" or "SONY DSC" ? null : text.Trim();

    /// <summary>For logs and tests.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Width}×{Height} {Wall} {Offset} {Camera} {Latitude},{Longitude}");
}
