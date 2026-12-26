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
            if(Parts(type) is { } parts)
            {
                elements[member] = parts;
            }
        }
    }

    private static object?[]? Parts(IMistType type)
    {
        if(PackTupleElements.Positions((type as ITupleType)?.ElementTypes) is not { } positions || positions.Any(position => position is SpreadType))
        {
            return null;
        }

        return [.. positions.Select(position => StartsAtItsDefault(position) ? null : Parts(position) ?? new object())];
    }

    public IEnumerable<object> Whole(object member)
    {
        return elements.TryGetValue(member, out var parts) ? Leaves(parts).Prepend(member) : Leaves(member);
    }

    public IEnumerable<object> Nested => elements.Where(entry => entry.Value.Any(part => part is object?[])).Select(entry => entry.Key);

    public IEnumerable<object> Stored(object part)
    {
        var parts = part as object?[] ?? elements.GetValueOrDefault(part);
        return parts is null ? [part] : parts.OfType<object>().SelectMany(Stored).Prepend(part);
    }

    public bool HasEveryOutermost(object member, ImmutableHashSet<object> state)
    {
        return elements[member].OfType<object>().All(state.Contains);
    }

    public object? Part(object member, int index)
    {
        var parts = member as object?[] ?? elements.GetValueOrDefault(member);
        return parts?.ElementAtOrDefault(index);
    }

    private static IEnumerable<object> Leaves(object part)
    {
        return part is object?[] parts ? parts.OfType<object>().SelectMany(Leaves) : [part];
    }

    public ImmutableHashSet<object> Completed(ImmutableHashSet<object> state)
    {
        return state.Union(elements.Where(entry => Leaves(entry.Value).All(state.Contains)).Select(entry => entry.Key));
    }

    private static bool StartsAtItsDefault(IMistType type)
    {
        return Requirement.Unrefined(type) is StructType { Modifiers.IsIntrinsic: true } && StorageDefaults.ZeroAdmitted(type);
    }
}