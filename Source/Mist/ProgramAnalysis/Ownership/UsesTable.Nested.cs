using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Row[] Nested()
    {
        return
        [
            Row.Unwritten<AsyncExpression>(),
            Row.Unwritten<AsyncBlockExpression>(),
            Row.Unwritten<LambdaExpression>(),
            Row.Unwritten<FunctionReferenceExpression>(),
            Row.Unwritten<MethodGroupExpression>(),
            Row.Unwritten<LocalFunctionStatement>(),
            Row.Unwritten<WithBlockStatement>(),
        ];
    }
}