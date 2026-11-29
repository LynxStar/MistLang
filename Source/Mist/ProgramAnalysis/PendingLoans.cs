using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed record PendingOperand(Expression? Operand, OwnershipFlow.Lease Kind);

/// <summary>
/// What a producer's task holds while it is pending (ownership-v3 Requirement 12.2): each owned value its call lends, read
/// from <see cref="CallOperands.Of"/>, and the <c>this</c> a bare call lends, which has no operand. A borrow, which a lend
/// by location is, a write and a slot borrow leave the lender lent borrowed, since the task may change or replace it at
/// any point until it completes; a freeze leaves it frozen; and a view leaves a class lender copied, which forbids
/// changing it, while a struct is lent by value and stays frozen. A move is no loan. A lift or an async block lends what
/// <see cref="AsyncUses"/> admits: the operands of the functor's call, or of each call the block makes on what it does not
/// declare itself. A call whose context clause reads an owned value a <c>with</c> around it installs lends that value borrowed,
/// as an explicit argument of it would: the <c>with</c> binding, or the value a <c>with</c> names without one.
/// </summary>
internal static class PendingLoans
{
    public static IReadOnlyList<PendingOperand> Operands(Expression producer, ThisTiers tiers, IMistType? enclosing = null, IReadOnlyDictionary<object, object>? parents = null)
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

            if(parents is not null)
            {
                operands.AddRange(Installed(call, parents).Select(installed => new PendingOperand(installed, OwnershipFlow.Lease.Borrowed)));
            }
        }

        if(parents is not null)
        {
            operands.AddRange(operands.Select(operand => Taken(operand.Operand, producer, parents)).OfType<Expression>().ToList()
                .Select(installation => new PendingOperand(installation, OwnershipFlow.Lease.Borrowed)));
        }

        return operands;
    }

    /// <summary>
    /// The installation a loan of a local made inside a <c>with</c> that takes that local without a binding is also a loan of:
    /// the scope ends the local's value at its exit, so the task holds what the scope releases, as it would hold a binding.
    /// </summary>
    private static Expression? Taken(Expression? operand, Expression producer, IReadOnlyDictionary<object, object> parents)
    {
        if(operand is null || Root(operand) is not { } lender)
        {
            return null;
        }

        for(var current = (object)producer; parents.TryGetValue(current, out var parent); current = parent)
        {
            if(parent is WithBlockStatement { Binding: null } scope && ReferenceEquals(scope.Body, current)
                && OwnershipAnalyzer.Resolved(scope.Value) is LocalReferenceExpression { Local: var taken } && ReferenceEquals(taken, lender) && Owns(taken))
            {
                return new LocalReferenceExpression(scope.Value.Node, Installation(scope));
            }
        }

        return null;
    }

    private static bool Owns(LocalVariable local)
    {
        return OwnedTypes.IsOwnedValue(local.Type, OwnedSlots.Clones) && !local.IsRef && !local.IsContextBound
            && local.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
            && local.Parameter is not { Modifier: { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed } };
    }

    private static LocalVariable? Root(Expression operand)
    {
        var current = OwnershipAnalyzer.Unwrapped(operand);

        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current is LocalReferenceExpression { Local: var local } && !Temporaries.TryGetValue(local, out _) ? local : null;
    }

    public static IEnumerable<Expression> Installed(Expression call, IReadOnlyDictionary<object, object> parents)
    {
        if(call is not InvocationExpression { Method: { } callee } invocation)
        {
            yield break;
        }

        foreach(var key in Keys(invocation, callee))
        {
            if(Installing(call, key, parents) is { } scope)
            {
                yield return scope.Binding is { } named ? new LocalReferenceExpression(scope.Value.Node, named)
                    : OwnershipAnalyzer.Unwrapped(scope.Value) is LocalReferenceExpression or MemberAccessExpression or FieldReferenceExpression or ThisExpression ? scope.Value
                    : new LocalReferenceExpression(scope.Value.Node, Installation(scope));
            }
        }
    }

    public static IEnumerable<IMistType> Keys(InvocationExpression call, Method callee)
    {
        var bindings = (callee.SourceDeclaration ?? callee).ContextBindingsList;
        return bindings.Select((binding, index) => index < call.ContextTypes.Count ? call.ContextTypes[index] : binding.ContextType)
            .Where(key => OwnedTypes.IsOwnedValue(key, OwnedSlots.Clones));
    }

    public static WithBlockStatement? Temporary(Expression? operand)
    {
        return operand is LocalReferenceExpression { Local: var local } && Temporaries.TryGetValue(local, out var scope) ? scope : null;
    }

    private static readonly ConditionalWeakTable<WithBlockStatement, LocalVariable> Installations = [];

    private static readonly ConditionalWeakTable<LocalVariable, WithBlockStatement> Temporaries = [];

    private static LocalVariable Installation(WithBlockStatement scope)
    {
        return Installations.GetValue(scope, installing =>
        {
            var local = new LocalVariable($"the {TypeDisplay.Mist(installing.KeyType)} the with installs", installing.KeyType);
            Temporaries.AddOrUpdate(local, installing);
            return local;
        });
    }

    public static WithBlockStatement? Installing(object node, IMistType key, IReadOnlyDictionary<object, object> parents)
    {
        for(var current = node; parents.TryGetValue(current, out var parent); current = parent)
        {
            if(parent is WithBlockStatement scope && ReferenceEquals(scope.Body, current) && ContextKeys.Same(scope.KeyType, key))
            {
                return scope;
            }
        }

        return null;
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