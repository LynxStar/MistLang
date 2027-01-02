using System.Collections;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Model;

/// <summary>
/// The set counterpart of <see cref="RecordedView{TEntity}"/>: a log's live methods, read as their C# class.
/// </summary>
internal sealed class RecordedSet(IReadOnlySet<IMethod> entries) : IReadOnlySet<Method>
{
    public int Count => entries.Count;

    public bool Contains(Method item)
    {
        return entries.Contains(item);
    }

    public bool IsProperSubsetOf(IEnumerable<Method> other)
    {
        return entries.IsProperSubsetOf(other);
    }

    public bool IsProperSupersetOf(IEnumerable<Method> other)
    {
        return entries.IsProperSupersetOf(other);
    }

    public bool IsSubsetOf(IEnumerable<Method> other)
    {
        return entries.IsSubsetOf(other);
    }

    public bool IsSupersetOf(IEnumerable<Method> other)
    {
        return entries.IsSupersetOf(other);
    }

    public bool Overlaps(IEnumerable<Method> other)
    {
        return entries.Overlaps(other);
    }

    public bool SetEquals(IEnumerable<Method> other)
    {
        return entries.SetEquals(other);
    }

    public IEnumerator<Method> GetEnumerator()
    {
        return entries.Cast<Method>().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}