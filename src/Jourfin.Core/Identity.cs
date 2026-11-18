namespace Jourfin.Core;

/// <summary>
/// The identity of an entity of kind <typeparamref name="T"/>: a UUID, version 7 for new entities. Identity
/// is never a file name, an index or a page number. The type parameter keeps a page id from being passed
/// where a media id is expected; the stored form is the plain UUID.
/// </summary>
/// <param name="Value">The UUID.</param>
/// <typeparam name="T">The entity kind.</typeparam>
public readonly record struct Id<T>(Guid Value) : IComparable<Id<T>>
{
    /// <summary>A new time-ordered id (UUID version 7).</summary>
    public static Id<T> New() => new(Guid.CreateVersion7());

    /// <summary>Parses the canonical UUID form.</summary>
    /// <param name="text">The UUID, such as <c>0195f36c-4d2c-7701-9c76-b1a215244100</c>.</param>
    public static Id<T> Parse(string text) => new(Guid.Parse(text));

    /// <summary>Whether this is the empty UUID, which no entity has.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public int CompareTo(Id<T> other) => Value.CompareTo(other.Value);

    /// <summary>The canonical lower-case UUID form.</summary>
    public override string ToString() => Value.ToString("D");
}

/// <summary>Something in the document that has an id and keeps the data this version does not know.</summary>
public interface IEntity
{
    /// <summary>The entity's UUID, untyped, for change sets and diagnostics.</summary>
    Guid Key { get; }

    /// <summary>Unknown fields and extension namespaces read with the entity, written back unchanged.</summary>
    Extensions Extensions { get; }
}
