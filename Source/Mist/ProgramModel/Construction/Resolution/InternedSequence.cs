using System.Collections;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Interned types in the order they were first asked for. A walk covers what was there when it began, because
/// reading a projected type's members on the way can intern more.
/// </summary>
internal sealed class InternedSequence<T> : IReadOnlyCollection<T>
{
    private readonly List<T> items = [];

    public int Count => items.Count;

    public void Add(T item)
    {
        items.Add(item);
    }

    public IEnumerator<T> GetEnumerator()
    {
        var count = items.Count;

        for(var i = 0; i < count; i++)
        {
            yield return items[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}