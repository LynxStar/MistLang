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

    public static bool Of(NewExpression allocation)
    {
        return (allocation.Constructor ?? (object?)PurityJudge.ImplicitConstructorOf(allocation)) is { } constructor && Leaks(constructor);
    }

    public static bool Leaks(object member)
    {
        return Known.GetValue(member, key => new StrongBox<bool>(Walk(key, null))).Value;
    }

    public static bool LeaksReceiver(PropertyAccessor accessor, LocalVariable receiver)
    {
        return KnownThroughReceiver.GetValue(accessor, key => new StrongBox<bool>(Walk(key, receiver))).Value;
    }

    private static bool Walk(object start, LocalVariable? receiver)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(object Member, LocalVariable? Self)>();
        pending.Push((start, receiver));

        while(pending.TryPop(out var next))
        {
            var member = Declared(next.Member);

            if(!visited.Add(member) || Trusted(member))
            {
                continue;
            }

            if(member is (Method { Body: null } and not Constructor) or PropertyAccessor { IsAuto: false, Body: null, ExpressionBody: null })
            {
                return true;
            }

            var self = next.Self ?? ReceiverOf(member);

            foreach(var root in Roots(member))
            {
                if(Leaks(root, parent: null, self, pending))
                {
                    return true;
                }
            }

            if(PurityJudge.ChainedOf(member) is { } chained)
            {
                pending.Push((chained, null));
            }
        }

        return false;
    }

    private static object Declared(object member)
    {
        return member is Method { ClosedBlock: not null, SourceDeclaration: { } declaration } ? declaration : member;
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

    private static bool Leaks(object node, object? parent, LocalVariable? self, Stack<(object Member, LocalVariable? Self)> pending)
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
                pending.Push((method, null));
                break;

            case MemberAccessExpression { Member: PropertyResult { Property: var property } } access when IsThis(access.Receiver, self):
                Push(property.Getter, property.Setter, null, pending);
                break;

            case PropertyReferenceExpression { Property: { Modifiers.IsStatic: false } property }:
                Push(property.Getter, property.Setter, null, pending);
                break;

            case IndexExpression { Indexer: { } indexer } index when IsThis(index.Receiver, self):
                Push(indexer.Getter, indexer.Setter, null, pending);
                break;

            case ExtensionPropertyAccessExpression { Block.Receiver: { } blockReceiver } extension when IsThis(extension.Receiver, self):
                Push(extension.Property.Getter, extension.Property.Setter, blockReceiver, pending);
                break;

            case ExtensionPropertyAccessExpression extension when IsThis(extension.Receiver, self):
                return true;
        }

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            if(Leaks(child, node, self, pending))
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

    private static void Push(PropertyAccessor? getter, PropertyAccessor? setter, LocalVariable? receiver, Stack<(object Member, LocalVariable? Self)> pending)
    {
        foreach(var accessor in new[] { getter, setter })
        {
            if(accessor is { IsAuto: false })
            {
                pending.Push((accessor, receiver));
            }
        }
    }
}