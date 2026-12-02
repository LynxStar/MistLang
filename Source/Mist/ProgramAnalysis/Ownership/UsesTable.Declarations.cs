using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static readonly Func<FlowStep, BodyView, ImmutableArray<Call>> Ends = (step, _) => throw Row.Missing(step.Node.GetType());

    private static Row[] Declarations()
    {
        return
        [
            Row.Unwritten<LocalDeclarationStatement>(),
            Row.Unwritten<TupleDeconstructionStatement>(),
            Row.Unwritten<ExpressionStatement>(),
            Row.Unwritten<ReturnStatement>(),
            Row.Unwritten<Block>(),
            Row.Unwritten<ForStatement>(),
            Row.Unwritten<IfStatement>(),
            Row.Unwritten<WhileStatement>(),
            Row.Unwritten<ForEachStatement>(),
            Row.Unwritten<BreakStatement>(),
        ];
    }
}