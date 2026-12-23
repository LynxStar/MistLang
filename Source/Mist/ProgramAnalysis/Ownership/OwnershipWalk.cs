using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The one walk of ownership-v3 Requirement 21. It is handed calls and never a model node, so no construct
/// has a rule of its own here: what a statement does is the uses table's to say, and whether a use is
/// allowed is <see cref="OwnershipTable"/>'s. A refused use other than an End is not applied, so a larger
/// entering state can leave a smaller one; <see cref="Widen"/> keeps a loop's entry growing so that the solver
/// still ends. Where several marks or grants refuse one use, the reason named is the outermost moved value, then the
/// most restrictive grant, then the earliest in <paramref name="order"/>, never the order a set happens to
/// enumerate in.
/// </summary>
internal sealed class OwnershipWalk(Func<FlowStep, ImmutableArray<Call>> calls, Func<object, int>? order = null) : IFlowLattice<OwnershipState>
{
    private static readonly object TheCall = new();

    public static Refusal? Judge(OwnershipState state, Use use, Func<object, int>? order = null)
    {
        if(!OwnershipTable.HolderAllows(use.Holder, use.Action, use.Place.Path.Length))
        {
            return new Refusal(use, Holder: use.Holder);
        }

        var position = order ?? (_ => 0);
        var marks = state.Moved
            .Where(mark => mark.Key.IsAncestorOf(use.Place) || use.Place.IsAncestorOf(mark.Key) || (mark.Key == use.Place && !OwnershipTable.StateAllows(PlaceState.Moved, use.Action)))
            .OrderBy(mark => mark.Key.Path.Length)
            .ThenBy(mark => position(mark.Value))
            .ToList();

        if(marks.Count > 0)
        {
            return new Refusal(use, Moved: marks[0].Key, MovedAt: marks[0].Value);
        }

        var grants = state.Grants
            .Where(grant => grant.Lender == use.Place || grant.Lender.IsAncestorOf(use.Place) || use.Place.IsAncestorOf(grant.Lender))
            .Where(grant => !OwnershipTable.StateAllows(OwnershipTable.Lent(grant.Tier), use.Action))
            .OrderByDescending(grant => OwnershipTable.Lent(grant.Tier))
            .ThenBy(grant => position(grant.At))
            .ToList();

        return grants.Count > 0 ? new Refusal(use, Lent: grants[0]) : null;
    }

    public StepRefusals Judge(OwnershipState state, FlowStep step, Action<Use>? dropRead = null)
    {
        var refused = new List<Refusal>();
        var made = calls(step);
        var rows = made.SelectMany(call => call.Refused).ToList();
        _ = Step(state, made, refused, dropRead, rows);

        return new StepRefusals([.. refused], [.. rows]);
    }

    public OwnershipState Join(OwnershipState left, OwnershipState right)
    {
        return left.Join(right);
    }

    public bool Same(OwnershipState left, OwnershipState right)
    {
        return left.Same(right);
    }

    public OwnershipState Transfer(OwnershipState state, FlowStep step)
    {
        return Step(state, calls(step), refused: null, dropRead: null);
    }

    public OwnershipState Widen(OwnershipState previous, OwnershipState joined, int round)
    {
        return previous.Join(joined);
    }

    private OwnershipState Run(OwnershipState entering, Call call, List<Refusal>? refused, Action<Use>? dropRead, List<RowRefusal>? rows)
    {
        var destination = call.Destination;
        if(call.RequiredLoan is { } promised)
        {
            var loanProven = promised.Whole
                ? entering.OriginatesAt(promised.Holder, promised.Lender)
                : entering.CarriesLoan(promised.Holder, promised.Lender);
            if(!loanProven)
            {
                rows?.Add(new RowRefusal(RowReason.RetainedArrayLease, promised.At, "the result must carry the declared parameter loan on every path"));
                return entering;
            }

            if(!promised.Whole)
            {
                destination = new RetainedDestination(promised.At, lender => entering.OriginatesAt(lender, promised.Lender));
            }
        }

        var after = entering;
        if(call.SlotChange is { } change && !entering.TryChangeSlots(change, out after))
        {
            rows?.Add(new RowRefusal(RowReason.RetainedArrayLease, change.At, "the displaced loan must have a known lender for this array slot on every path"));
            return entering;
        }

        var allowed = new List<Use>();

        foreach(var use in call.Uses)
        {
            if(!use.DropTargets.IsEmpty)
            {
                if(use.DropTargets.All(entering.HoldsNoValue))
                {
                    continue;
                }

                dropRead?.Invoke(use);
            }

            var refusal = Judge(entering, use, order) ?? Beside(entering, allowed, use);

            if(refusal is null)
            {
                if(!after.TryTransferRetained(use, use.Destination ?? destination, out after))
                {
                    rows?.Add(new RowRefusal(RowReason.RetainedArrayLease, use.At, "the destination must keep every retained lease within its lender's lifetime"));
                    continue;
                }

                allowed.Add(use);
            }
            else
            {
                refused?.Add(refusal);
            }

            if(refusal is null || use.Action == UseAction.End)
            {
                if(use.Action is UseAction.Borrow or UseAction.SlotBorrow)
                {
                    after = after.ForgetSlots(use.Place);
                }

                after = after.After(use, handoff: call.Handoff);
            }
        }

        if(call.SlotChange is not null && allowed.Count != call.Uses.Length)
        {
            return entering;
        }

        if(call.ForwardLoan is { } forwarded && allowed.Any(use => use.Place == forwarded.Source && use.Action == UseAction.Borrow))
        {
            if(call.RequiresRestore && !forwarded.Source.IsField
                && !entering.Carried.Any(pair => pair.Holder == forwarded.Source && pair.Lender.IsField))
            {
                rows?.Add(new RowRefusal(RowReason.RetainedArrayLease, forwarded.At, "growth requires the exclusive lease of one backing field on every path"));
            }

            after = after.ForwardLoan(forwarded.Source, forwarded.Destination, forwarded.At, call.RequiresRestore);
        }

        var facts = call.InvalidatesStorage ? entering.SlotFacts.Clear() : entering.SlotFacts;
        if(call.ProvenSlot is { } proven)
        {
            facts = facts.Add(proven).Add(proven with { RequiresVoid = false });
        }

        if(call.Starts is [var result] && !call.MayCarryFrom.IsEmpty)
        {
            after = after.BoundResult(call.MayCarryFrom, result);
        }

        return after.Starting(call.Starts).WithSlotFacts(facts);
    }

    private static Refusal? Beside(OwnershipState entering, List<Use> earlier, Use use)
    {
        foreach(var other in earlier)
        {
            if(Judge(entering.After(other, TheCall), use) is not null || Judge(entering.After(use, TheCall), other) is not null)
            {
                return new Refusal(use, Beside: other);
            }
        }

        return null;
    }

    private OwnershipState Step(OwnershipState state, ImmutableArray<Call> made, List<Refusal>? refused, Action<Use>? dropRead, List<RowRefusal>? rows = null)
    {
        foreach(var call in made)
        {
            if(call.ReturnToField is { } returned && !state.TryReturnField(returned.Origin, returned.Alias, returned.At, out state))
            {
                rows?.Add(new RowRefusal(RowReason.RetainedArrayLease, returned.At, "the assignment must return the field's own exclusive lease on every path, with no outstanding dependents"));
                continue;
            }

            if(call.RequiredSlot is { } required && !state.SlotFacts.Contains(required.Slot))
            {
                rows?.Add(new RowRefusal(RowReason.RetainedArrayLease, required.At, required.Slot.RequiresVoid ? "the destination slot must be proven void at this call" : "the overwritten slot must be proven free of tracked obligations"));
            }

            if(rows is not null && !call.Releases.IsDefaultOrEmpty)
            {
                foreach(var grant in state.Grants)
                {
                    if(grant.RequiresRestore && call.Releases.Contains(grant.Until))
                    {
                        rows.Add(new RowRefusal(RowReason.RetainedArrayLease, grant.At, "the grown array must be restored to its original field on every path"));
                    }
                }
            }

            state = Run(state.Continuing(call.Continues).Ending(call.Releases), call, refused, dropRead, rows);
        }

        return state;
    }
}