using System.Collections.Immutable;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A constructor may assign a tuple or a pack of known length one element at a time. The storage counts as assigned
/// once every element that does not start at its default has been.
/// </summary>
internal sealed class StorageElements
{
    private readonly Dictionary<object, object?[]> elements = new(ReferenceEqualityComparer.Instance);

    public StorageElements(IEnumerable<(object Member, IMistType Type)> storage)
    {
        foreach(var (member, type) in storage)
        {
            if(PackTupleElements.Positions((type as ITupleType)?.ElementTypes) is { } positions && !positions.Any(position => position is SpreadType))
            {
                elements[member] = [.. positions.Select(position => StartsAtItsDefault(position) ? null : new object())];
            }
        }
    }

    public IEnumerable<object> Whole(object member)
    {
        return elements.TryGetValue(member, out var parts) ? parts.OfType<object>().Prepend(member) : [member];
    }

    public IEnumerable<object> Part(object member, int index)
    {
        return elements.TryGetValue(member, out var parts) && parts.ElementAtOrDefault(index) is { } part ? [part] : [];
    }

    public ImmutableHashSet<object> Completed(ImmutableHashSet<object> state)
    {
        return state.Union(elements.Where(entry => entry.Value.OfType<object>().All(state.Contains)).Select(entry => entry.Key));
    }

    private static bool StartsAtItsDefault(IMistType type)
    {
        return Requirement.Unrefined(type) is StructType { Modifiers.IsIntrinsic: true } && StorageDefaults.ZeroAdmitted(type);
    }
}