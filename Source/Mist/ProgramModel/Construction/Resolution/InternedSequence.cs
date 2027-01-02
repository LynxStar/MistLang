using System.Collections;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Interned types in the order they were first asked for. A walk covers what was there when it began, because
/// reading a projected type's members on the way can intern more.
/// </summary>
internal sealed class InternedSequence<T> : IReadOnlyCollection<T>
{
    private readonly List<(T Item, Func<T, bool>? Visible)> items = [];

    public int Count => InternedWalk.CountOf(items.Count, IsVisible);

    public void Add(T item, Func<T, bool>? visible = null)
    {
        items.Add((item, visible));
    }

    public IEnumerator<T> GetEnumerator()
    {
        var walk = new InternedWalk(items.Count, IsVisible);

        while(walk.Next() is { } index)
        {
            yield return items[index].Item;
        }
    }

    private bool IsVisible(int index)
    {
        var (item, visible) = items[index];
        return visible?.Invoke(item) != false;
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}