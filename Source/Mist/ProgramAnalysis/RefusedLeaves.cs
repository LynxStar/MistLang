using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The leaves of a body that HandOutAnalyzer or ClrBoundaryAnalyzer (<see cref="HandOuts.For"/>), SlotMoveAnalyzer
/// (<see cref="SlotMoves"/>) or PositionAnalyzer (a coalescing assignment used as a value) reports, which the ownership flow,
/// destinations and owned returns read as unmoved.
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

            var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
            var statements = nodes.OfType<ExpressionStatement>().Select(statement => statement.Expression).ToHashSet(ReferenceEqualityComparer.Instance);
            refused.UnionWith(nodes.OfType<AssignmentExpression>().Where(assignment => assignment.IsCoalescing && !statements.Contains(assignment)));
            return refused;
        });
    }
}