using System.Diagnostics.CodeAnalysis;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class BindingFacts<TKey, TValue>(BindingFacts<TKey, TValue>? parent = null)
    where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> changes = [];

    public void Set(TKey key, TValue value)
    {
        changes[key] = value;
    }

    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        return changes.TryGetValue(key, out value) || (parent is not null && parent.TryGetValue(key, out value));
    }

    internal void Absorb(BindingFacts<TKey, TValue> child)
    {
        foreach(var (key, value) in child.changes)
        {
            changes[key] = value;
        }
    }
}