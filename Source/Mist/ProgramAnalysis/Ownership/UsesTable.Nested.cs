using System.Collections.Immutable;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    internal static ImmutableArray<Use> ContextArguments(MemberSignature called, object at, BodyView view)
    {
        return called.Reads.IsEmpty ? [] : throw new NotSupportedException($"The uses table has no context arguments written: {at.GetType().Name} under a {view.This} receiver.");
    }

    internal static ImmutableArray<Call> WithExit(WithBlockStatement installation, BodyView view)
    {
        throw new NotSupportedException($"The uses table has no with exit written: {installation.GetType().Name} under a {view.This} receiver.");
    }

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