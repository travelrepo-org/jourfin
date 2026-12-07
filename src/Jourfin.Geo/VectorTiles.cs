using System.Text;

namespace Jourfin.Geo;

/// <summary>What a vector tile feature is.</summary>
public enum VectorGeometry
{
    /// <summary>Points, such as place names.</summary>
    Point = 1,

    /// <summary>Lines, such as roads and rivers.</summary>
    Line = 2,

    /// <summary>Areas, such as water, parks and buildings.</summary>
    Polygon = 3,
}

/// <summary>A feature of a vector tile: its kind, its properties and its geometry in tile units (0 to the extent).</summary>
/// <param name="Geometry">Point, line or polygon.</param>
/// <param name="Properties">Its properties, such as <c>class: primary</c> or <c>name: 日光</c>.</param>
/// <param name="Parts">Its rings, lines or points, in tile units from the top left.</param>
public sealed record VectorFeature(VectorGeometry Geometry, IReadOnlyDictionary<string, object> Properties, IReadOnlyList<IReadOnlyList<(int X, int Y)>> Parts)
{
    /// <summary>A property as text, or null.</summary>
    /// <param name="key">The key.</param>
    public string? Text(string key) => Properties.TryGetValue(key, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;
}

/// <summary>A layer of a vector tile, such as <c>transportation</c>.</summary>
/// <param name="Name">The layer's name.</param>
/// <param name="Extent">The tile's size in its own units, usually 4096.</param>
/// <param name="Features">Its features.</param>
public sealed record VectorLayer(string Name, int Extent, IReadOnlyList<VectorFeature> Features);

/// <summary>
/// A Mapbox Vector Tile (version 2), as OpenFreeMap serves them in the OpenMapTiles schema: layers of features with
/// properties and geometry. Read with a small protocol buffer reader; nothing here goes online.
/// </summary>
/// <param name="Layers">The layers by name.</param>
public sealed record VectorTile(IReadOnlyDictionary<string, VectorLayer> Layers)
{
    /// <summary>Reads a tile; gzip-compressed bytes are unpacked first.</summary>
    /// <param name="bytes">The tile's bytes.</param>
    public static VectorTile Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var input = new System.IO.Compression.GZipStream(new MemoryStream(bytes.ToArray()), System.IO.Compression.CompressionMode.Decompress);
            using var output = new MemoryStream();
            input.CopyTo(output);
            return Read(output.ToArray());
        }
        var layers = new Dictionary<string, VectorLayer>(StringComparer.Ordinal);
        var reader = new Proto(bytes.ToArray());
        while (reader.Next(out var field, out var wire))
        {
            if (field == 3 && wire == 2)
            {
                var layer = ReadLayer(reader.Bytes());
                layers[layer.Name] = layer;
            }
            else reader.Skip(wire);
        }
        return new VectorTile(layers);
    }

    private static VectorLayer ReadLayer(byte[] bytes)
    {
        var reader = new Proto(bytes);
        string name = "";
        var extent = 4096;
        var keys = new List<string>();
        var values = new List<object>();
        var raw = new List<byte[]>();
        while (reader.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (1, 2):
                    name = Encoding.UTF8.GetString(reader.Bytes());
                    break;
                case (2, 2):
                    raw.Add(reader.Bytes());
                    break;
                case (3, 2):
                    keys.Add(Encoding.UTF8.GetString(reader.Bytes()));
                    break;
                case (4, 2):
                    values.Add(ReadValue(reader.Bytes()));
                    break;
                case (5, 0):
                    extent = (int)reader.Varint();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }
        var features = new List<VectorFeature>(raw.Count);
        foreach (var f in raw)
        {
            if (ReadFeature(f, keys, values) is { } feature) features.Add(feature);
        }
        return new VectorLayer(name, extent, features);
    }

    private static object ReadValue(byte[] bytes)
    {
        var reader = new Proto(bytes);
        object value = "";
        while (reader.Next(out var field, out var wire))
        {
            value = (field, wire) switch
            {
                (1, 2) => Encoding.UTF8.GetString(reader.Bytes()),
                (2, 5) => (double)BitConverter.Int32BitsToSingle((int)reader.Fixed32()),
                (3, 1) => BitConverter.Int64BitsToDouble((long)reader.Fixed64()),
                (4, 0) => (long)reader.Varint(),
                (5, 0) => (long)reader.Varint(),
                (6, 0) => Proto.ZigZag(reader.Varint()),
                (7, 0) => reader.Varint() != 0,
                _ => Skip(reader, wire, value),
            };
        }
        return value;

        static object Skip(Proto reader, int wire, object value)
        {
            reader.Skip(wire);
            return value;
        }
    }

    private static VectorFeature? ReadFeature(byte[] bytes, List<string> keys, List<object> values)
    {
        var reader = new Proto(bytes);
        var properties = new Dictionary<string, object>(StringComparer.Ordinal);
        var type = 0;
        uint[] commands = [];
        while (reader.Next(out var field, out var wire))
        {
            switch (field, wire)
            {
                case (2, 2):
                    var tags = reader.Packed();
                    for (var i = 0; i + 1 < tags.Length; i += 2)
                    {
                        if (tags[i] < keys.Count && tags[i + 1] < values.Count) properties[keys[(int)tags[i]]] = values[(int)tags[i + 1]];
                    }
                    break;
                case (3, 0):
                    type = (int)reader.Varint();
                    break;
                case (4, 2):
                    commands = reader.Packed();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }
        if (type is < 1 or > 3) return null;
        return new VectorFeature((VectorGeometry)type, properties, Decode(commands));
    }

    /// <summary>The geometry commands: MoveTo (1), LineTo (2) and ClosePath (7) with zig-zag deltas.</summary>
    private static List<IReadOnlyList<(int, int)>> Decode(uint[] commands)
    {
        var parts = new List<IReadOnlyList<(int, int)>>();
        List<(int, int)>? current = null;
        int x = 0, y = 0;
        for (var i = 0; i < commands.Length;)
        {
            var command = commands[i] & 7;
            var count = (int)(commands[i] >> 3);
            i++;
            switch (command)
            {
                case 1:
                case 2:
                    for (var n = 0; n < count && i + 1 < commands.Length; n++)
                    {
                        x += (int)Proto.ZigZag(commands[i++]);
                        y += (int)Proto.ZigZag(commands[i++]);
                        if (command == 1 || current is null)
                        {
                            current = [];
                            parts.Add(current);
                        }
                        current.Add((x, y));
                    }
                    break;
                case 7:
                    if (current is { Count: > 0 }) current.Add(current[0]);
                    break;
                default:
                    return parts;
            }
        }
        return parts;
    }

    /// <summary>Just enough of the protocol buffer wire format for vector tiles.</summary>
    private sealed class Proto(byte[] data)
    {
        private int at;

        public bool Done => at >= data.Length;

        public bool Next(out int field, out int wire)
        {
            if (at >= data.Length)
            {
                (field, wire) = (0, 0);
                return false;
            }
            var key = Varint();
            (field, wire) = ((int)(key >> 3), (int)(key & 7));
            return true;
        }

        public ulong Varint()
        {
            ulong value = 0;
            for (var shift = 0; at < data.Length && shift < 64; shift += 7)
            {
                var b = data[at++];
                value |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
            }
            return value;
        }

        public static long ZigZag(ulong v) => (long)(v >> 1) ^ -(long)(v & 1);

        public static long ZigZag(uint v) => (v >> 1) ^ -(v & 1);

        public byte[] Bytes()
        {
            var length = (int)Varint();
            length = Math.Clamp(length, 0, data.Length - at);
            var bytes = data.AsSpan(at, length).ToArray();
            at += length;
            return bytes;
        }

        public uint[] Packed()
        {
            var inner = new Proto(Bytes());
            var list = new List<uint>();
            while (!inner.Done) list.Add((uint)inner.Varint());
            return [.. list];
        }

        public uint Fixed32()
        {
            var v = BitConverter.ToUInt32(data, at);
            at += 4;
            return v;
        }

        public ulong Fixed64()
        {
            var v = BitConverter.ToUInt64(data, at);
            at += 8;
            return v;
        }

        public void Skip(int wire)
        {
            switch (wire)
            {
                case 0:
                    Varint();
                    break;
                case 1:
                    at += 8;
                    break;
                case 2:
                    var length = (int)Varint();
                    at += length;
                    break;
                case 5:
                    at += 4;
                    break;
                default:
                    at = data.Length;
                    break;
            }
        }
    }
}

/// <summary>
/// Writes vector tiles: for tests and the stored test tiles, so reference renders of street maps need no server.
/// </summary>
public sealed class VectorTileWriter
{
    private readonly List<(string Name, List<(VectorGeometry Type, Dictionary<string, object> Props, List<List<(int X, int Y)>> Parts)> Features)> layers = [];

    /// <summary>Adds a feature to a layer, in tile units of an extent of 4096.</summary>
    /// <param name="layer">The layer's name.</param>
    /// <param name="type">Point, line or polygon.</param>
    /// <param name="properties">Its properties.</param>
    /// <param name="parts">Its parts; polygon rings are closed by the reader.</param>
    public VectorTileWriter Add(string layer, VectorGeometry type, Dictionary<string, object> properties, params List<(int X, int Y)>[] parts)
    {
        var l = layers.FirstOrDefault(x => x.Name == layer);
        if (l.Name is null)
        {
            l = (layer, []);
            layers.Add(l);
        }
        l.Features.Add((type, properties, [.. parts]));
        return this;
    }

    /// <summary>The tile's bytes.</summary>
    public byte[] ToBytes()
    {
        var tile = new MemoryStream();
        foreach (var (name, features) in layers)
        {
            var layer = new MemoryStream();
            Field(layer, 15, 0);
            Varint(layer, 2);
            Text(layer, 1, name);
            var keys = new List<string>();
            var values = new List<string>();
            foreach (var (type, props, parts) in features)
            {
                var feature = new MemoryStream();
                var tags = new List<uint>();
                foreach (var (k, v) in props)
                {
                    var value = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)!;
                    if (!keys.Contains(k)) keys.Add(k);
                    if (!values.Contains(value)) values.Add(value);
                    tags.Add((uint)keys.IndexOf(k));
                    tags.Add((uint)values.IndexOf(value));
                }
                Packed(feature, 2, tags);
                Field(feature, 3, 0);
                Varint(feature, (ulong)type);
                var commands = new List<uint>();
                int x = 0, y = 0;
                foreach (var part in parts)
                {
                    var points = type == VectorGeometry.Polygon && part.Count > 1 && part[0] == part[^1] ? part[..^1] : part;
                    commands.Add(1 | (1u << 3));
                    commands.Add(Zig(points[0].X - x));
                    commands.Add(Zig(points[0].Y - y));
                    (x, y) = points[0];
                    if (points.Count > 1)
                    {
                        commands.Add(2 | ((uint)(points.Count - 1) << 3));
                        foreach (var p in points.Skip(1))
                        {
                            commands.Add(Zig(p.X - x));
                            commands.Add(Zig(p.Y - y));
                            (x, y) = p;
                        }
                    }
                    if (type == VectorGeometry.Polygon) commands.Add(7 | (1u << 3));
                }
                Packed(feature, 4, commands);
                Bytes(layer, 2, feature.ToArray());
            }
            foreach (var k in keys) Text(layer, 3, k);
            foreach (var v in values)
            {
                var value = new MemoryStream();
                Text(value, 1, v);
                Bytes(layer, 4, value.ToArray());
            }
            Field(layer, 5, 0);
            Varint(layer, 4096);
            Bytes(tile, 3, layer.ToArray());
        }
        return tile.ToArray();

        static uint Zig(int v) => (uint)((v << 1) ^ (v >> 31));
    }

    private static void Field(Stream s, int field, int wire) => Varint(s, (ulong)((field << 3) | wire));

    private static void Varint(Stream s, ulong v)
    {
        while (v >= 0x80)
        {
            s.WriteByte((byte)(v | 0x80));
            v >>= 7;
        }
        s.WriteByte((byte)v);
    }

    private static void Bytes(Stream s, int field, byte[] bytes)
    {
        Field(s, field, 2);
        Varint(s, (ulong)bytes.Length);
        s.Write(bytes);
    }

    private static void Text(Stream s, int field, string text) => Bytes(s, field, Encoding.UTF8.GetBytes(text));

    private static void Packed(Stream s, int field, List<uint> values)
    {
        var inner = new MemoryStream();
        foreach (var v in values) Varint(inner, v);
        Bytes(s, field, inner.ToArray());
    }
}
