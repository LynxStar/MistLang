using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<SwapExpression, IReadOnlyList<SwappedHolding>> swaps = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<SwappedHolding> SwappedAt(SwapExpression swap)
    {
        return swaps.GetValueOrDefault(swap) ?? [];
    }

    internal void Swap(SwapExpression swap, IReadOnlyList<SwappedHolding> swapped)
    {
        RequireWritable();
        swaps[swap] = swapped;
        foreach(var side in swapped)
        {
            _ = changing.Add(side.Owner);
            if(side.Source is { } source && side.Holding.HasFlag(Holding.Owned))
            {
                Owe(source, isReached: false);
            }
        }
    }
}