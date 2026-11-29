using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What a task body may use of its enclosing scope (ownership-v3 Requirement 12.3): an owned local, a lease or <c>this</c>
/// only as an operand its task lends under 12.2. Under the <c>async</c> functor that is an operand of the functor's call, as
/// <see cref="CallOperands"/> reads it, or the <c>this</c> a bare call lends; in an async block it is a lending argument or
/// receiver of a call the block makes, a lift's call among them, since the block runs after the statement that made it and
/// a move inside it would end the value at an unknown point, and a call in it that leaves a task running lends only when
/// that task completes inside the block, because nothing follows a task out of the block that the lend could end with. An
/// operand is an owned value the call is given, read through transparent conversions, a clone the call is given in its
/// place without a copy or one made where the lift stands, and the fields of the value it is rooted at: a value the task
/// changes inside an owned value is no operand, since no loan holds it. Any other nested closure, lift or block is a task
/// body of its own, so what it uses is not an operand of the enclosing one.
/// </summary>
internal static class AsyncUses
{
    public static object? Body(object task)
    {
        return task switch
        {
            AsyncExpression lifted => lifted.Operand,
            AsyncBlockExpression block => block.Body,
            _ => null,
        };
    }

    public static Expression? Call(AsyncExpression lifted)
    {
        var operand = OwnershipAnalyzer.Unwrapped(lifted.Operand);
        return operand is InvocationExpression || CallArguments.Of(operand, OwnedSlots.Clones) is not null ? operand : null;
    }

    public static IEnumerable<object> Calls(object task)
    {
        if(task is AsyncExpression lifted)
        {
            return Call(lifted) is { } call ? [call] : [];
        }

        if(task is not AsyncBlockExpression block)
        {
            return [];
        }

        var parents = OwnershipAnalyzer.Parents(block.Body);
        var own = Own(block.Body).ToList();
        var nested = own.SelectMany(BodyWalker.ChildrenOf).OfType<AsyncExpression>().Where(lift => lift.IsLift && Completes(lift, parents)).Select(Call).OfType<Expression>();

        return own.Where(node => (node is InvocationExpression || (node is Expression && CallArguments.Of(node, OwnedSlots.Clones) is not null) || FlowGraphs.Shared.Reads.ArgumentsOf(node).Count > 0)
            && (node is not Expression call || !Producers.Is(call) || Completes(call, parents))).Concat(nested);
    }

    private static bool Completes(Expression producer, IReadOnlyDictionary<object, object> parents)
    {
        return TaskHomes.Of(producer, parents).Kind is TaskHomeKind.Now or TaskHomeKind.Block;
    }

    public static bool Admits(object use, Expression task, ThisTiers tiers)
    {
        return Admitted(task, tiers).Contains(use);
    }

    public static HashSet<object> Admitted(Expression task, ThisTiers tiers)
    {
        var admitted = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var lends = task is AsyncBlockExpression;
        var atLift = task is AsyncExpression lift ? LiftOperands.Of(lift, tiers) : null;

        foreach(var call in Calls(task))
        {
            foreach(var operand in CallOperands.Of(call, tiers).Where(operand => OwnedTypes.IsOwnedValue(operand.Operand.Type, OwnedSlots.Clones)
                && (PendingLoans.Kind(operand.Action, operand.Operand.Type) is not null || (!lends && operand.Action == OwnershipFlow.Action.Move))))
            {
                _ = admitted.Add(Root(operand.Operand, atLift));
            }

            if(call is InvocationExpression invocation && ThisTiers.ReceiverOf(invocation) is null && CallOperands.OnThis(invocation)
                && (!lends || OwnershipFlow.ReceiverAction(invocation, tiers) is not OwnershipFlow.Action.Move))
            {
                _ = admitted.Add(invocation);
            }
        }

        return admitted;
    }

    public static IEnumerable<object> Own(object body)
    {
        var pending = new Stack<object>([body]);

        while(pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;

            foreach(var child in BodyWalker.ChildrenOf(node).Where(child => !Nested(child)).Reverse())
            {
                pending.Push(child);
            }
        }
    }

    public static bool Nested(object node)
    {
        return node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true };
    }

    public static bool ReachesThis(object node)
    {
        return ThisEscapes.ReachesThis(node, self: null)
            || (node is FunctionReferenceExpression { Receiver: null, Method.Modifiers.IsStatic: false } && ThisReach.Reaches(node))
            || (node is InvocationExpression { Receiver: MethodReferenceExpression, Method: { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false, Body: { } body } }
                && ThisReach.Reaches(body));
    }

    private static Expression Root(Expression operand, IReadOnlyList<Expression>? atLift)
    {
        var current = OwnershipAnalyzer.Unwrapped(operand);

        while(true)
        {
            switch(current)
            {
                case CloneExpression clone when LocalOwnership.IsElided(clone) || atLift?.Contains(clone) == true || atLift?.Contains(operand) == true:
                    current = OwnershipAnalyzer.Unwrapped(clone.Source);
                    continue;
                case MemberAccessExpression { Member: FieldResult, Receiver: var receiver }:
                    current = OwnershipAnalyzer.Unwrapped(receiver);
                    continue;
            }

            return current;
        }
    }
}