using System.Collections;

namespace Mist.ProgramModel.Model;

/// <summary>
/// Reads a log's live entries as their C# entity class. It goes when those classes are Mist's.
/// </summary>
internal sealed class RecordedView<TEntity>(IReadOnlyList<object> entries) : IReadOnlyList<TEntity>
    where TEntity : class
{
    public int Count => entries.Count;

    public TEntity this[int index] => (TEntity)entries[index];

    public IEnumerator<TEntity> GetEnumerator()
    {
        return entries.Cast<TEntity>().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}