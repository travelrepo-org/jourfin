using System.Buffers.Binary;
using NodaTime;

namespace Jourfin.Geo.Recordings;

/// <summary>
/// FIT, decoded by Jourfin itself from the documented record layout (no FIT SDK): <c>file_id</c> for the device,
/// <c>record</c> for time, position and altitude, <c>session</c> for the sport. Little and big endian definitions and
/// compressed timestamp headers are read; developer fields and every other message are skipped and stay in the
/// original file.
/// </summary>
public sealed class FitReader : IRecordingReader
{
    private static readonly Instant Epoch = Instant.FromUtc(1989, 12, 31, 0, 0);
    private const double Semicircles = 180.0 / 2147483648.0;

    /// <inheritdoc />
    public string Format => "fit";

    /// <inheritdoc />
    public bool CanRead(string name, ReadOnlySpan<byte> head) =>
        head.Length >= 12 && head[8] == (byte)'.' && head[9] == (byte)'F' && head[10] == (byte)'I' && head[11] == (byte)'T';

    /// <inheritdoc />
    public RecordingData Read(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var file = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        if (file.Length < 12 || !CanRead("", file)) throw new RecordingFormatException("Not a FIT file.");
        int headerSize = file[0];
        var dataSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(file[4..]);
        if (headerSize < 12 || headerSize + dataSize > file.Length) throw new RecordingFormatException("The FIT file is cut off.");
        var data = file.Slice(headerSize, dataSize);

        var definitions = new Definition?[16];
        var points = new List<GeoSample>();
        string? device = null, sport = null;
        uint lastTimestamp = 0;
        var at = 0;
        while (at < data.Length)
        {
            var header = data[at++];
            if ((header & 0x80) != 0)
            {
                // Compressed timestamp header: a data message whose time is the last one plus a 5-bit offset.
                var local = (header >> 5) & 0x03;
                var offset = (uint)(header & 0x1F);
                var time = (lastTimestamp & ~0x1Fu) + offset;
                if (offset < (lastTimestamp & 0x1F)) time += 0x20;
                lastTimestamp = time;
                var definition = definitions[local] ?? throw new RecordingFormatException("A message without definition.");
                at += Message(data[at..], definition, time, points, ref device, ref sport, ref lastTimestamp);
                continue;
            }
            var type = header & 0x0F;
            if ((header & 0x40) != 0)
            {
                // Definition message.
                if (at + 5 > data.Length) break;
                var big = data[at + 1] == 1;
                var global = big ? BinaryPrimitives.ReadUInt16BigEndian(data[(at + 2)..]) : BinaryPrimitives.ReadUInt16LittleEndian(data[(at + 2)..]);
                int count = data[at + 4];
                at += 5;
                var fields = new List<(byte Number, byte Size, byte Type)>();
                for (var i = 0; i < count && at + 3 <= data.Length; i++, at += 3) fields.Add((data[at], data[at + 1], data[at + 2]));
                var developerSize = 0;
                if ((header & 0x20) != 0 && at < data.Length)
                {
                    int developerFields = data[at++];
                    for (var i = 0; i < developerFields && at + 3 <= data.Length; i++, at += 3) developerSize += data[at + 1];
                }
                definitions[type] = new Definition(global, big, fields, developerSize);
            }
            else
            {
                var definition = definitions[type] ?? throw new RecordingFormatException("A message without definition.");
                at += Message(data[at..], definition, null, points, ref device, ref sport, ref lastTimestamp);
            }
        }
        return new RecordingData(Format, sport, device, points.Count == 0 ? [] : [points], [], []);
    }

    private sealed record Definition(ushort Global, bool BigEndian, List<(byte Number, byte Size, byte Type)> Fields, int DeveloperSize)
    {
        public int Size => Fields.Sum(f => f.Size) + DeveloperSize;
    }

    private static int Message(ReadOnlySpan<byte> data, Definition d, uint? compressedTime, List<GeoSample> points, ref string? device, ref string? sport, ref uint lastTimestamp)
    {
        if (d.Size > data.Length) return data.Length;
        var values = new Dictionary<byte, long>();
        var at = 0;
        foreach (var (number, size, type) in d.Fields)
        {
            var field = data.Slice(at, size);
            at += size;
            if (Read(field, type, d.BigEndian) is { } value) values[number] = value;
        }
        switch (d.Global)
        {
            case 0: // file_id
                if (values.TryGetValue(1, out var manufacturer)) device = Manufacturer(manufacturer) + (values.TryGetValue(2, out var product) ? " " + product : "");
                break;
            case 18: // session
                if (values.TryGetValue(5, out var s)) sport = Sport(s);
                break;
            case 20: // record
                uint time;
                if (values.TryGetValue(253, out var ts)) time = lastTimestamp = (uint)ts;
                else if (compressedTime is { } c) time = c;
                else break;
                if (!values.TryGetValue(0, out var lat) || !values.TryGetValue(1, out var lon)) break;
                double? altitude = values.TryGetValue(78, out var enhanced) ? enhanced / 5.0 - 500 : values.TryGetValue(2, out var alt) ? alt / 5.0 - 500 : null;
                var latitude = lat * Semicircles;
                var longitude = lon * Semicircles;
                if (Xml.Valid(latitude, longitude)) points.Add(new GeoSample(Epoch + Duration.FromSeconds(time), latitude, longitude, altitude));
                break;
        }
        if (values.TryGetValue(253, out var timestamp) && d.Global != 20) lastTimestamp = (uint)timestamp;
        return d.Size;
    }

    /// <summary>A field's value, or null when it holds the format's "invalid" value or a type Jourfin does not use.</summary>
    private static long? Read(ReadOnlySpan<byte> field, byte type, bool big) => (type & 0x1F) switch
    {
        0x00 or 0x02 or 0x0A when field.Length >= 1 => field[0] == 0xFF ? null : field[0],                                   // enum, uint8, uint8z
        0x01 when field.Length >= 1 => field[0] == 0x7F ? null : (sbyte)field[0],                                           // sint8
        0x03 when field.Length >= 2 => (short)U16(field, big) is var v && v == short.MaxValue ? null : v,                    // sint16
        0x04 or 0x0B when field.Length >= 2 => U16(field, big) is var v && (v == 0xFFFF || (type & 0x1F) == 0x0B && v == 0) ? null : v, // uint16, uint16z
        0x05 when field.Length >= 4 => (int)U32(field, big) is var v && v == int.MaxValue ? null : v,                        // sint32
        0x06 or 0x0C when field.Length >= 4 => U32(field, big) is var v && (v == 0xFFFFFFFF || (type & 0x1F) == 0x0C && v == 0) ? null : v, // uint32, uint32z
        _ => null,
    };

    private static ushort U16(ReadOnlySpan<byte> b, bool big) => big ? BinaryPrimitives.ReadUInt16BigEndian(b) : BinaryPrimitives.ReadUInt16LittleEndian(b);

    private static uint U32(ReadOnlySpan<byte> b, bool big) => big ? BinaryPrimitives.ReadUInt32BigEndian(b) : BinaryPrimitives.ReadUInt32LittleEndian(b);

    private static string Manufacturer(long id) => id switch
    {
        1 => "Garmin",
        23 => "Suunto",
        32 => "Wahoo",
        69 => "Stages",
        89 => "Tacx",
        123 => "Polar",
        255 => "Development",
        265 => "Strava",
        294 => "Coros",
        _ => "FIT device " + id,
    };

    private static string? Sport(long id) => id switch
    {
        1 => "running",
        2 => "cycling",
        5 => "swimming",
        11 => "walking",
        17 => "hiking",
        _ => null,
    };
}
