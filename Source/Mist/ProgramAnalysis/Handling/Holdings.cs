using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Handling;

internal sealed record Holdings(ImmutableDictionary<object, ImmutableHashSet<Held>> Slots, bool IsUnsure = false, bool IsPending = false)
{
    public static Holdings Empty { get; } = new(ImmutableDictionary<object, ImmutableHashSet<Held>>.Empty);

    public Holdings SetItem(object slot, ImmutableHashSet<Held> held)
    {
        return WithSlots(Slots.SetItem(slot, held));
    }

    public Holdings SetItems(IEnumerable<KeyValuePair<object, ImmutableHashSet<Held>>> items)
    {
        return WithSlots(Slots.SetItems(items));
    }

    public Holdings Remove(object slot)
    {
        return WithSlots(Slots.Remove(slot));
    }

    public Holdings RemoveRange(IEnumerable<object> slots)
    {
        return WithSlots(Slots.RemoveRange(slots));
    }

    private Holdings WithSlots(ImmutableDictionary<object, ImmutableHashSet<Held>> slots)
    {
        return ReferenceEquals(slots, Slots) ? this : this with { Slots = slots };
    }
}