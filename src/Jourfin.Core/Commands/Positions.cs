namespace Jourfin.Core.Commands;

/// <summary>
/// Ordered lists addressed by ids. A position is "before this entity" or, with no id, "at the end"; never
/// an index, so a command still means the same after other edits.
/// </summary>
internal static class Positions
{
    public static bool Has<T>(ValueList<T> list, Guid key) where T : IEntity => list.IndexOf(e => e.Key == key) >= 0;

    public static bool CanInsertBefore<T>(ValueList<T> list, Guid? before) where T : IEntity =>
        before is not { } key || Has(list, key);

    public static ValueList<T> Insert<T>(ValueList<T> list, T item, Guid? before) where T : IEntity =>
        before is { } key ? list.Insert(list.IndexOf(e => e.Key == key), item) : list.Add(item);

    /// <summary>Removes the entity and returns the id of the one that followed it, to put it back.</summary>
    public static (ValueList<T> List, T Removed, Guid? Next) Remove<T>(ValueList<T> list, Guid key) where T : IEntity
    {
        var index = list.IndexOf(e => e.Key == key);
        Guid? next = index + 1 < list.Count ? list[index + 1].Key : null;
        return (list.RemoveAt(index), list[index], next);
    }

    public static (ValueList<T> List, Guid? OldNext) Move<T>(ValueList<T> list, Guid key, Guid? before) where T : IEntity
    {
        var (without, item, oldNext) = Remove(list, key);
        return (Insert(without, item, before), oldNext);
    }

    public static ValueList<Diagnostic> CheckMove<T>(ValueList<T> list, Guid key, Guid? before) where T : IEntity
    {
        if (!Has(list, key)) return [DiagnosticCodes.Error(DiagnosticCodes.NotFound, key)];
        if (before is { } b && (b == key || !Has(list, b))) return [DiagnosticCodes.Error(DiagnosticCodes.PositionNotFound, b)];
        return [];
    }

    public static ValueList<Diagnostic> CheckAdd<T>(ValueList<T> list, T item, Guid? before) where T : IEntity
    {
        if (item.Key == Guid.Empty || Has(list, item.Key)) return [DiagnosticCodes.Error(DiagnosticCodes.DuplicateId, item.Key)];
        if (!CanInsertBefore(list, before)) return [DiagnosticCodes.Error(DiagnosticCodes.PositionNotFound, before)];
        return [];
    }
}
