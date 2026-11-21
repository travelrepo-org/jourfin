using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Jourfin.Tests.Media;

/// <summary>
/// Tiny generated JPEGs with the EXIF a camera or phone writes: capture time with or without its offset, make and
/// model, orientation and GPS. Places come from tests/example-data.yaml; nothing is a real photo.
/// </summary>
public static class SyntheticPhoto
{
    public sealed record Exif(
        DateTime? Taken = null, string? Offset = null, string? Make = null, string? Model = null, int Orientation = 1,
        double? Latitude = null, double? Longitude = null, double? Altitude = null);

    /// <summary>A JPEG of one colour with a stripe (so orientation can be checked) and the given EXIF.</summary>
    public static byte[] Jpeg(int width, int height, SKColor color, Exif? exif = null)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.DrawRect(0, 0, Math.Max(1, width / 4), height, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = data.ToArray();
        return exif is null ? jpeg : Insert(jpeg, App1(exif));
    }

    public static string Write(string folder, string name, byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Insert(byte[] jpeg, byte[] app1)
    {
        // After SOI (FF D8), before everything else.
        var result = new byte[jpeg.Length + app1.Length];
        jpeg.AsSpan(0, 2).CopyTo(result);
        app1.CopyTo(result, 2);
        jpeg.AsSpan(2).CopyTo(result.AsSpan(2 + app1.Length));
        return result;
    }

    private sealed class Ifd
    {
        public List<(ushort Tag, ushort Type, uint Count, byte[] Value)> Entries { get; } = [];

        public void Ascii(ushort tag, string text) => Entries.Add((tag, 2, (uint)(text.Length + 1), [.. Encoding.ASCII.GetBytes(text), 0]));

        public void Short(ushort tag, ushort value) => Entries.Add((tag, 3, 1, BitConverter.GetBytes(value)));

        public void Long(ushort tag, uint value) => Entries.Add((tag, 4, 1, BitConverter.GetBytes(value)));

        public void Byte(ushort tag, byte value) => Entries.Add((tag, 1, 1, [value]));

        public void Rationals(ushort tag, params (uint N, uint D)[] values)
        {
            var bytes = new byte[values.Length * 8];
            for (var i = 0; i < values.Length; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 8), values[i].N);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 8 + 4), values[i].D);
            }
            Entries.Add((tag, 5, (uint)values.Length, bytes));
        }

        public int Size => 2 + Entries.Count * 12 + 4 + Entries.Where(e => e.Value.Length > 4).Sum(e => e.Value.Length + (e.Value.Length & 1));

        /// <summary>Writes the IFD at <paramref name="at"/> (an offset from the TIFF header); returns the bytes.</summary>
        public byte[] Write(int at, uint next = 0)
        {
            var sorted = Entries.OrderBy(e => e.Tag).ToList();
            var bytes = new byte[Size];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)sorted.Count);
            var data = 2 + sorted.Count * 12 + 4;
            for (var i = 0; i < sorted.Count; i++)
            {
                var (tag, type, count, value) = sorted[i];
                var o = 2 + i * 12;
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(o), tag);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(o + 2), type);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(o + 4), count);
                if (value.Length <= 4)
                {
                    value.CopyTo(bytes, o + 8);
                }
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(o + 8), (uint)(at + data));
                    value.CopyTo(bytes, data);
                    data += value.Length + (value.Length & 1);
                }
            }
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(2 + sorted.Count * 12), next);
            return bytes;
        }
    }

    private static (uint, uint) Rational(double v, uint denominator = 10000) => ((uint)Math.Round(Math.Abs(v) * denominator), denominator);

    private static byte[] App1(Exif exif)
    {
        var ifd0 = new Ifd();
        var sub = new Ifd();
        var gps = new Ifd();
        if (exif.Make is { } make) ifd0.Ascii(0x010F, make);
        if (exif.Model is { } model) ifd0.Ascii(0x0110, model);
        ifd0.Short(0x0112, (ushort)exif.Orientation);
        if (exif.Taken is { } t) sub.Ascii(0x9003, t.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        if (exif.Offset is { } offset) sub.Ascii(0x9011, offset);
        var hasGps = exif.Latitude is not null && exif.Longitude is not null;
        if (hasGps)
        {
            var (lat, lon) = (exif.Latitude!.Value, exif.Longitude!.Value);
            gps.Entries.Add((0x0000, 1, 4, [2, 3, 0, 0]));
            gps.Ascii(0x0001, lat >= 0 ? "N" : "S");
            gps.Rationals(0x0002, Dms(lat));
            gps.Ascii(0x0003, lon >= 0 ? "E" : "W");
            gps.Rationals(0x0004, Dms(lon));
            if (exif.Altitude is { } alt)
            {
                gps.Byte(0x0005, (byte)(alt < 0 ? 1 : 0));
                gps.Rationals(0x0006, Rational(alt, 10));
            }
        }
        // Pointers to the sub-IFDs, with placeholder values fixed below.
        ifd0.Long(0x8769, 0);
        if (hasGps) ifd0.Long(0x8825, 0);
        const int header = 8;
        var subAt = header + ifd0.Size;
        var gpsAt = subAt + sub.Size;
        ifd0.Entries[ifd0.Entries.FindIndex(e => e.Tag == 0x8769)] = (0x8769, 4, 1, BitConverter.GetBytes((uint)subAt));
        if (hasGps) ifd0.Entries[ifd0.Entries.FindIndex(e => e.Tag == 0x8825)] = (0x8825, 4, 1, BitConverter.GetBytes((uint)gpsAt));
        var tiff = new List<byte>(Encoding.ASCII.GetBytes("II"));
        tiff.AddRange(BitConverter.GetBytes((ushort)42));
        tiff.AddRange(BitConverter.GetBytes((uint)header));
        tiff.AddRange(ifd0.Write(header));
        tiff.AddRange(sub.Write(subAt));
        if (hasGps) tiff.AddRange(gps.Write(gpsAt));
        var payload = Encoding.ASCII.GetBytes("Exif\0\0").Concat(tiff).ToArray();
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return segment;
    }

    private static (uint, uint)[] Dms(double value)
    {
        var v = Math.Abs(value);
        var d = Math.Floor(v);
        var m = Math.Floor((v - d) * 60);
        var s = (v - d - m / 60) * 3600;
        return [((uint)d, 1), ((uint)m, 1), Rational(s, 1000)];
    }
}
