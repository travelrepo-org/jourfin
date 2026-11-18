using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Jourfin.Core;

/// <summary>
/// An immutable list that compares by its items, so records holding lists compare structurally. The document
/// model uses it for every collection; order is significant.
/// </summary>
/// <typeparam name="T">The item type.</typeparam>
[CollectionBuilder(typeof(ValueList), nameof(ValueList.Create))]
public sealed class ValueList<T> : IReadOnlyList<T>, IEquatable<ValueList<T>>
{
    private readonly ImmutableArray<T> _items;

    private ValueList(ImmutableArray<T> items) => _items = items;

    /// <summary>The empty list.</summary>
    public static ValueList<T> Empty { get; } = new([]);

    /// <summary>Wraps items in a list.</summary>
    /// <param name="items">The items, in order.</param>
    public static ValueList<T> From(IEnumerable<T> items) =>
        items is ValueList<T> list ? list : new([.. items]);

    /// <inheritdoc />
    public T this[int index] => _items[index];

    /// <inheritdoc />
    public int Count => _items.Length;

    /// <summary>The index of the first item that matches, or -1.</summary>
    /// <param name="match">The condition.</param>
    public int IndexOf(Func<T, bool> match)
    {
        for (var i = 0; i < _items.Length; i++)
        {
            if (match(_items[i])) return i;
        }
        return -1;
    }

    /// <summary>A copy with the item appended.</summary>
    /// <param name="item">The new item.</param>
    public ValueList<T> Add(T item) => new(_items.Add(item));

    /// <summary>A copy with the item inserted at the index.</summary>
    /// <param name="index">The position, from 0 to <see cref="Count"/>.</param>
    /// <param name="item">The new item.</param>
    public ValueList<T> Insert(int index, T item) => new(_items.Insert(index, item));

    /// <summary>A copy without the item at the index.</summary>
    /// <param name="index">The position.</param>
    public ValueList<T> RemoveAt(int index) => new(_items.RemoveAt(index));

    /// <summary>A copy with the item at the index replaced.</summary>
    /// <param name="index">The position.</param>
    /// <param name="item">The replacement.</param>
    public ValueList<T> SetItem(int index, T item) => new(_items.SetItem(index, item));

    /// <summary>A copy with the first item that matches replaced by <paramref name="change"/>'s result.</summary>
    /// <param name="match">Which item.</param>
    /// <param name="change">The change.</param>
    /// <exception cref="KeyNotFoundException">No item matches.</exception>
    public ValueList<T> Replace(Func<T, bool> match, Func<T, T> change)
    {
        var index = IndexOf(match);
        if (index < 0) throw new KeyNotFoundException("No item matches.");
        return SetItem(index, change(_items[index]));
    }

    /// <inheritdoc />
    public bool Equals(ValueList<T>? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (_items.Length != other._items.Length) return false;
        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < _items.Length; i++)
        {
            if (!comparer.Equals(_items[i], other._items[i])) return false;
        }
        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ValueList<T>);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(_items.Length);
        foreach (var item in _items) hash.Add(item);
        return hash.ToHashCode();
    }

    /// <summary>Whether two lists hold equal items in the same order.</summary>
    /// <param name="left">One list.</param>
    /// <param name="right">The other list.</param>
    public static bool operator ==(ValueList<T>? left, ValueList<T>? right) => Equals(left, right);

    /// <summary>Whether two lists differ.</summary>
    /// <param name="left">One list.</param>
    /// <param name="right">The other list.</param>
    public static bool operator !=(ValueList<T>? left, ValueList<T>? right) => !Equals(left, right);

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    public override string ToString() => $"[{string.Join(", ", _items)}]";

    internal static ValueList<T> Wrap(ImmutableArray<T> items) => new(items);
}

/// <summary>Factory for <see cref="ValueList{T}"/>, also used by collection expressions.</summary>
public static class ValueList
{
    /// <summary>A list of the given items.</summary>
    /// <param name="items">The items, in order.</param>
    /// <typeparam name="T">The item type.</typeparam>
    public static ValueList<T> Create<T>(ReadOnlySpan<T> items) =>
        items.IsEmpty ? ValueList<T>.Empty : ValueList<T>.Wrap([.. items]);

    /// <summary>A list of the given items.</summary>
    /// <param name="items">The items, in order.</param>
    /// <typeparam name="T">The item type.</typeparam>
    public static ValueList<T> ToValueList<T>(this IEnumerable<T> items) => ValueList<T>.From(items);
}
