using System.Text.Json.Serialization;

namespace Jourfin.Core;

/// <summary>
/// What an entity carries that this version of Jourfin does not understand: fields that are not in its
/// schema, and the contents of its <c>extensions</c> namespace map. Both are kept in their original order and
/// written back unchanged, so an older Jourfin never drops what a newer one or another tool wrote.
/// </summary>
/// <param name="Namespaces">The entries of the entity's <c>extensions</c> map, such as <c>jourfin</c> or a vendor name.</param>
/// <param name="Unknown">Fields beside the known ones that the schema does not name.</param>
public sealed record Extensions(ValueList<UnknownField> Namespaces, ValueList<UnknownField> Unknown)
{
    /// <summary>Nothing unknown.</summary>
    public static Extensions Empty { get; } = new([], []);

    /// <summary>Whether there is nothing to keep.</summary>
    [JsonIgnore]
    public bool IsEmpty => Namespaces.Count == 0 && Unknown.Count == 0;
}

/// <summary>A key and its value in an unknown mapping.</summary>
/// <param name="Key">The key as written.</param>
/// <param name="Value">The value.</param>
public sealed record UnknownField(string Key, UnknownNode Value);

/// <summary>
/// A value Jourfin does not interpret, kept as a tree so it survives a read and write. The format layer
/// converts between this and YAML; Core never parses it.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "node")]
[JsonDerivedType(typeof(UnknownScalar), "scalar")]
[JsonDerivedType(typeof(UnknownSequence), "sequence")]
[JsonDerivedType(typeof(UnknownMapping), "mapping")]
public abstract record UnknownNode;

/// <summary>A scalar exactly as written: its text, how it was quoted and an explicit tag if it had one.</summary>
/// <param name="Value">The text; null for an explicit null (<c>~</c> or nothing).</param>
/// <param name="Style">How it was written, so a writer can repeat it.</param>
/// <param name="Tag">An explicit tag such as <c>!!str</c>, or null.</param>
public sealed record UnknownScalar(string? Value, ScalarStyle Style = ScalarStyle.Plain, string? Tag = null) : UnknownNode;

/// <summary>A sequence of values.</summary>
/// <param name="Items">The items, in order.</param>
/// <param name="Flow">Whether it was written in flow style (<c>[a, b]</c>).</param>
public sealed record UnknownSequence(ValueList<UnknownNode> Items, bool Flow = false) : UnknownNode;

/// <summary>A mapping, in the order it was written.</summary>
/// <param name="Fields">The entries, in order.</param>
/// <param name="Flow">Whether it was written in flow style (<c>{a: 1}</c>).</param>
public sealed record UnknownMapping(ValueList<UnknownField> Fields, bool Flow = false) : UnknownNode;

/// <summary>How a scalar was written.</summary>
public enum ScalarStyle
{
    /// <summary>Unquoted.</summary>
    Plain,

    /// <summary>In single quotes.</summary>
    SingleQuoted,

    /// <summary>In double quotes.</summary>
    DoubleQuoted,

    /// <summary>A literal block (<c>|</c>).</summary>
    Literal,

    /// <summary>A folded block (<c>&gt;</c>).</summary>
    Folded,
}
