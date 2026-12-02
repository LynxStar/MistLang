using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The one walk of ownership-v3 Requirement 21. It is handed uses and never a model node, so no construct
/// has a rule of its own here: what a statement does is the uses table's to say, and whether a use is
/// allowed is <see cref="OwnershipTable"/>'s.
/// </summary>
internal sealed class OwnershipWalk(Func<FlowStep, StepUses> uses) : IFlowLattice<OwnershipState>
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

    public IEnumerable<Refusal> Judge(OwnershipState state, FlowStep step)
    {
        var found = uses(step);
        var entering = state.Ending(found.Ends);

        for(var i = 0; i < found.Uses.Length; i++)
        {
            var beside = entering;

            for(var other = 0; other < found.Uses.Length; other++)
            {
                if(other != i)
                {
                    beside = beside.After(found.Uses[other], TheCall);
                }
            }

            if(Judge(beside, found.Uses[i]) is { } refusal)
            {
                yield return refusal;
            }
        }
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
        var found = uses(step);

        return found.Uses.Aggregate(state.Ending(found.Ends), (current, use) => current.After(use));
    }
}