namespace Mist.ProgramAnalysis.Ownership;

internal readonly record struct ArraySlot(Int128 Index);

internal sealed partial class OwnershipState
{
    public OwnershipState ForgetSlots(Place array)
    {
        return RewriteSlots(array, _ => null);
    }

    public bool TryChangeSlots(SlotChange change, out OwnershipState state)
    {
        state = this;
        var proof = change.Slot;
        if(change is SwapSlots swap)
        {
            state = proof.Number is { } left && swap.Other.Number is { } right
                ? RewriteSlots(proof.Array, current => current == left ? right : current == right ? left : current)
                : ForgetSlots(proof.Array);
            return true;
        }

        var replacement = (ReplaceSlot)change;
        if(proof.Number is not { } index)
        {
            if(replacement.Binding is not null)
            {
                return false;
            }

            state = ForgetSlots(proof.Array);
            return true;
        }

        var slot = proof.Holder;
        var previous = Grants.Where(grant => grant.Until is RetainedBy held && held.Holder == slot).ToArray();
        if(previous.Length == 0)
        {
            return replacement.Binding is null;
        }

        var lender = previous[0].Lender;
        if(!Carried.Contains((slot, lender)) || !previous.All(grant => grant.Tier == Holder.Borrowed && grant.Lender == lender))
        {
            if(replacement.Binding is not null)
            {
                return false;
            }

            state = RewriteSlots(proof.Array, current => current == index ? null : current);
            return true;
        }

        var remaining = Grants.Except(previous);
        var carried = Carried.Remove((slot, lender));
        if(replacement.Binding is { } binding)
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