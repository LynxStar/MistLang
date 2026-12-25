using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// What a swap leaves its slot holding. A relevant value may already have been handed on along only some paths, and
/// then the slot receiving it takes the answer its source kept at run time.
/// </summary>
internal readonly record struct SwappedHolding(object Owner, object? Source, Holding Holding);

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<SwapExpression, IReadOnlyList<SwappedHolding>> swaps = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<SwappedHolding> SwappedAt(SwapExpression swap)
    {
        return swaps.GetValueOrDefault(swap) ?? [];
    }

    internal void Swap(SwapExpression swap, IReadOnlyList<SwappedHolding> swapped)
    {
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