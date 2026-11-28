using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The receiver a call consumes: one whose member requires <c>this</c> owned, a type's own parameterless <c>Drop()</c> or a
/// task's await on an Owned_Value, which end the value, or a local function that hands <c>this</c> on.
/// </summary>
internal static class Consumers
{
    public static Expression? Receiver(InvocationExpression invocation, ThisTiers tiers, CloneDerivation clones)
    {
        if(ThisTiers.ReceiverOf(invocation) is not { } receiver || invocation.Method is not { Modifiers.IsStatic: false } method)
        {
            return null;
        }

        return OwnershipFlow.Consumes(invocation, tiers)
            || (method is { Name: "Drop", ParametersList.Count: 0 } && OwnedTypes.IsOwnedValue(receiver.Type, clones))
            || (TaskResult.IsDrop(method) && OwnedTypes.IsOwnedValue(receiver.Type, clones))
            ? receiver
            : null;
    }
}