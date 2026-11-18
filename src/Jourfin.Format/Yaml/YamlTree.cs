using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Jourfin.Core;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using ScalarStyle = Jourfin.Core.ScalarStyle;
using YamlStyle = YamlDotNet.Core.ScalarStyle;

namespace Jourfin.Format.Yaml;

/// <summary>A document that is not YAML the format allows.</summary>
/// <param name="code">The diagnostic code.</param>
/// <param name="message">What is wrong, for logs.</param>
public sealed class ProjectFormatException(string code, string message) : Exception(message)
{
    /// <summary>The diagnostic code, such as <c>yaml.syntax</c>.</summary>
    public string Code { get; } = code;
}

/// <summary>
/// YAML text to and from the ordered node tree of <see cref="UnknownNode"/>. The format's YAML is one
/// document, a mapping at the root, string keys, no anchors, aliases or explicit tags, so every reader sees
/// the same data. The writer emits block style with two-space indents and LF line ends, keeps flow style
/// where a node asks for it, and quotes a scalar whenever a plain one could be read as something else.
/// </summary>
public static partial class YamlTree
{
    /// <summary>Parses a document.</summary>
    /// <param name="text">The YAML text.</param>
    /// <exception cref="ProjectFormatException">The text is not YAML the format allows.</exception>
    public static UnknownMapping Parse(string text)
    {
        var parser = new Parser(new StringReader(text));
        try
        {
            parser.Consume<StreamStart>();
            if (!parser.TryConsume<DocumentStart>(out _)) throw new ProjectFormatException("yaml.empty", "The document is empty.");
            var root = Read(parser);
            parser.Consume<DocumentEnd>();
            if (!parser.TryConsume<StreamEnd>(out _)) throw new ProjectFormatException("yaml.documents", "Exactly one YAML document is allowed.");
            return root as UnknownMapping ?? throw new ProjectFormatException("yaml.root", "The document must be a mapping.");
        }
        catch (YamlException e)
        {
            throw new ProjectFormatException("yaml.syntax", $"Line {e.Start.Line}: {e.Message}");
        }
    }

    private static UnknownNode Read(IParser parser)
    {
        var current = parser.Current!;
        if (current is AnchorAlias || current is NodeEvent { Anchor.IsEmpty: false }) throw new ProjectFormatException("yaml.unsafe", "Anchors and aliases are not allowed.");
        switch (current)
        {
            case Scalar scalar:
                parser.MoveNext();
                if (!scalar.Tag.IsEmpty) throw new ProjectFormatException("yaml.unsafe", "Explicit tags are not allowed.");
                return new UnknownScalar(scalar.Style == YamlStyle.Plain && IsNull(scalar.Value) ? null : scalar.Value, StyleOf(scalar.Style));
            case SequenceStart start:
                if (!start.Tag.IsEmpty) throw new ProjectFormatException("yaml.unsafe", "Explicit tags are not allowed.");
                parser.MoveNext();
                var items = new List<UnknownNode>();
                while (!parser.TryConsume<SequenceEnd>(out _)) items.Add(Read(parser));
                return new UnknownSequence(items.ToValueList(), start.Style == SequenceStyle.Flow);
            case MappingStart map:
                if (!map.Tag.IsEmpty) throw new ProjectFormatException("yaml.unsafe", "Explicit tags are not allowed.");
                parser.MoveNext();
                var fields = new List<UnknownField>();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                while (!parser.TryConsume<MappingEnd>(out _))
                {
                    if (Read(parser) is not UnknownScalar { Value: { } key }) throw new ProjectFormatException("yaml.key", "Mapping keys must be strings.");
                    if (!keys.Add(key)) throw new ProjectFormatException("yaml.duplicate", $"The key '{key}' appears twice.");
                    fields.Add(new UnknownField(key, Read(parser)));
                }
                return new UnknownMapping(fields.ToValueList(), map.Style == MappingStyle.Flow);
            default:
                throw new ProjectFormatException("yaml.syntax", $"Unexpected {current.GetType().Name}.");
        }
    }

    private static bool IsNull(string value) => value is "" or "~" or "null" or "Null" or "NULL";

    private static ScalarStyle StyleOf(YamlStyle style) => style switch
    {
        YamlStyle.SingleQuoted => ScalarStyle.SingleQuoted,
        YamlStyle.DoubleQuoted => ScalarStyle.DoubleQuoted,
        YamlStyle.Literal => ScalarStyle.Literal,
        YamlStyle.Folded => ScalarStyle.Folded,
        _ => ScalarStyle.Plain,
    };

    /// <summary>Writes a document.</summary>
    /// <param name="root">The root mapping.</param>
    public static string Write(UnknownMapping root)
    {
        var builder = new StringBuilder();
        using (var writer = new StringWriter(builder, CultureInfo.InvariantCulture) { NewLine = "\n" })
        {
            var emitter = new Emitter(writer, EmitterSettings.Default.WithBestIndent(2).WithIndentedSequences().WithBestWidth(int.MaxValue).WithNewLine("\n"));
            emitter.Emit(new StreamStart());
            emitter.Emit(new DocumentStart(null, null, isImplicit: true));
            Emit(emitter, root, inFlow: false);
            emitter.Emit(new DocumentEnd(isImplicit: true));
            emitter.Emit(new StreamEnd());
        }
        return builder.ToString();
    }

    private static void Emit(IEmitter emitter, UnknownNode node, bool inFlow)
    {
        switch (node)
        {
            case UnknownScalar scalar:
                var (value, style) = Present(scalar, inFlow);
                emitter.Emit(new Scalar(AnchorName.Empty, TagName.Empty, value, style, true, false));
                break;
            case UnknownSequence sequence:
                var flowSequence = inFlow || sequence.Flow || sequence.Items.Count == 0;
                emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, true, flowSequence ? SequenceStyle.Flow : SequenceStyle.Block));
                foreach (var item in sequence.Items) Emit(emitter, item, flowSequence);
                emitter.Emit(new SequenceEnd());
                break;
            case UnknownMapping mapping:
                var flowMapping = inFlow || mapping.Flow || mapping.Fields.Count == 0;
                emitter.Emit(new MappingStart(AnchorName.Empty, TagName.Empty, true, flowMapping ? MappingStyle.Flow : MappingStyle.Block));
                foreach (var field in mapping.Fields)
                {
                    var (key, keyStyle) = Present(new UnknownScalar(field.Key), flowMapping);
                    emitter.Emit(new Scalar(AnchorName.Empty, TagName.Empty, key, keyStyle, true, false));
                    Emit(emitter, field.Value, flowMapping);
                }
                emitter.Emit(new MappingEnd());
                break;
        }
    }

    private static (string Value, YamlStyle Style) Present(UnknownScalar scalar, bool inFlow)
    {
        if (scalar.Value is null) return ("null", YamlStyle.Plain);
        var text = scalar.Value;
        switch (scalar.Style)
        {
            case ScalarStyle.Plain:
                // Plain scalars come from files (valid as read) or from Typed and Text below; the emitter
                // still quotes one that cannot be plain in its position.
                return (text, YamlStyle.Plain);
            case ScalarStyle.SingleQuoted when !text.Contains('\n'):
                return (text, YamlStyle.SingleQuoted);
            case ScalarStyle.Literal or ScalarStyle.Folded when !inFlow && text.EndsWith('\n'):
                return (text, scalar.Style == ScalarStyle.Literal ? YamlStyle.Literal : YamlStyle.Folded);
            default:
                return (text, YamlStyle.DoubleQuoted);
        }
    }

    /// <summary>A string from the model: plain where that is unambiguous, otherwise double-quoted.</summary>
    /// <param name="value">The text.</param>
    public static UnknownScalar Text(string value) =>
        new(value, value.Contains('\n') ? ScalarStyle.DoubleQuoted : IsPlainSafe(value, inFlow: true) ? ScalarStyle.Plain : ScalarStyle.DoubleQuoted);

    /// <summary>
    /// A token such as a hash: plain unless a YAML reader would take it for a number, a boolean or null, in
    /// which case it is double-quoted.
    /// </summary>
    /// <param name="value">The token.</param>
    public static UnknownScalar Token(string value) =>
        new(value, Reserved.Contains(value) || NumberLike().IsMatch(value) ? ScalarStyle.DoubleQuoted : ScalarStyle.Plain);

    [GeneratedRegex(@"^[-+]?([0-9][0-9_]*|\.[0-9]+|[0-9][0-9_]*\.[0-9_]*)([eE][-+]?[0-9]+)?$|^0[xob]", RegexOptions.CultureInvariant)]
    private static partial Regex NumberLike();

    /// <summary>A number, boolean, time or id, written plain.</summary>
    /// <param name="value">Its canonical text.</param>
    public static UnknownScalar Typed(string value) => new(value);

    // A plain scalar is written only where every YAML 1.1 and 1.2 reader sees the same string: it starts with
    // a letter or digit, holds no characters with a meaning in YAML, and is no word a reader might turn into
    // a boolean, a null or a number.
    private static readonly Regex PlainText = new(@"^[\p{L}\p{N}][\p{L}\p{M}\p{N} _\-./+()'&·×°]*$", RegexOptions.CultureInvariant);
    private static readonly Regex Numeric = new(@"^[-+]?(\.?[0-9]|0[xob])|^[0-9][0-9_:.\-]*$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "y", "n", "yes", "no", "true", "false", "on", "off", "null", "nan", "inf", "~" };

    private static bool IsPlainSafe(string value, bool inFlow) =>
        value.Length is > 0 and <= 200
        && !char.IsWhiteSpace(value[^1])
        && !value.Contains("  ", StringComparison.Ordinal)
        && !(inFlow && value.Contains(','))
        && !Reserved.Contains(value)
        && !Numeric.IsMatch(value)
        && PlainText.IsMatch(value);
}
