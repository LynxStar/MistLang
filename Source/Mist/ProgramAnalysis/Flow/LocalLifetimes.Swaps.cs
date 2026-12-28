using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class LocalLifetimes
{
    private List<SwappedHolding> Swapped(Holdings state, FlowStep step)
    {
        var swapped = new List<SwappedHolding>();
        if(step is not { Kind: FlowStepKind.Evaluate, Node: SwapExpression swap })
        {
            return swapped;
        }

        foreach(var (target, value) in SourceWrite.ExchangePairs(swap))
        {
            if(owners.AliasableAt(target) is Field field && state.ContainsKey(field))
            {
                var source = owners.AliasableAt(value) as Field;
                swapped.Add(source is not null && state.TryGetValue(source, out var holding)
                    ? new(field, source, holding) : new(field, null, Holding.Owned));
            }
        }

        return swapped;
    }

    private static void RecordSwap(SwapExpression swap, List<SwappedHolding> swapped, Holdings state, LifetimePlan plan)
    {
        if(swapped.Exists(side => state[side.Owner] != side.Holding || side.Holding == (Holding.Owned | Holding.Unowned)))
        {
            plan.Swap(swap, swapped);
        }
    }
}