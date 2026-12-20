namespace Mist.ProgramAnalysis.Ownership;

internal readonly record struct ArraySlot(Int128 Index);

internal sealed record SlotChange(Place Array, Int128? Index, object At, Place? Binding = null, bool Swap = false, Int128? Other = null);

internal sealed partial class OwnershipState
{
    public OwnershipState ForgetSlots(Place array)
    {
        return RewriteSlots(array, _ => null);
    }

    public bool TryChangeSlots(SlotChange change, out OwnershipState state)
    {
        state = this;
        if(change.Index is not { } index || (change.Swap && change.Other is null))
        {
            if(change.Binding is not null)
            {
                return false;
            }

            state = ForgetSlots(change.Array);
            return true;
        }

        if(change.Swap && change.Other is { } other)
        {
            state = RewriteSlots(change.Array, current => current == index ? other : current == other ? index : current);
            return true;
        }

        var slot = change.Array.Field(new ArraySlot(index));
        var previous = Grants.Where(grant => grant.Until is RetainedBy held && held.Holder == slot).ToArray();
        if(previous.Length == 0)
        {
            return change.Binding is null;
        }

        var lender = previous[0].Lender;
        if(!Carried.Contains((slot, lender)) || !previous.All(grant => grant.Tier == Holder.Borrowed && grant.Lender == lender))
        {
            if(change.Binding is not null)
            {
                return false;
            }

            state = RewriteSlots(change.Array, current => current == index ? null : current);
            return true;
        }

        var remaining = Grants.Except(previous);
        var carried = Carried.Remove((slot, lender));
        if(change.Binding is { } binding)
        {
            remaining = remaining.Union(previous.Select(grant => grant with { Until = binding.Root }));
            carried = carried.Add((binding, lender));
        }

        state = new OwnershipState(Moved, remaining, DefinitelyMoved, SlotFacts, carried, Handoffs);
        return true;
    }

    private OwnershipState RewriteSlots(Place array, Func<Int128, Int128?> destination)
    {
        var grants = Grants;
        var carried = Carried;
        List<(Grant Grant, Place Holder, bool Proven)>? changes = null;
        foreach(var grant in Grants)
        {
            if(grant.Until is not RetainedBy held || !array.IsAncestorOf(held.Holder)
                || held.Holder.Path is not [ArraySlot slot])
            {
                continue;
            }

            var to = destination(slot.Index);
            if(to == slot.Index)
            {
                continue;
            }

            var holder = to is { } index ? array.Field(new ArraySlot(index)) : array;
            var link = (held.Holder, grant.Lender);
            grants = grants.Remove(grant);
            carried = carried.Remove(link);
            (changes ??= []).Add((grant with { Until = held with { Holder = holder } }, holder, holder != array && Carried.Contains(link)));
        }

        if(changes is null)
        {
            return this;
        }

        foreach(var (grant, holder, proven) in changes)
        {
            grants = grants.Add(grant);
            if(proven)
            {
                carried = carried.Add((holder, grant.Lender));
            }
        }

        return new OwnershipState(Moved, grants, DefinitelyMoved, SlotFacts, carried, Handoffs);
    }
}