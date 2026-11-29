using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The expressions whose task may still run after they are evaluated, and so may hold what they were lent
/// (ownership-v3 Requirement 12.2): a call to an async member, or to an abstract slot whose implementation may be one,
/// that answers a task; a call answering a task whose member reads an owned value from context (<see cref="ContextReads"/>),
/// which that task may read after the call returns; a lift; and an async block. A suppression only keeps its operand's task from being awaited, so it
/// is the place that task passes through, not a producer of its own.
/// </summary>
internal static class Producers
{
    public static bool Is(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Method: { } method } call => TaskResult.Awaits(call.Type) && (Async(method.SourceDeclaration ?? method) || FlowGraphs.Shared.Reads.OwnedReadsAt(call, method).Any()),
            AsyncExpression { IsLift: true } or AsyncBlockExpression => true,
            _ => false,
        };
    }

    private static bool Async(Method method)
    {
        return method.Modifiers.IsAsync || method.DeclaringType is AbstractType;
    }
}