using System.Globalization;
using Jourfin.Core;
using NodaTime;
using NodaTime.Text;

namespace Jourfin.Format.Yaml;

/// <summary>
/// Reads the fields of one mapping into the model. Every key that is read is marked. An entity's reader
/// ends with <see cref="Rest"/>, which keeps whatever was not read, also inside its nested mappings and lists
/// (as a mapping or list of the same shape holding only the unread keys), so a newer writer's fields
/// survive an older Jourfin. <see cref="Writer.Rest"/> merges them back in place.
/// </summary>
internal sealed class Fields
{
    private readonly UnknownMapping _map;
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);
    private readonly List<(string Key, Fields Child)> _children = [];
    private readonly List<(string Key, List<Fields?> Items)> _lists = [];
    private bool _claimed;

    public Fields(UnknownNode? node, string where)
    {
        _map = node as UnknownMapping ?? throw new ProjectFormatException("schema.shape", $"{where}: a mapping is needed.");
        Where = where;
    }

    public string Where { get; }

    /// <summary>Whether the key is written, also with an explicit null.</summary>
    public bool Has(string key) => _map.Fields.Any(f => f.Key == key);

    public UnknownNode? Node(string key)
    {
        _read.Add(key);
        var field = _map.Fields.FirstOrDefault(f => f.Key == key);
        return field?.Value is UnknownScalar { Value: null } ? null : field?.Value;
    }

    public string Text(string key) => OptText(key) ?? throw Missing(key);

    public string? OptText(string key) => Node(key) switch
    {
        null => null,
        UnknownScalar s => s.Value,
        _ => throw Wrong(key, "a text"),
    };

    public T Parse<T>(string key, Func<string, T> parse) => OptText(key) is { } text ? Convert(key, text, parse) : throw Missing(key);

    public T? OptParse<T>(string key, Func<string, T> parse) where T : struct => OptText(key) is { } text ? Convert(key, text, parse) : null;

    public double Number(string key, double fallback) => OptParse(key, Scalars.ParseDouble) ?? fallback;

    public int Int(string key, int fallback) => OptParse(key, Scalars.ParseInt) ?? fallback;

    public bool Bool(string key, bool fallback) => OptParse(key, Scalars.ParseBool) ?? fallback;

    public Fields Map(string key) => OptMap(key) ?? throw Missing(key);

    public Fields? OptMap(string key)
    {
        if (Node(key) is not { } node) return null;
        var child = new Fields(node, $"{Where}.{key}");
        _children.Add((key, child));
        return child;
    }

    /// <summary>Reads a mapping found under <paramref name="key"/> by other means, keeping its unread keys.</summary>
    public Fields Adopt(string key, UnknownNode node)
    {
        var child = new Fields(node, $"{Where}.{key}");
        _children.Add((key, child));
        return child;
    }

    /// <summary>A list of mappings, each read by <paramref name="read"/>.</summary>
    public ValueList<T> List<T>(string key, Func<Fields, T> read)
    {
        var sequence = Sequence(key);
        var items = new List<Fields?>();
        _lists.Add((key, items));
        return sequence.Select((item, i) =>
        {
            var child = new Fields(item, $"{Where}.{key}[{i}]");
            items.Add(child);
            return read(child);
        }).ToValueList();
    }

    /// <summary>A list of scalars or flow lists, each read by <paramref name="read"/>.</summary>
    public ValueList<T> Values<T>(string key, Func<UnknownNode, string, T> read) =>
        Sequence(key).Select((item, i) => read(item, $"{Where}.{key}[{i}]")).ToValueList();

    public ValueList<string> Texts(string key) =>
        Values(key, (n, at) => n is UnknownScalar { Value: { } v } ? v : throw new ProjectFormatException("schema.shape", $"{at}: a text is needed."));

    public ValueList<T> Parsed<T>(string key, Func<string, T> parse) =>
        Values(key, (n, at) => n is UnknownScalar { Value: { } v } ? Convert(at, v, parse) : throw new ProjectFormatException("schema.shape", $"{at}: a value is needed."));

    /// <summary>The <c>extensions</c> namespaces and everything not read, here and in nested value mappings.</summary>
    public Extensions Rest()
    {
        _claimed = true;
        var namespaces = _map.Fields.FirstOrDefault(f => f.Key == "extensions")?.Value switch
        {
            null or UnknownScalar { Value: null } => ValueList<UnknownField>.Empty,
            UnknownMapping m => m.Fields,
            _ => throw Wrong("extensions", "a mapping"),
        };
        var unknown = Residue(skip: "extensions");
        return namespaces.Count == 0 && unknown.Count == 0 ? Extensions.Empty : new Extensions(namespaces, unknown);
    }

    /// <summary>Keys not read here, and what nested readers did not read or claim.</summary>
    private ValueList<UnknownField> Residue(string? skip = null)
    {
        var fields = _map.Fields.Where(f => f.Key != skip && !_read.Contains(f.Key)).ToList();
        foreach (var (key, child) in _children)
        {
            if (child._claimed) continue;
            var inner = child.Residue();
            if (inner.Count > 0) fields.Add(new UnknownField(key, new UnknownMapping(inner)));
        }
        foreach (var (key, items) in _lists)
        {
            var inner = items.Select(i => i is null || i._claimed ? ValueList<UnknownField>.Empty : i.Residue()).ToList();
            if (inner.Any(r => r.Count > 0))
            {
                fields.Add(new UnknownField(key, new UnknownSequence(inner.Select(r => r.Count > 0 ? new UnknownMapping(r) : (UnknownNode)new UnknownScalar(null)).ToValueList())));
            }
        }
        return fields.ToValueList();
    }

    private ValueList<UnknownNode> Sequence(string key) => Node(key) switch
    {
        null => [],
        UnknownSequence sequence => sequence.Items,
        _ => throw Wrong(key, "a list"),
    };

    private T Convert<T>(string key, string text, Func<string, T> parse)
    {
        try
        {
            return parse(text);
        }
        catch (Exception e) when (e is System.FormatException or UnparsableValueException or OverflowException or ArgumentException)
        {
            throw new ProjectFormatException("schema.value", $"{(key.StartsWith(Where, StringComparison.Ordinal) ? key : $"{Where}.{key}")}: '{text}' is not valid.");
        }
    }

    private ProjectFormatException Missing(string key) => new("schema.required", $"{Where}.{key} is required.");

    private ProjectFormatException Wrong(string key, string what) => new("schema.shape", $"{Where}.{key}: {what} is needed.");
}

/// <summary>Builds a mapping in schema order, leaving out empty and default values.</summary>
internal sealed class Writer
{
    private readonly List<UnknownField> _fields = [];

    public Writer Add(string key, UnknownNode? value)
    {
        if (value is not null) _fields.Add(new UnknownField(key, value));
        return this;
    }

    public Writer Text(string key, string? value) => value is null ? this : Add(key, YamlTree.Text(value));

    public Writer Typed(string key, string? value) => value is null ? this : Add(key, YamlTree.Typed(value));

    public Writer Number(string key, double value, double skip = double.NaN) => value.Equals(skip) ? this : Typed(key, Scalars.Str(value));

    public Writer Number(string key, double? value) => value is { } v ? Number(key, v) : this;

    public Writer Int(string key, int value, int? skip = null) => value == skip ? this : Typed(key, value.ToString(CultureInfo.InvariantCulture));

    public Writer Bool(string key, bool value, bool? skip = false) => value == skip ? this : Typed(key, value ? "true" : "false");

    public Writer Map(string key, Writer? map) => map is null ? this : Add(key, map.Build());

    public Writer FlowMap(string key, Writer? map) => map is null ? this : Add(key, map.Build() with { Flow = true });

    public Writer List<T>(string key, IEnumerable<T> items, Func<T, UnknownNode> write, bool flow = false, bool keepEmpty = false)
    {
        var nodes = items.Select(write).ToValueList();
        return nodes.Count == 0 && !keepEmpty ? this : Add(key, new UnknownSequence(nodes, flow));
    }

    public Writer Texts(string key, IEnumerable<string> items) => List(key, items, YamlTree.Text, flow: true);

    /// <summary>
    /// Adds the entity's extension namespaces and its unknown fields. An unknown field whose key was written
    /// as a known mapping or list holds what nested readers did not know, and is merged into it in place.
    /// </summary>
    public Writer Rest(Extensions extensions)
    {
        if (extensions.Namespaces.Count > 0) Add("extensions", new UnknownMapping(extensions.Namespaces));
        foreach (var field in extensions.Unknown)
        {
            var index = _fields.FindIndex(f => f.Key == field.Key);
            if (index < 0) _fields.Add(field);
            else _fields[index] = _fields[index] with { Value = Merge(_fields[index].Value, field.Value) };
        }
        return this;
    }

    private static UnknownNode Merge(UnknownNode known, UnknownNode unknown) => (known, unknown) switch
    {
        (UnknownMapping k, UnknownMapping u) => k with { Fields = MergeFields(k.Fields, u.Fields) },
        (UnknownSequence k, UnknownSequence u) => k with
        {
            Items = k.Items.Select((item, i) => i < u.Items.Count && u.Items[i] is not UnknownScalar { Value: null } ? Merge(item, u.Items[i]) : item).ToValueList(),
        },
        _ => known,
    };

    private static ValueList<UnknownField> MergeFields(ValueList<UnknownField> known, ValueList<UnknownField> unknown)
    {
        var fields = known.ToList();
        foreach (var field in unknown)
        {
            var index = fields.FindIndex(f => f.Key == field.Key);
            if (index < 0) fields.Add(field);
            else fields[index] = fields[index] with { Value = Merge(fields[index].Value, field.Value) };
        }
        return fields.ToValueList();
    }

    public UnknownMapping Build() => new(_fields.ToValueList());
}

/// <summary>Canonical text for the format's scalar types.</summary>
internal static class Scalars
{
    private static readonly PeriodPattern Iso = PeriodPattern.NormalizingIso;

    public static double ParseDouble(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    public static int ParseInt(string text) => int.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    public static bool ParseBool(string text) => text switch
    {
        "true" => true,
        "false" => false,
        _ => throw new System.FormatException("true or false"),
    };

    public static string Str(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    public static Guid ParseGuid(string text) => Guid.ParseExact(text, "D");

    public static Id<T> ParseId<T>(string text) => new(ParseGuid(text));

    public static string Id<T>(Id<T> id) => id.ToString();

    public static Instant ParseInstant(string text) => InstantPattern.ExtendedIso.Parse(text).GetValueOrThrow();

    public static string Str(Instant value) => InstantPattern.ExtendedIso.Format(value);

    public static LocalDate ParseDate(string text) => LocalDatePattern.Iso.Parse(text).GetValueOrThrow();

    public static string Str(LocalDate value) => LocalDatePattern.Iso.Format(value);

    public static LocalDateTime ParseLocalDateTime(string text) => LocalDateTimePattern.ExtendedIso.Parse(text).GetValueOrThrow();

    public static string Str(LocalDateTime value) => LocalDateTimePattern.ExtendedIso.Format(value);

    /// <summary>A UTC offset such as <c>+09:00</c> or <c>-03:30</c>.</summary>
    public static Offset ParseOffset(string text) => OffsetPattern.GeneralInvariant.Parse(text).GetValueOrThrow();

    public static string Str(Offset value) => OffsetPattern.CreateWithInvariantCulture("+HH:mm").Format(value);

    public static YearMonth ParseYearMonth(string text) => YearMonthPattern.Iso.Parse(text).GetValueOrThrow();

    public static string Str(YearMonth value) => YearMonthPattern.Iso.Format(value);

    /// <summary>An ISO 8601 duration such as <c>PT9H</c> or <c>PT0.8S</c>, without years, months or days.</summary>
    public static Duration ParseDuration(string text)
    {
        var period = Iso.Parse(text).GetValueOrThrow();
        if (period.Years != 0 || period.Months != 0 || period.Weeks != 0) throw new System.FormatException("Only days and times.");
        return period.ToDuration();
    }

    public static string Str(Duration value) => Iso.Format(Period.FromNanoseconds(value.ToInt64Nanoseconds()).Normalize());

    /// <summary>A snake_case enum value.</summary>
    public static T ParseEnum<T>(string text) where T : struct, Enum
    {
        var name = text.Replace("_", "", StringComparison.Ordinal);
        if (text.Any(char.IsUpper) || !Enum.TryParse<T>(name, ignoreCase: true, out var value) || !Enum.IsDefined(value)) throw new System.FormatException(text);
        return value;
    }

    public static string Name<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0) builder.Append('_');
            builder.Append(char.ToLowerInvariant(name[i]));
        }
        return builder.ToString();
    }
}
