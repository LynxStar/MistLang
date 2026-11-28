using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

internal sealed record PendingOperand(Expression? Operand, OwnershipFlow.Lease Kind);

/// <summary>
/// What a producer's task holds while it is pending (ownership-v3 Requirement 12.2): each owned value its call lends, read
/// from <see cref="CallOperands.Of"/>, and the <c>this</c> a bare call lends, which has no operand. A borrow, which a lend
/// by location is, a write and a slot borrow leave the lender lent borrowed, since the task may change or replace it at
/// any point until it completes; a freeze leaves it frozen; and a view leaves a class lender copied, which forbids
/// changing it, while a struct is lent by value and stays frozen. A move is no loan, and a lift or a block lends nothing
/// here: the rule that admits their operands decides what they hold.
/// </summary>
internal static class PendingLoans
{
    public static IReadOnlyList<PendingOperand> Operands(Expression producer, ThisTiers tiers, IMistType? enclosing = null)
    {
        if(producer is not InvocationExpression call || !Producers.Is(call))
        {
            return [];
        }

        var operands = new List<PendingOperand>();

        foreach(var operand in CallOperands.Of(call, tiers).Where(operand => OwnedTypes.IsOwnedValue(operand.Operand.Type, OwnedSlots.Clones)))
        {
            if(Kind(operand.Action, operand.Operand.Type) is { } kind)
            {
                operands.Add(new PendingOperand(operand.Operand, kind));
            }
        }

        if(ThisTiers.ReceiverOf(call) is null && CallOperands.OnThis(call) && (call.Method?.DeclaringType ?? (call.Method is { DeclaringBlock: null } ? enclosing : null)) is { } declaring
            && OwnedTypes.IsOwnedValue(declaring, OwnedSlots.Clones) && Kind(OwnershipFlow.ReceiverAction(call, tiers), declaring) is { } lent)
        {
            operands.Add(new PendingOperand(null, lent));
        }

        return operands;
    }

    public static OwnershipFlow.Lease? Kind(OwnershipFlow.Action action, IMistType type)
    {
        return action switch
        {
            OwnershipFlow.Action.Borrow or OwnershipFlow.Action.Write or OwnershipFlow.Action.SlotBorrow => OwnershipFlow.Lease.Borrowed,
            OwnershipFlow.Action.Freeze => OwnershipFlow.Lease.Frozen,
            OwnershipFlow.Action.View => ThisTiers.IsValue(type) ? OwnershipFlow.Lease.Frozen : OwnershipFlow.Lease.Copied,
            _ => null,
        };
    }
}