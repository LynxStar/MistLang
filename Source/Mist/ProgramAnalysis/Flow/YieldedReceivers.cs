using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal enum ReceiverReach
{
    None,
    Whole,
    Part,
}

internal sealed record ReceiverAnswer(IReadOnlyList<Expression> Receivers, IMistType Type, ReceiverReach Reach);

/// <summary>
/// A relevant value may be aliased, so a use of a fresh one can answer with the value itself or a relevant part of it.
/// An interface can carry that same receiver beyond the statement even though its static type owes no release.
/// Until the use answers, at the await for a task, the release stays the statement's. An answer that names a part cannot
/// be told from an unrelated value once the use has run, so there any answer takes the receiver.
/// </summary>
internal static class YieldedReceivers
{
    public static bool Escapes(Expression use, Expression receiver)
    {
        return LocalLifetimes.IsRelevant(receiver.Type) && use switch
        {
            InvocationExpression { Method: { } method } => ReturnsLoan(method, use.Type) && Reached(method, []) is not ReceiverReach.None,
            MemberAccessExpression => LocalLifetimes.IsRelevant(use.Type),
            IndexExpression element => LocalLifetimes.IsRelevant(use.Type) && (element.Indexer is { Modifiers.IsRef: true } || !StatementExits.Propagates(element.Index)),
            _ => false,
        };
    }

    public static Expression Origin(Expression receiver)
    {
        var origin = receiver;
        while(Operands.Unwrapped(origin) is var part && PartOf(part) is { } whole && LocalLifetimes.IsRelevant(whole.Type) && LocalLifetimes.IsRelevant(part.Type))
        {
            origin = whole;
        }

        return origin;
    }

    public static IEnumerable<(Expression At, ReceiverAnswer Answer)> In(object root)
    {
        var awaits = new Dictionary<Expression, Expression>(ReferenceEqualityComparer.Instance);
        var passed = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var discarded = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var locations = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is ExpressionStatement statement)
            {
                _ = discarded.Add(Operands.Unwrapped(statement.Expression));
            }

            locations.UnionWith(CarriedReceivers.Locations(node).Concat(ValueNames.Stores(node)).Select(Operands.Unwrapped));

            if(node is not Expression use)
            {
                continue;
            }

            foreach(var target in ValueNames.Stores(use))
            {
                _ = discarded.Add(Operands.Unwrapped(target));
            }

            if(discarded.Contains(use) && use is ResultPropagationExpression propagation)
            {
                _ = discarded.Add(Operands.Unwrapped(propagation.Operand));
            }

            if(TaskResult.Dropped(use) is { } task)
            {
                awaits[Operands.Unwrapped(task)] = use;
            }

            var receiver = use switch
            {
                InvocationExpression { Receiver: MemberAccessExpression { Receiver: var called } } => called,
                MemberAccessExpression { Member: not (null or MethodGroupResult) } read => read.Receiver,
                IndexExpression element => element.Receiver,
                _ => null,
            };
            if(receiver is null)
            {
                continue;
            }

            var source = Operands.Unwrapped(receiver);
            if(source is InvocationExpression or ResultPropagationExpression or MemberAccessExpression or IndexExpression
                && (discarded.Contains(use) || (!CanHideReceiver(use.Type) && !LocalLifetimes.IsRelevant(use.Type))))
            {
                _ = discarded.Add(source);
            }

            if(locations.Contains(use) && OwnedTypes.IsValueHolder(receiver.Type))
            {
                _ = locations.Add(source);
            }

            if(passed.Contains(use))
            {
                continue;
            }

            for(var part = Operands.Unwrapped(receiver); PartOf(part) is { } whole && LentValues.HeldReceiver(use).Any(); part = Operands.Unwrapped(whole))
            {
                _ = passed.Add(part);
            }

            var at = awaits.GetValueOrDefault(use, use);
            if(!locations.Contains(use) && Answer(use, receiver, at.Type, discarded.Contains(at)) is { } answer)
            {
                yield return (at, answer);
            }
        }
    }

    internal static bool CanHideReceiver(IMistType type)
    {
        return TaskResult.Of(type) is { } awaited ? CanHideReceiver(awaited)
            : LocalLifetimes.Members(type) is { Count: > 0 } members ? members.Any(CanHideReceiver)
            : Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element ? CanHideReceiver(element)
            : OwnedTypes.Unwrapped(type) is ITupleType tuple ? tuple.ElementTypes.Any(CanHideReceiver)
            : PurityJudge.DefinitionOf(type) is AbstractType or TypeParameter || EmittedType.IsRoot(type);
    }

    private static ReceiverAnswer? Answer(Expression use, Expression receiver, IMistType type, bool discarded)
    {
        var method = (use as InvocationExpression)?.Method;
        var relevant = LocalLifetimes.IsRelevant(type);
        var pending = TaskResult.Awaits(type);
        var hidden = !relevant && !pending;
        var byValue = use switch
        {
            InvocationExpression => method is not null && !ReturnsLoan(method, use.Type),
            IndexExpression element => hidden || (relevant && element.Indexer?.Modifiers.IsRef != true),
            MemberAccessExpression { Member: PropertyResult or FieldResult } => hidden,
            _ => false,
        };
        if(!byValue || (hidden && (discarded || !CanHideReceiver(type))))
        {
            return null;
        }

        var held = LentValues.HeldReceiver(use).Where(leaf => LocalLifetimes.IsRelevant(leaf.Type)).ToList();
        if(held.Count == 0)
        {
            return null;
        }

        if(hidden)
        {
            return new ReceiverAnswer(held, type, ReceiverReach.Whole);
        }

        var reach = method is null ? ReceiverReach.Part : Reached(method, []);
        var opaque = pending || !ReferenceEquals(Origin(receiver), receiver);
        return opaque && reach is ReceiverReach.None ? null : new ReceiverAnswer(held, type, opaque ? ReceiverReach.Part : reach);
    }

    private static bool ReturnsLoan(Method method, IMistType result)
    {
        return method.ReturnsWholeLoan || (method.Modifiers.IsRef && (LocalLifetimes.IsRelevant(result) || TaskResult.Awaits(result)));
    }

    internal static Expression? PartOf(Expression part)
    {
        return part switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } read => read.Receiver,
            IndexExpression element => element.Receiver,
            _ => null,
        };
    }

    private static ReceiverReach Reached(Method method, HashSet<Method> asked)
    {
        var result = TaskResult.Of(method.ReturnType) ?? method.ReturnType;
        if((!LocalLifetimes.IsRelevant(result) && !CanHideReceiver(result)) || !asked.Add(method))
        {
            return ReceiverReach.None;
        }

        if(method.Body is not { } body)
        {
            return ReceiverReach.Part;
        }

        var nodes = PurityJudge.ScopeNodes(body).ToList();
        return Widest(nodes.OfType<ReturnStatement>().Select(returned => returned.Value).OfType<Expression>().Select(value => Reached(value, nodes, asked)));
    }

    private static ReceiverReach Reached(Expression value, IReadOnlyList<object> nodes, HashSet<Method> asked)
    {
        return Widest(Operands.Selected(LocalLifetimes.Peeled(value)).Select(leaf => Operands.Unwrapped(LocalLifetimes.Peeled(leaf)) switch
        {
            ThisExpression or LocalReferenceExpression { Local.IsReceiver: true } => ReceiverReach.Whole,
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } => ReceiverReach.Part,
            LocalReferenceExpression { Local: var local } => nodes.OfType<LocalDeclarationStatement>()
                .FirstOrDefault(declaration => ReferenceEquals(declaration.Local, local))?.Initializer is { } initializer
                ? Reached(initializer, nodes, asked) : ReceiverReach.None,
            InvocationExpression { Method: { } method } call => Operands.ReceiverOf(call) is { } receiver
                && Reached(receiver, nodes, asked) is not ReceiverReach.None and var through && Reached(method, asked) is not ReceiverReach.None and var answered
                ? Widest([through, answered]) : ReceiverReach.None,
            var part => PartOf(part) is { } whole && Reached(whole, nodes, asked) is not ReceiverReach.None ? ReceiverReach.Part : ReceiverReach.None,
        }));
    }

    private static ReceiverReach Widest(IEnumerable<ReceiverReach> reaches)
    {
        return reaches.DefaultIfEmpty().Max();
    }
}