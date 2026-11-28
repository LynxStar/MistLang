using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal sealed record PendingOperand(Expression? Operand, OwnershipFlow.Lease Kind);

/// <summary>
/// What a producer's task holds while it is pending (ownership-v3 Requirement 12.2): each owned value its call lends, read
/// from <see cref="CallOperands.Of"/>, and the <c>this</c> a bare call lends, which has no operand. A borrow, which a lend
/// by location is, a write and a slot borrow leave the lender lent borrowed, since the task may change or replace it at
/// any point until it completes; a freeze leaves it frozen; and a view leaves a class lender copied, which forbids
/// changing it, while a struct is lent by value and stays frozen. A move is no loan. A lift or an async block lends what
/// <see cref="AsyncUses"/> admits: the operands of the functor's call, or of each call the block makes on what it does not
/// declare itself.
/// </summary>
internal static class PendingLoans
{
    public static IReadOnlyList<PendingOperand> Operands(Expression producer, ThisTiers tiers, IMistType? enclosing = null)
    {
        if(!Producers.Is(producer))
        {
            return [];
        }

        var operands = new List<PendingOperand>();
        var own = producer is AsyncBlockExpression block ? Captures.OwnNames([], [.. BodyWalker.DescendantsAndSelf(block.Body)]) : new HashSet<LocalVariable>();
        var calls = producer is InvocationExpression ? [producer] : AsyncUses.Calls(producer);

        foreach(var call in calls)
        {
            Lent(call, tiers, enclosing, own, operands);
        }

        return operands;
    }

    private static void Lent(Expression call, ThisTiers tiers, IMistType? enclosing, HashSet<LocalVariable> own, List<PendingOperand> operands)
    {
        foreach(var operand in CallOperands.Of(call, tiers).Where(operand => OwnedTypes.IsOwnedValue(operand.Operand.Type, OwnedSlots.Clones) && !Declared(operand.Operand, own)))
        {
            if(Kind(operand.Action, operand.Operand.Type) is { } kind)
            {
                operands.Add(new PendingOperand(operand.Operand, kind));
            }
        }

        if(call is InvocationExpression invocation && ThisTiers.ReceiverOf(invocation) is null && CallOperands.OnThis(invocation)
            && (invocation.Method?.DeclaringType ?? (invocation.Method is { DeclaringBlock: null } ? enclosing : null)) is { } declaring
            && OwnedTypes.IsOwnedValue(declaring, OwnedSlots.Clones) && Kind(OwnershipFlow.ReceiverAction(invocation, tiers), declaring) is { } lent)
        {
            operands.Add(new PendingOperand(null, lent));
        }
    }

    private static bool Declared(Expression operand, HashSet<LocalVariable> own)
    {
        var current = OwnershipAnalyzer.Unwrapped(operand);

        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current is LocalReferenceExpression reference && own.Contains(reference.Local);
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