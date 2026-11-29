using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The values a body's ownership flow, destinations and owned returns leave alone because another rule refuses them
/// outright: a hand-out (<see cref="HandOuts"/>), a move out of an owning slot (<see cref="SlotMoves"/>), a holder stored into
/// its own field (<see cref="ExchangeAnalyzer.HolderStores"/>), or a read of a
/// <c>ref</c> local bound to a call whose <c>ref</c> return <see cref="DeclarationTiers.RefusesRefReturn"/> refuses. Tier
/// inference reads <see cref="HandOuts"/> alone, because a slot move is judged against what inference decided.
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
            refused.UnionWith(ExchangeAnalyzer.HolderStores(nodes, _ => LocalOwnership.For(body)).Select(store => store.Holder));
            refused.UnionWith(nodes.OfType<InvocationExpression>().Where(call => OwnedTypes.IsOwnedValue(call.Type, context.Model.Clones) && FlowGraphs.Shared.RefusesClosing(call.Node)));
            var statements = nodes.OfType<ExpressionStatement>().Select(statement => statement.Expression).ToHashSet(ReferenceEqualityComparer.Instance);
            refused.UnionWith(nodes.OfType<AssignmentExpression>().Where(assignment => assignment.IsCoalescing && !statements.Contains(assignment)));
            var aliases = new HashSet<LocalVariable>(
                nodes.OfType<LocalDeclarationStatement>()
                    .Where(declaration => declaration is { Local.IsRef: true, Initializer: { } initializer }
                        && OwnershipAnalyzer.Unwrapped(initializer) is InvocationExpression { Signature: { } called } && DeclarationTiers.RefusesRefReturn(called))
                    .Select(declaration => declaration.Local),
                ReferenceEqualityComparer.Instance);
            refused.UnionWith(nodes.OfType<LocalReferenceExpression>().Where(read => aliases.Contains(read.Local)));
            return refused;
        });
    }
}