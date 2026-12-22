using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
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
    public static (object Owner, IMistType Type)? Of(Method method)
    {
        return LentValues.TakesThis(method) ? Declared(method) : null;
    }

    public static (object Owner, IMistType Type)? Declared(Method method)
    {
        if(method is Constructor or { Modifiers.IsStatic: true } or { Name: "Drop" })
        {
            return null;
        }

        var (owner, type) = method.DeclaringBlock is { Receiver: { } self } block
            ? (self, block.ResolvedReceiverType ?? self.Type)
            : (BodyView.ThisRoot, (IMistType?)method.DeclaringType);
        return type is not null && LocalLifetimes.IsTracked(type) ? (owner, type) : null;
    }

    public static bool Takes(InvocationExpression call)
    {
        return call.Method is { } method && Of(method) is not null;
    }

    public static IReadOnlyList<Expression> OperandsOf(InvocationExpression call)
    {
        return Takes(call) && Operands.ReceiverOf(call) is { } receiver ? [receiver, .. call.Arguments] : call.Arguments;
    }
}