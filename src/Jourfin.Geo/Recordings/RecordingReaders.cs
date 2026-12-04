using System.Text;

namespace Jourfin.Geo.Recordings;

/// <summary>Reads one recording format (TRACKS.md §2.1). More can be registered with <see cref="RecordingReaders"/>.</summary>
public interface IRecordingReader
{
    /// <summary>The format's name in the project file, such as <c>gpx</c>.</summary>
    string Format { get; }

    /// <summary>Whether this reader takes a file, judged by its name and its first bytes.</summary>
    /// <param name="name">The file name.</param>
    /// <param name="head">Up to the first 64 KB.</param>
    bool CanRead(string name, ReadOnlySpan<byte> head);

    /// <summary>Reads the file.</summary>
    /// <param name="stream">The file, from its start.</param>
    /// <exception cref="RecordingFormatException">The file is not what the reader expects.</exception>
    RecordingData Read(Stream stream);
}

/// <summary>The readers, in the order they are asked; the first that takes a file reads it.</summary>
public sealed class RecordingReaders
{
    /// <summary>The built-in readers: FIT, GPX, TCX, KML/KMZ, the Dawarich ZIP, Google history, OwnTracks, GeoJSON.</summary>
    public static RecordingReaders Default { get; } = new([new FitReader(), new GpxReader(), new TcxReader(), new KmlReader(), new DawarichReader(), new GoogleHistoryReader(), new OwnTracksReader(), new GeoJsonReader()]);

    private readonly List<IRecordingReader> _readers;

    /// <summary>Readers in the order they are asked.</summary>
    /// <param name="readers">The readers.</param>
    public RecordingReaders(IEnumerable<IRecordingReader> readers) => _readers = [.. readers];

    /// <summary>A copy with one more reader, asked first.</summary>
    /// <param name="reader">The reader.</param>
    public RecordingReaders With(IRecordingReader reader) => new([reader, .. _readers]);

    /// <summary>The file name endings the readers take, for a file picker.</summary>
    public static IReadOnlyList<string> Extensions { get; } = ["gpx", "fit", "tcx", "kml", "kmz", "geojson", "json", "rec", "zip"];

    /// <summary>The reader for a file, or null when none takes it.</summary>
    /// <param name="name">The file name.</param>
    /// <param name="head">Its first bytes.</param>
    public IRecordingReader? For(string name, ReadOnlySpan<byte> head)
    {
        foreach (var reader in _readers)
        {
            if (reader.CanRead(name, head)) return reader;
        }
        return null;
    }

    /// <summary>Reads a file with the reader that takes it, or returns null when none does.</summary>
    /// <param name="name">The file name.</param>
    /// <param name="bytes">The whole file.</param>
    public RecordingData? Read(string name, byte[] bytes)
    {
        var reader = For(name, bytes.AsSpan(0, Math.Min(bytes.Length, 64 * 1024)));
        if (reader is null) return null;
        using var stream = new MemoryStream(bytes, writable: false);
        return reader.Read(stream);
    }
}

/// <summary>Looking at a file's first bytes.</summary>
internal static class Sniff
{
    public static bool Contains(ReadOnlySpan<byte> head, string text) => head.IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;

    public static bool IsZip(ReadOnlySpan<byte> head) => head.Length >= 4 && head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04;

    public static bool IsZip(Stream stream)
    {
        if (!stream.CanSeek) return false;
        Span<byte> head = stackalloc byte[4];
        var start = stream.Position;
        var read = stream.ReadAtLeast(head, 4, throwOnEndOfStream: false);
        stream.Position = start;
        return read == 4 && IsZip(head);
    }
}
