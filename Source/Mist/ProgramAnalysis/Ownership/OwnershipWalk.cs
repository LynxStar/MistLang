using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The one walk of ownership-v3 Requirement 21. It is handed calls and never a model node, so no construct
/// has a rule of its own here: what a statement does is the uses table's to say, and whether a use is
/// allowed is <see cref="OwnershipTable"/>'s. A refused use is not applied, so a larger entering state can
/// leave a smaller one; <see cref="Widen"/> keeps a loop's entry growing so that the solver still ends.
/// Where several marks or grants refuse one use, the reason named is the outermost moved value, then the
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
        _ = Step(state, made, refused, dropRead);

        return new StepRefusals([.. refused], [.. made.SelectMany(call => call.Refused)]);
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

    private OwnershipState Run(OwnershipState entering, Call call, List<Refusal>? refused, Action<Use>? dropRead)
    {
        var after = entering;
        var allowed = new List<Use>();
        var checkedState = entering;

        foreach(var move in call.PossibleMoves)
        {
            checkedState = checkedState.Join(entering.After(move));
        }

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

            var refusal = Judge(checkedState, use, order) ?? Beside(entering, allowed, use);

            if(refusal is null)
            {
                allowed.Add(use);
            }
            else
            {
                refused?.Add(refusal);
            }

            if(refusal is null || use.Action == UseAction.End)
            {
                after = after.After(use);
            }
        }

        return after.Starting(call.Starts);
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

    private OwnershipState Step(OwnershipState state, ImmutableArray<Call> made, List<Refusal>? refused, Action<Use>? dropRead)
    {
        return made.Aggregate(state, (current, call) => Run(current.Ending(call.Releases), call, refused, dropRead));
    }
}