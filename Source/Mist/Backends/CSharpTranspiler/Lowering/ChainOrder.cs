using System.Collections.Immutable;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Orders the items of a walk by the chains that lead to them. An item sets a record when it is larger than every item of
/// its own kind before it on its chain, and the first of a kind sets one too. The item reached by the fewest steps since
/// its chain's last record is handed out first, among those the largest, and of equals the one found last.
/// An item that outgrows its chain is therefore followed at once, so an endless chain reaches its limit without the
/// siblings of its steps being followed. Items that do not grow are taken in the order of their distance from the last
/// record, so a step that leads to growth through another kind is reached before the items that only lead through every
/// order of the same arguments. Sizes are compared only within a kind, which keeps the order free of how each kind
/// spells its items. The steps order the work and never end it.
/// </summary>
internal sealed class ChainOrder<T>
{
    private static readonly ImmutableDictionary<object, int> None = ImmutableDictionary.Create<object, int>(ReferenceEqualityComparer.Instance);

    private readonly PriorityQueue<(T Item, ImmutableDictionary<object, int> Records, int Steps), (int Steps, int Smaller, long Older)> pending = new();

    private (ImmutableDictionary<object, int> Records, int Steps) current = (None, 0);

    private long found;

    public bool Any => pending.Count > 0;

    /// <summary>Adds an item that the item handed out last leads to, or one that starts a chain when none was handed out.</summary>
    public void Add(T item, object kind, int size)
    {
        var (records, steps) = current.Records.TryGetValue(kind, out var record) && size <= record
            ? (current.Records, current.Steps + 1)
            : (current.Records.SetItem(kind, size), 0);
        pending.Enqueue((item, records, steps), (steps, -size, -found++));
    }

    public T Next()
    {
        var (item, records, steps) = pending.Dequeue();
        current = (records, steps);
        return item;
    }
}