using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Row[] Stores()
    {
        return
        [
            Row.Unwritten<AssignmentExpression>(),
            Row.Unwritten<CompoundAssignmentExpression>(),
            Row.Unwritten<SwapExpression>(),
            Row.Unwritten<ReplaceExpression>(),
            Row.Unwritten<ResultIdentityExpression>(),
            Row.Unwritten<SpreadExpression>(),
            Row.Unwritten<ResultPropagationExpression>(),
            Row.Unwritten<ResultConstructionExpression>(),
            Row.Unwritten<CoalesceExpression>(),
            Row.Unwritten<SwitchExpression>(),
            Row.Unwritten<SwitchArm>(),
            Row.Unwritten<TupleLiteralExpression>(),
            Row.Unwritten<ArrayLiteralExpression>(),
            Row.Unwritten<AnonymousObjectExpression>(),
            Row.Unwritten<DefaultExpression>(),
            Row.Unwritten<InterpolatedStringExpression>(),
            Row.Unwritten<InterpolatedStringHole>(),
            Row.Unwritten<InterpolatedStringText>(),
        ];
    }
}