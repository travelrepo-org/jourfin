using System.Text;

namespace Jourfin.Geo;

/// <summary>The geometry of a map layer.</summary>
public enum MapGeometry
{
    /// <summary>Single positions, such as populated places.</summary>
    Point = 1,

    /// <summary>Lines, such as rivers and borders.</summary>
    Line = 2,

    /// <summary>Areas, such as land and lakes; rings are filled even-odd.</summary>
    Polygon = 3,
}

/// <summary>
/// One feature of a layer: its properties and its parts, as quantised degrees (1e-5) in longitude, latitude
/// pairs. Polygon features of gridded layers are cells whose edges must not be stroked.
/// </summary>
/// <param name="Properties">Values in the order of the layer's property names; empty when none.</param>
/// <param name="West">Western edge of the bounding box, quantised.</param>
/// <param name="South">Southern edge, quantised.</param>
/// <param name="East">Eastern edge, quantised.</param>
/// <param name="North">Northern edge, quantised.</param>
/// <param name="Parts">Each part as lon, lat, lon, lat, … quantised.</param>
public sealed record MapFeature(string[] Properties, int West, int South, int East, int North, int[][] Parts);

/// <summary>A layer of the bundled map data at one scale.</summary>
/// <param name="Name">The layer: land, coastline, countries, borders, regions, lakes, rivers or places.</param>
/// <param name="Geometry">What its features are.</param>
/// <param name="Scale">Natural Earth's scale: 110, 50 or 10 (1:110m, 1:50m, 1:10m).</param>
/// <param name="PropertyNames">The names of the properties, lower case.</param>
/// <param name="Features">The features.</param>
public sealed record MapLayer(string Name, MapGeometry Geometry, int Scale, IReadOnlyList<string> PropertyNames, IReadOnlyList<MapFeature> Features)
{
    /// <summary>A property of a feature, or null.</summary>
    /// <param name="feature">The feature.</param>
    /// <param name="name">The property's name.</param>
    public string? Property(MapFeature feature, string name)
    {
        for (var i = 0; i < PropertyNames.Count; i++)
        {
            if (PropertyNames[i] == name) return feature.Properties[i] is { Length: > 0 } v ? v : null;
        }
        return null;
    }
}

/// <summary>
/// The Natural Earth data bundled with Jourfin (mapdata/build.py, docs/GEO.md §9): land, coastlines, countries,
/// borders, regions, lakes, rivers and populated places at up to three scales. Read once, on first use.
/// </summary>
public sealed class MapData
{
    /// <summary>One coordinate unit in degrees.</summary>
    public const double Quantum = 1e-5;

    private static readonly Lazy<MapData> Bundled = new(() =>
    {
        using var stream = typeof(MapData).Assembly.GetManifestResourceStream("Jourfin.Geo.naturalearth.jfmap")
            ?? throw new InvalidOperationException("The bundled map data is missing; run mapdata/build.py.");
        return Read(stream);
    });

    private MapData(IReadOnlyList<MapLayer> layers) => Layers = layers;

    /// <summary>The map data bundled with Jourfin.</summary>
    public static MapData Default => Bundled.Value;

    /// <summary>All layers.</summary>
    public IReadOnlyList<MapLayer> Layers { get; }

    /// <summary>The layer with this name at the scale closest to <paramref name="scale"/> that is at least as detailed, or the most detailed one.</summary>
    /// <param name="name">The layer's name.</param>
    /// <param name="scale">110, 50 or 10.</param>
    public MapLayer? Layer(string name, int scale)
    {
        var candidates = Layers.Where(l => l.Name == name).OrderByDescending(l => l.Scale).ToList();
        return candidates.FirstOrDefault(l => l.Scale <= scale) ?? candidates.LastOrDefault();
    }

    /// <summary>Reads map data written by mapdata/build.py.</summary>
    /// <param name="stream">The data.</param>
    public static MapData Read(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var reader = new Reader(buffer.GetBuffer(), (int)buffer.Length);
        if (Encoding.ASCII.GetString(reader.Bytes(7)) != "JFMAP1\n") throw new InvalidDataException("Not Jourfin map data.");
        var layers = new List<MapLayer>();
        var count = reader.Varint();
        for (var l = 0; l < count; l++)
        {
            var name = reader.String();
            var geometry = (MapGeometry)reader.Byte();
            var scale = reader.Varint();
            var names = new string[reader.Varint()];
            for (var i = 0; i < names.Length; i++) names[i] = reader.String();
            var features = new MapFeature[reader.Varint()];
            for (var f = 0; f < features.Length; f++)
            {
                var values = new string[reader.Varint()];
                for (var i = 0; i < values.Length; i++) values[i] = reader.String();
                var (w, s, e, n) = (reader.Zigzag(), reader.Zigzag(), reader.Zigzag(), reader.Zigzag());
                var parts = new int[reader.Varint()][];
                for (var p = 0; p < parts.Length; p++)
                {
                    var points = reader.Varint();
                    var coords = new int[points * 2];
                    int x = 0, y = 0;
                    for (var i = 0; i < points; i++)
                    {
                        x += reader.Zigzag();
                        y += reader.Zigzag();
                        coords[2 * i] = x;
                        coords[2 * i + 1] = y;
                    }
                    parts[p] = coords;
                }
                features[f] = new MapFeature(values, w, s, e, n, parts);
            }
            layers.Add(new MapLayer(name, geometry, scale, names, features));
        }
        return new MapData(layers);
    }

    private sealed class Reader(byte[] data, int length)
    {
        private int position;

        public byte Byte() => position < length ? data[position++] : throw new InvalidDataException("Map data ends early.");

        public byte[] Bytes(int count)
        {
            var result = data.AsSpan(position, count).ToArray();
            position += count;
            return result;
        }

        public int Varint()
        {
            long value = 0;
            var shift = 0;
            while (true)
            {
                var b = Byte();
                value |= (long)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return (int)value;
                shift += 7;
            }
        }

        public int Zigzag()
        {
            var v = (uint)Varint();
            return (int)(v >> 1) ^ -(int)(v & 1);
        }

        public string String()
        {
            var n = Varint();
            var s = Encoding.UTF8.GetString(data, position, n);
            position += n;
            return s;
        }
    }
}
