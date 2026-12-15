using System.Runtime.CompilerServices;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Freshness requires the whole constructor chain and its initializers to keep this private;
/// locals retain exclusivity only while calling members that do likewise. Pure members cannot
/// store this externally, but one can still hand it back, so only a pure member whose result and
/// parameters cannot carry this is trusted unread. An extension member's receiver is its this.
/// A bodiless method is untrusted, but a bodiless runtime constructor is trusted to build what
/// it returns.
/// </summary>
internal static class ThisEscapes
{
    private static readonly ConditionalWeakTable<object, StrongBox<bool>> Known = [];

    private static readonly ConditionalWeakTable<PropertyAccessor, StrongBox<bool>> KnownThroughReceiver = [];

    private static readonly ConditionalWeakTable<object, ReceiverSummary> Summaries = [];

    private static readonly ConditionalWeakTable<PropertyAccessor, ReceiverSummary> SummariesThroughReceiver = [];

    public static bool Leaks(object member)
    {
        return Known.GetValue(member, key => new StrongBox<bool>(Walk(key, null))).Value;
    }

    public static bool LeaksReceiver(PropertyAccessor accessor, LocalVariable receiver)
    {
        return KnownThroughReceiver.GetValue(accessor, key => new StrongBox<bool>(Walk(key, receiver))).Value;
    }

    // Publish receiver retention before purity checking, so allocating a type consumes a signature without opening its constructor.
    public static Func<object, bool> ConstructorContracts(IEnumerable<object> roots, IEnumerable<MistType>? types = null)
    {
        var constructors = (types ?? []).OfType<ConcreteType>().SelectMany(ConstructorsOf)
            .Concat(roots.SelectMany(BodyWalker.DescendantsAndSelf).OfType<NewExpression>()
                .Select(PurityJudge.ConstructorOf).OfType<object>())
            .Select(Declared).ToHashSet(ReferenceEqualityComparer.Instance);
        var leaking = LeakingMembers(constructors.Select(constructor => new ReceiverUse(constructor, null)));

        return constructor =>
        {
            var declared = Declared(constructor);
            return constructors.Contains(declared) && !leaking.Contains(new ReceiverUse(declared, null));
        };
    }

    private static IEnumerable<object> ConstructorsOf(ConcreteType type)
    {
        var explicitConstructors = type.ConstructorsList.Where(constructor => !constructor.Modifiers.IsStatic).ToList();
        return explicitConstructors.Count == 0 ? [type] : explicitConstructors;
    }

    private static bool Walk(object start, LocalVariable? receiver)
    {
        var entry = new ReceiverUse(Declared(start), receiver);
        return LeakingMembers([entry]).Contains(entry);
    }

    private static HashSet<ReceiverUse> LeakingMembers(IEnumerable<ReceiverUse> entries)
    {
        var dependents = new Dictionary<ReceiverUse, List<ReceiverUse>>();
        var leaking = new HashSet<ReceiverUse>();
        var known = new HashSet<ReceiverUse>();
        var pending = new Stack<ReceiverUse>(entries);
        var changed = new Queue<ReceiverUse>();

        while(pending.TryPop(out var member))
        {
            if(!known.Add(member))
            {
                continue;
            }

            var summary = member is { Self: { } self, Member: PropertyAccessor accessor }
                ? SummariesThroughReceiver.GetValue(accessor, key => Summarize(key, self))
                : Summaries.GetValue(member.Member, key => Summarize(key, ReceiverOf(key)));

            if(summary.Leaks)
            {
                _ = leaking.Add(member);
                changed.Enqueue(member);
            }

            foreach(var use in summary.Calls)
            {
                var callee = use with { Member = Declared(use.Member) };

                if(!dependents.TryGetValue(callee, out var callers))
                {
                    dependents.Add(callee, callers = []);
                }

                callers.Add(member);
                pending.Push(callee);
            }
        }

        while(changed.TryDequeue(out var member))
        {
            if(dependents.TryGetValue(member, out var callers))
            {
                foreach(var caller in callers)
                {
                    if(leaking.Add(caller))
                    {
                        changed.Enqueue(caller);
                    }
                }
            }
        }

        return leaking;
    }

    private static ReceiverSummary Summarize(object member, LocalVariable? receiver)
    {
        if(Trusted(member))
        {
            return new ReceiverSummary(false, []);
        }

        var calls = new List<ReceiverUse>();

        if(member is (Method { Body: null } and not Constructor) or PropertyAccessor { IsAuto: false, Body: null, ExpressionBody: null }
            || Roots(member).Any(root => Leaks(root, parent: null, receiver, calls)))
        {
            return new ReceiverSummary(true, []);
        }

        if(PurityJudge.ChainedOf(member) is { } chained)
        {
            calls.Add(new ReceiverUse(chained, null));
        }

        return new ReceiverSummary(false, calls);
    }

    private static object Declared(object member)
    {
        return member switch
        {
            Constructor { SourceDeclaration: Constructor declaration } => declaration,
            Method { ClosedBlock: not null, SourceDeclaration: { } declaration } => declaration,
            _ => member,
        };
    }

    private static LocalVariable? ReceiverOf(object member)
    {
        return member is Method { DeclaringBlock.Receiver: { } receiver } ? receiver : null;
    }

    private static bool Trusted(object member)
    {
        return member switch
        {
            Constructor constructor => constructor.Modifiers.IsPure,
            Method method => method.Modifiers.IsPure && !Origins.Shares(method.ReturnType) && !method.ParametersList.Any(parameter => parameter.Modifier.IsRef),
            ConcreteType type => type.Modifiers.IsPure,
            _ => false,
        };
    }

    private static IEnumerable<object> Roots(object member)
    {
        switch(member)
        {
            case Constructor constructor:
                if(constructor.Body is { } body)
                {
                    yield return body;
                }

                foreach(var argument in constructor.ChainArgumentsList)
                {
                    yield return argument;
                }

                foreach(var initializer in PurityInference.InstanceInitializers(constructor))
                {
                    yield return initializer;
                }

                break;

            case ConcreteType type:
                foreach(var initializer in PurityInference.InstanceInitializers(type))
                {
                    yield return initializer;
                }

                break;

            case Method { Body: { } methodBody }:
                yield return methodBody;
                break;

            case PropertyAccessor accessor:
                if(accessor.Body is { } accessorBody)
                {
                    yield return accessorBody;
                }

                if(accessor.ExpressionBody is { } expression)
                {
                    yield return expression;
                }

                break;
        }
    }

    private static bool Leaks(object node, object? parent, LocalVariable? self, List<ReceiverUse> calls)
    {
        switch(node)
        {
            case Expression receiver when IsThis(receiver, self) && !IsReceiverOf(parent, node):
                return true;

            case LambdaExpression or LocalFunctionStatement when BodyWalker.DescendantsAndSelf(node).Any(inner => ReachesThis(inner, self)):
                return true;

            case FunctionReferenceExpression { Method.Modifiers.IsStatic: false, Receiver: var receiver } when receiver is null || IsThis(receiver, self):
                return true;

            case InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when Operands.ReceiverOf(call) is not { } receiver || IsThis(receiver, self):
                calls.Add(new ReceiverUse(method, null));
                break;

            case MemberAccessExpression { Member: PropertyResult { Property: var property } } access when IsThis(access.Receiver, self):
                AddAccessors(property.Getter, property.Setter, null, calls);
                break;

            case PropertyReferenceExpression { Property: { Modifiers.IsStatic: false } property }:
                AddAccessors(property.Getter, property.Setter, null, calls);
                break;

            case IndexExpression { Indexer: { } indexer } index when IsThis(index.Receiver, self):
                AddAccessors(indexer.Getter, indexer.Setter, null, calls);
                break;

            case ExtensionPropertyAccessExpression { Block.Receiver: { } blockReceiver } extension when IsThis(extension.Receiver, self):
                AddAccessors(extension.Property.Getter, extension.Property.Setter, blockReceiver, calls);
                break;

            case ExtensionPropertyAccessExpression extension when IsThis(extension.Receiver, self):
                return true;
        }

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            if(Leaks(child, node, self, calls))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsReceiverOf(object? parent, object node)
    {
        return parent switch
        {
            MemberAccessExpression access => ReferenceEquals(access.Receiver, node),
            IndexExpression index => ReferenceEquals(index.Receiver, node),
            ExtensionPropertyAccessExpression extension => ReferenceEquals(extension.Receiver, node),
            _ => false,
        };
    }

    private static bool IsThis(Expression expression, LocalVariable? self)
    {
        return expression is ThisExpression || (self is not null && expression is LocalReferenceExpression reference && ReferenceEquals(reference.Local, self));
    }

    internal static bool ReachesThis(object node, LocalVariable? self = null)
    {
        return (node is Expression expression && IsThis(expression, self)) || node is FieldReferenceExpression { Field.Modifiers.IsStatic: false } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false }
            or BackingFieldReferenceExpression
            || (node is InvocationExpression { Method: { Modifiers.IsStatic: false, DeclaringType: not null } } call && Operands.ReceiverOf(call) is null);
    }

    private static void AddAccessors(PropertyAccessor? getter, PropertyAccessor? setter, LocalVariable? receiver, List<ReceiverUse> calls)
    {
        foreach(var accessor in new[] { getter, setter })
        {
            if(accessor is { IsAuto: false })
            {
                calls.Add(new ReceiverUse(accessor, receiver));
            }
        }
    }

    private sealed record ReceiverSummary(bool Leaks, IReadOnlyList<ReceiverUse> Calls);

    private readonly record struct ReceiverUse(object Member, LocalVariable? Self);
}