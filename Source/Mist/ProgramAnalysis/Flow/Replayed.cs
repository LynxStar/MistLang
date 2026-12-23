using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// A sequence worked out once, and only as far as a reader has asked. Working out the rest early would read members, and so
/// intern types, that no reader asked for, and the order types are interned in reaches the emitted code.
/// </summary>
internal sealed class Replayed<T>(IEnumerable<T> source) : IEnumerable<T>
{
    private readonly List<T> found = [];
    private IEnumerator<T>? remaining = source.GetEnumerator();

    public IEnumerator<T> GetEnumerator()
    {
        for(var index = 0; Reaches(index, out var item); index++)
        {
            yield return item;
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private bool Reaches(int index, [MaybeNullWhen(false)] out T item)
    {
        lock(found)
        {
            if(index == found.Count && remaining?.MoveNext() == true)
            {
                found.Add(remaining.Current);
            }

            if(index == found.Count)
            {
                remaining = null;
                item = default;
                return false;
            }

            item = found[index];
            return true;
        }
    }
}