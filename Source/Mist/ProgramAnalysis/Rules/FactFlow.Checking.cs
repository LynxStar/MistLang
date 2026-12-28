using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    internal sealed class ClosureEntries
    {
        private readonly Dictionary<object, List<FactState>> entries = new(ReferenceEqualityComparer.Instance);

        public void Record(object closure, FactState state)
        {
            if(!entries.TryGetValue(closure, out var states) || state.CheckingDepth < states[0].CheckingDepth)
            {
                entries[closure] = [state];
            }
            else if(state.CheckingDepth == states[0].CheckingDepth)
            {
                states.Add(state);
            }
        }

        public IEnumerable<KeyValuePair<object, List<FactState>>> All => entries;
    }

    private sealed class Checking(FactFlow flow) : IFlowLattice<FactState>
    {
        public FactState EnterUnreachable(FactState state, int depth)
        {
            return state with { CheckingDepth = depth, SeenClosures = [] };
        }

        public FactState Transfer(FactState state, FlowStep step)
        {
            var after = flow.Transfer(state, step);
            if(!after.Bag.Unreachable)
            {
                return after;
            }

            // Give the written assumption priority over conflicting incoming bounds without making every proof vacuous.
            var hypothetical = EnterUnreachable(state, state.CheckingDepth + 1);
            var assumed = flow.Transfer(hypothetical with { Bag = Bag.Empty }, step);
            if(assumed.Bag.Unreachable)
            {
                return hypothetical;
            }

            var bag = assumed.Bag;
            foreach(var fact in state.Bag.Common)
            {
                var combined = bag.Add(fact);
                if(!combined.Unreachable)
                {
                    bag = combined;
                }
            }

            var alternatives = bag.AddAlternatives(state.Bag.Alternatives);
            return assumed with { Bag = alternatives.Unreachable ? bag : alternatives };
        }

        public FactState Join(FactState left, FactState right)
        {
            if(left.CheckingDepth != right.CheckingDepth)
            {
                return left.CheckingDepth < right.CheckingDepth ? left : right;
            }

            return flow.Join(left, right);
        }

        public bool Same(FactState left, FactState right)
        {
            return left.CheckingDepth == right.CheckingDepth && flow.Same(left, right);
        }

        public FactState PrepareWiden(FactState joined, FactState incoming, FlowBlock header)
        {
            return flow.PrepareWiden(joined, incoming, header);
        }

        public FactState Widen(FactState previous, FactState joined, int round)
        {
            return flow.Widen(previous, joined, round);
        }
    }
}