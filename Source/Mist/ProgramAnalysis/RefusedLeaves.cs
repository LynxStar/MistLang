using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The values a body's ownership flow, destinations and owned returns leave alone because another rule refuses them
/// outright: a hand-out (<see cref="HandOuts"/>) or a move out of an owning slot (<see cref="SlotMoves"/>). Tier inference
/// reads <see cref="HandOuts"/> alone, because a slot move is judged against what inference decided.
/// </summary>
internal static class RefusedLeaves
{
    public static IReadOnlySet<Expression> For(object root, AnalysisContext context)
    {
        return FlowGraphs.Shared.RefusedOf(root, body =>
        {
            var refused = new HashSet<Expression>(HandOuts.For(body, context), ReferenceEqualityComparer.Instance);

            foreach(var move in SlotMoves.For(body, context))
            {
                _ = refused.Add(move.Leaf);
            }

            return refused;
        });
    }
}