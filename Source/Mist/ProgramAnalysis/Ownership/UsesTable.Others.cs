using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Row[] Others()
    {
        return
        [
            Row.For<ArrayCreationExpression>(Yielded, (node, _, view) => Gathering([], _ => null, UseAction.Move, YieldedBy(node, view), view)),
            Row.Inert<StackallocExpression>(Stands.Copy),
            Row.Inert<RangeExpression>(Stands.Copy),
            Row.Inert<LiteralExpression>(Stands.Copy).PreservingGuardsOnEvaluation(),
            Row.Inert<RegexLiteralExpression>(Stands.Copy),
            Row.Inert<VoidLiteralExpression>(Stands.Copy).PreservingGuardsOnEvaluation(),
            Row.Inert<TypeLiteralExpression>(Stands.Copy),
            Row.Inert<TypeReferenceExpression>(Stands.Nothing),
            Row.Inert<NamespaceReferenceExpression>(Stands.Nothing),
            Row.Inert<MethodReferenceExpression>(Stands.Nothing),
            Row.Inert<ErrorExpression>(Stands.Nothing),
            Row.Inert<UnresolvedExpression>(Stands.Nothing),
            Row.Inert<UnboundLambdaExpression>(Stands.Nothing),
            Row.Inert<UnboundContextualExpression>(Stands.Nothing),
            Row.Inert<UnsupportedStatement>(Stands.Nothing),
        ];
    }
}