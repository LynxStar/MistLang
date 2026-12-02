using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The one walk of ownership-v3 Requirement 21. It is handed calls and never a model node, so no construct
/// has a rule of its own here: what a statement does is the uses table's to say, and whether a use is
/// allowed is <see cref="OwnershipTable"/>'s.
/// </summary>
internal sealed class OwnershipWalk(Func<FlowStep, ImmutableArray<Call>> calls) : IFlowLattice<OwnershipState>
{
    private static readonly object TheCall = new();

    public static Refusal? Judge(OwnershipState state, Use use)
    {
        if(!OwnershipTable.HolderAllows(use.Holder, use.Action, use.Place.IsField))
        {
            return new Refusal(use, Holder: use.Holder);
        }

        foreach(var moved in state.Moved.Keys)
        {
            if(moved.IsAncestorOf(use.Place) || use.Place.IsAncestorOf(moved) || (moved == use.Place && !OwnershipTable.StateAllows(PlaceState.Moved, use.Action)))
            {
                return new Refusal(use, Moved: moved);
            }
        }

        foreach(var grant in state.Grants)
        {
            var reaches = grant.Lender == use.Place || grant.Lender.IsAncestorOf(use.Place) || use.Place.IsAncestorOf(grant.Lender);

            if(reaches && !OwnershipTable.StateAllows(OwnershipTable.Lent(grant.Tier), use.Action))
            {
                return new Refusal(use, Lent: grant);
            }
        }

        return null;
    }

    public IReadOnlyList<Refusal> Judge(OwnershipState state, FlowStep step)
    {
        var refused = new List<Refusal>();
        _ = Step(state, step, refused);

        return refused;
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
        return Step(state, step, refused: null);
    }

    private static OwnershipState Run(OwnershipState entering, Call call, List<Refusal>? refused)
    {
        var after = entering;
        var allowed = new List<Use>();

        foreach(var use in call.Uses)
        {
            var refusal = Judge(entering, use) ?? Beside(entering, allowed, use);

            if(refusal is null)
            {
                allowed.Add(use);
            }
            else
            {
                refused?.Add(refusal.Value);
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
            if((Judge(entering.After(other, TheCall), use) ?? Judge(entering.After(use, TheCall), other)) is { } refusal)
            {
                return refusal with { Use = use, Beside = other };
            }
        }

        return null;
    }

    private OwnershipState Step(OwnershipState state, FlowStep step, List<Refusal>? refused)
    {
        return calls(step).Aggregate(state, (current, call) => Run(current.Ending(call.Releases), call, refused));
    }
}