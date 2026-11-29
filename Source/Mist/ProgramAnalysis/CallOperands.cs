using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

internal sealed record CallOperand(Expression Operand, OwnershipFlow.Action Action, bool Copied, bool ByLocation = false);

/// <summary>
/// What a call does to each operand it evaluates before it runs, in evaluation order: the receiver at the callee's this-tier,
/// then each argument at the tier <see cref="CallArgument.Taken"/> gives it, so a .NET argument is a move. An operand that is
/// only read, or an <c>out</c> argument, is left out. <see cref="CallOperand.Copied"/> marks an operand evaluated into a copy
/// of a struct holding an owned value, a by-value <c>frozen</c> lend or a move, which a later operand would make stale.
/// </summary>
internal static class CallOperands
{
    public static IReadOnlyList<CallOperand> Of(object call, ThisTiers tiers)
    {
        var operands = new List<CallOperand>();

        if(call is InvocationExpression invocation && ThisTiers.ReceiverOf(invocation) is { } receiver
            && OwnershipFlow.ReceiverAction(invocation, tiers) is var acting and not OwnershipFlow.Action.Read)
        {
            operands.Add(new CallOperand(receiver, acting, Copied: false));
        }

        foreach(var (argument, parameter, taken) in CallArguments.WithContext(call, OwnedSlots.Clones))
        {
            if(OwnershipFlow.CallAction(argument, taken) is { } action and not OwnershipFlow.Action.Read)
            {
                operands.Add(new CallOperand(argument, action, Copied(argument, action), LendingConvention.PassesLocation(parameter)));
            }
        }

        return operands;
    }

    public static bool OnThis(InvocationExpression invocation)
    {
        return invocation is { Receiver: MethodReferenceExpression, Method: { Modifiers.IsStatic: false } method }
            && (method.DeclaringType is not null || method.DeclaringBlock is not null || (method is { Body: { } body } && ThisReach.Reaches(body)));
    }

    private static bool Copied(Expression argument, OwnershipFlow.Action action)
    {
        return action is OwnershipFlow.Action.Freeze or OwnershipFlow.Action.Move && ThisTiers.IsValue(argument.Type) && OwnedSlots.IsOwnedValue(argument.Type);
    }
}