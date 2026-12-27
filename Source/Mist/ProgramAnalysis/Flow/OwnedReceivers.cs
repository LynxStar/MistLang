using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// A member whose receiver is <c>owned</c> takes it as an <c>owned</c> parameter (owned-fields Requirement 17.13):
/// the member releases a linear receiver on every way out that still holds it, and the caller gives it up where
/// the call can no longer fail to begin. A <c>Drop</c> is the release itself and takes nothing here.
/// </summary>
internal static class OwnedReceivers
{
    public static (object Owner, IMistType Type)? Of(FlowGraphs flowGraphs, Method method)
    {
        return LentValues.TakesThis(flowGraphs, method) ? Declared(flowGraphs, method) : null;
    }

    public static (object Owner, IMistType Type)? Declared(FlowGraphs flowGraphs, Method method)
    {
        if(method is Constructor or { Modifiers.IsStatic: true } or { Name: "Drop" })
        {
            return null;
        }

        var (owner, type) = method.DeclaringBlock is { Receiver: { } self } block
            ? (self, block.ResolvedReceiverType ?? self.Type)
            : (BodyView.ThisRoot, (IMistType?)method.DeclaringType);
        return type is not null && LocalLifetimes.IsTracked(flowGraphs, type) ? (owner, type) : null;
    }

    public static bool Takes(FlowGraphs flowGraphs, InvocationExpression call)
    {
        return call.Method is { } method && Of(flowGraphs, method) is not null;
    }

    public static IReadOnlyList<Expression> OperandsOf(FlowGraphs flowGraphs, InvocationExpression call)
    {
        return Takes(flowGraphs, call) && Operands.ReceiverOf(call) is { } receiver ? [receiver, .. call.Arguments] : call.Arguments;
    }
}