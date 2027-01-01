using System.Collections;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Interned types in the order they were first asked for. A walk covers what was there when it began, because
/// reading a projected type's members on the way can intern more.
/// </summary>
internal sealed class InternedSequence<T> : IReadOnlyCollection<T>
{
    private readonly List<(T Item, Func<T, bool>? Visible)> items = [];

    public int Count => items.Count(entry => entry.Visible?.Invoke(entry.Item) != false);

    public void Add(T item, Func<T, bool>? visible = null)
    {
        items.Add((item, visible));
    }

    public IEnumerator<T> GetEnumerator()
    {
        var count = items.Count;

        for(var i = 0; i < count; i++)
        {
            var (item, visible) = items[i];
            if(visible?.Invoke(item) != false)
            {
                yield return item;
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}