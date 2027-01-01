using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// A member whose receiver is <c>owned</c> takes it as an <c>owned</c> parameter (owned-fields Requirement 17.13):
/// the member releases a linear receiver on every way out that still holds it, and the caller gives it up where
/// the call can no longer fail to begin. A <c>Drop</c> is the release itself, so it has no owner here.
/// </summary>
internal static class OwnedReceivers
{
    public static (object Owner, IMistType Type)? Of(FlowGraphs flowGraphs, Method method)
    {
        return TakesThis(method, flowGraphs.Check()?.Signatures) ? Declared(flowGraphs, method) : null;
    }

    public static (object Owner, IMistType Type)? Declared(FlowGraphs flowGraphs, Method method)
    {
        if(method is Constructor or { Modifiers.IsStatic: true } || OwnedTypes.IsDrop(method))
        {
            return null;
        }

        var (owner, type) = method.DeclaringBlock is { Receiver: { } self } block
            ? (self, block.ResolvedReceiverType ?? self.Type)
            : (BodyView.ThisRoot, (IMistType?)method.DeclaringType);
        return type is not null && LocalLifetimes.IsTracked(flowGraphs, type) ? (owner, type) : null;
    }

    public static Expression? Dropped(object site)
    {
        return site is InvocationExpression { Method: { } method, Receiver: MemberAccessExpression access } && OwnedTypes.IsDrop(method)
            ? access.Receiver : null;
    }

    public static bool TakesThis(Method method, Signatures? signatures)
    {
        return OwnedTypes.IsDrop(method) || method.DeclaredThisTier is ThisTier.Owned || signatures?.Of(method).Level is ThisTier.Owned;
    }
}