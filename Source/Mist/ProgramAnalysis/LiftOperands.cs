using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed record UncapturedUse(Expression At, string Subject, string Reason);

/// <summary>
/// Where a lift evaluates the operands of its call (ownership-v3 Requirement 12.3 with 12.2). When the call takes ownership
/// of an operand, or is given a copy made for it, each operand is evaluated where the lift stands, left to right, so the
/// task gets the values they had there and a moved value leaves its holder at once; a constant, which nothing can change,
/// stays in the task, where C# still converts it to its parameter. An operand passed by location is never copied: only what
/// names the location is evaluated there, through each class reference it is reached by, and the task holds the location. Otherwise the whole call runs in the task. What a task body evaluates in its task, the C# backend
/// must capture in a lambda, which holds no storage location of the frame that made it (<see cref="Uncapturable"/>).
/// </summary>
internal static class LiftOperands
{
    public static IReadOnlyList<Expression>? Of(AsyncExpression lift, ThisTiers tiers)
    {
        if(!lift.IsLift || AsyncUses.Call(lift) is not { } call || !Hands(call, tiers))
        {
            return null;
        }

        var evaluated = new List<Expression>();

        if(call is InvocationExpression invocation && ThisTiers.ReceiverOf(invocation) is { } receiver and not TypeReferenceExpression)
        {
            Evaluate(receiver, ThisTiers.IsValue(Requirement.Unrefined(receiver.Type)), evaluated);
        }

        foreach(var (argument, parameter) in CallArguments.Of(call, OwnedSlots.Clones) ?? [])
        {
            Evaluate(argument, LendingConvention.PassesLocation(parameter), evaluated);
        }

        return evaluated;
    }

    public static IEnumerable<object> Held(Expression task, ThisTiers tiers)
    {
        if(task is AsyncExpression lift && Of(lift, tiers) is { } evaluated)
        {
            var outside = new HashSet<object>(evaluated.SelectMany(BodyWalker.DescendantsAndSelf), ReferenceEqualityComparer.Instance);
            return AsyncUses.Own(lift.Operand).Where(node => !outside.Contains(node));
        }

        return AsyncUses.Body(task) is { } body ? AsyncUses.Own(body) : [];
    }

    public static IEnumerable<UncapturedUse> Uncapturable(AnalysisContext context, Expression task, ThisTiers tiers)
    {
        var member = context.MemberOf(task);
        var inside = BodyWalker.DescendantsAndSelf(AsyncUses.Body(task)!).ToList();
        var own = Captures.OwnNames([], inside);
        var admitted = AsyncUses.Admitted(task, tiers);
        var reachesThis = false;
        var held = Held(task, tiers).ToList();

        foreach(var reference in held.OfType<LocalReferenceExpression>().Where(reference => !own.Contains(reference.Local)).DistinctBy(reference => reference.Local))
        {
            if(Located(reference.Local, member, context, tiers) is { } reason && (admitted.Contains(reference) || !EscapeAnalyzer.Refused(reference.Local, every: false)))
            {
                yield return new UncapturedUse(reference, reference.Local.Name, reason);
            }
        }

        foreach(var node in held.OfType<Expression>().Where(AsyncUses.ReachesThis))
        {
            if(!reachesThis && InStruct(member) && !Changing(member, tiers)
                && (admitted.Contains(node) || context.OwnerOf(task) is not { } owner || !OwnedTypes.IsOwnedValue(owner, context.Model.Clones)))
            {
                reachesThis = true;
                yield return new UncapturedUse(node, "this", "a struct's 'this' is its receiver's storage location");
            }
        }
    }

    public static string Described(object task)
    {
        return task is AsyncExpression lift && AsyncUses.Call(lift) is InvocationExpression { Method: { } method } ? $"the task of '{method.Name}'" : task is AsyncBlockExpression ? "an async block" : "an async expression";
    }

    private static bool Hands(Expression call, ThisTiers tiers)
    {
        return CallOperands.Of(call, tiers).Any(operand => operand.Action == OwnershipFlow.Action.Move)
            || (CallArguments.Of(call, OwnedSlots.Clones) ?? []).Any(pair => OwnershipAnalyzer.Unwrapped(pair.Argument) is CloneExpression clone && !LocalOwnership.IsElided(clone));
    }

    private static void Evaluate(Expression operand, bool byLocation, List<Expression> evaluated)
    {
        if(!byLocation)
        {
            if(!BodyWalker.DescendantsAndSelf(operand).All(node => node is LiteralExpression or UnaryExpression or BinaryExpression or DefaultExpression))
            {
                evaluated.Add(operand);
            }

            return;
        }

        var current = SlotBorrowArguments.Location(operand);

        while(true)
        {
            switch(current)
            {
                case MemberAccessExpression { Member: FieldResult, Receiver: TypeReferenceExpression }:
                    return;
                case MemberAccessExpression { Member: FieldResult, Receiver: var holder } when ThisTiers.IsValue(Requirement.Unrefined(holder.Type)):
                    current = holder;
                    continue;
                case MemberAccessExpression { Member: FieldResult, Receiver: var holder }:
                    evaluated.Add(holder);
                    return;
                case IndexExpression { Indexer: null } element:
                    evaluated.Add(element.Receiver);
                    evaluated.Add(element.Index);
                    return;
                case LocalReferenceExpression or ThisExpression:
                    return;
                default:
                    evaluated.Add(current);
                    return;
            }
        }
    }

    private static string? Located(LocalVariable local, object? member, AnalysisContext context, ThisTiers tiers)
    {
        if(StructReceivers.IsLocated(local, member) && !(member is Method method && Cells.HoldsThis(method, tiers, OwnedSlots.Clones)))
        {
            return "the receiver is the caller's storage location";
        }

        if(local.Parameter is { } parameter)
        {
            return LendingConvention.PassesLocation(parameter) && !Unlocated(parameter, context) ? "a parameter passed by location is the caller's storage location" : null;
        }

        return local.IsRef ? "a ref local is the storage location it names" : null;
    }

    private static bool Unlocated(Parameter parameter, AnalysisContext context)
    {
        var callable = context.Nodes.OfType<LocalFunctionStatement>().Select(local => local.Function).FirstOrDefault(function => function.ParametersList.Contains(parameter))
            ?? context.Bodies.Select(root => root.Member).OfType<Method>().FirstOrDefault(method => method.ParametersList.Contains(parameter));

        return callable is not null && (Cells.Of(callable, OwnedSlots.Clones).Contains(parameter) || Cells.ByValue(callable, OwnedSlots.Clones).Contains(parameter));
    }

    private static bool Changing(object? member, ThisTiers tiers)
    {
        return member is Method { Modifiers.IsAsync: true, Body: not null } method && StructReceivers.Changes(method, tiers);
    }

    private static bool InStruct(object? member)
    {
        return member switch
        {
            Method { Modifiers.IsStatic: false, DeclaringType: StructType } or Property { Modifiers.IsStatic: false, DeclaringType: StructType } => true,
            Indexer { DeclaringType: StructType } or Constructor { DeclaringType: StructType } => true,
            _ => false,
        };
    }
}