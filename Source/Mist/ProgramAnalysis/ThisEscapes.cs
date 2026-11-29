using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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

    private static readonly ConditionalWeakTable<object, StrongBox<bool>> Retaining = [];

    public static bool Of(NewExpression allocation)
    {
        return (allocation.Constructor ?? (object?)PurityJudge.ImplicitConstructorOf(allocation)) is { } constructor && Leaks(constructor);
    }

    /// <summary>
    /// Whether a construction of an owned value type can leave <c>this</c> with another holder (ownership-v3 Requirement 1.3).
    /// <see cref="Of"/> counts every use of <c>this</c> that is not a receiver. Here a use that hands nothing out does not
    /// count: a lend to a Mist lease parameter, a scrutinee, or an alias whose own uses are walked as <c>this</c>. Neither
    /// does a use a rule already refuses, since a refused hand-out never runs: a hand-out to a shared destination, and a
    /// move into an owned or .NET-declared parameter, which needs <c>this</c> owned and an object under construction is not.
    /// </summary>
    public static bool Retains(NewExpression allocation)
    {
        return (allocation.Constructor ?? (object?)PurityJudge.ImplicitConstructorOf(allocation)) is { } constructor
            && Retaining.GetValue(constructor, key => new StrongBox<bool>(Walk(key, null, retaining: true))).Value;
    }

    public static bool Leaks(object member)
    {
        return Known.GetValue(member, key => new StrongBox<bool>(Walk(key, null))).Value;
    }

    public static bool LeaksReceiver(PropertyAccessor accessor, LocalVariable receiver)
    {
        return Known.GetValue(accessor, key => new StrongBox<bool>(Walk(key, receiver))).Value;
    }

    private static bool Walk(object start, LocalVariable? receiver, bool retaining = false)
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
            var walk = new Walker(pending, self, retaining ? OwnerOf(member) : null);

            foreach(var root in Roots(member))
            {
                if(walk.Leaks(root, parent: null))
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
            Method { IsSynthesizedDrop: true } => true,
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

    private static MemberType? OwnerOf(object member)
    {
        var owner = member switch
        {
            Method method => method.DeclaringType,
            ConcreteType type => type,
            _ => null,
        };

        return owner is not null && OwnedTypes.IsOwnedValue(owner, OwnedSlots.Clones) ? owner : null;
    }

    private sealed class Walker(Stack<(object Member, LocalVariable? Self)> pending, LocalVariable? self, MemberType? owned)
    {
        private readonly HashSet<LocalVariable> aliases = new(ReferenceEqualityComparer.Instance);

        private bool IsThisOrAlias(Expression expression)
        {
            return IsThis(expression, self) || (expression is LocalReferenceExpression { Local: var local } && aliases.Contains(local));
        }

        private bool Aliases(Expression leaf)
        {
            return IsThisOrAlias(leaf) || (leaf is CloneExpression { IsPending: true, PendingSelf: false } pending && IsThisOrAlias(OwnershipAnalyzer.Unwrapped(pending.Source)));
        }

        public bool Leaks(object node, object? parent)
        {
            if(owned is not null && Retained(node, parent) is { } retained)
            {
                return retained;
            }

            switch(node)
            {
                case Expression receiver when IsThisOrAlias(receiver) && !IsReceiverOf(parent, node):
                    return true;

                case LambdaExpression or LocalFunctionStatement when BodyWalker.DescendantsAndSelf(node).Any(inner => ReachesThis(inner, self)):
                    return true;

                case FunctionReferenceExpression { Method.Modifiers.IsStatic: false, Receiver: var receiver } when receiver is null || IsThisOrAlias(receiver):
                    return true;

                // A store into, or an exchange of, the whole of this hands nothing out: what it stores is a fresh value, a move or a lease, storing a lease is MIST0508, and an exchange of this is MIST0576.
                case Expression whole when OtherThanWholeThis(whole) is { } other:
                    return Leaks(other, whole);

                // A local function's body is walked where it is declared, by this walker, so its uses of this are judged as this member's.
                case InvocationExpression { Receiver: MethodReferenceExpression, Method: { DeclaringType: null, DeclaringBlock: null, Body: not null } }:
                    break;

                case InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when ThisTiers.ReceiverOf(call) is not { } receiver || IsThisOrAlias(receiver):
                    pending.Push((method, null));
                    break;

                case MemberAccessExpression { Member: PropertyResult { Property: var property } } access when IsThisOrAlias(access.Receiver):
                    Push(property.Getter, property.Setter, null, pending);
                    break;

                case PropertyReferenceExpression { Property: { Modifiers.IsStatic: false } property }:
                    Push(property.Getter, property.Setter, null, pending);
                    break;

                case IndexExpression { Indexer: { } indexer } index when IsThisOrAlias(index.Receiver):
                    Push(indexer.Getter, indexer.Setter, null, pending);
                    break;

                case ExtensionPropertyAccessExpression { Block.Receiver: { } blockReceiver } extension when IsThisOrAlias(extension.Receiver):
                    Push(extension.Property.Getter, extension.Property.Setter, blockReceiver, pending);
                    break;

                case ExtensionPropertyAccessExpression extension when IsThisOrAlias(extension.Receiver):
                    return true;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                if(Leaks(child, node))
                {
                    return true;
                }
            }

            return false;
        }

        private bool? Retained(object node, object? parent)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Initializer: { } value } declaration when OwnershipAnalyzer.Selected(value).Any(Aliases):
                    _ = aliases.Add(declaration.Local);
                    return OwnershipAnalyzer.Selected(value).Where(leaf => !Aliases(leaf)).Any(leaf => Leaks(leaf, declaration));

                case AssignmentExpression { Target: LocalReferenceExpression { Local: var written }, Value: var value } when OwnershipAnalyzer.Selected(value).Any(Aliases):
                    _ = aliases.Add(written);
                    return OwnershipAnalyzer.Selected(value).Where(leaf => !Aliases(leaf)).Any(leaf => Leaks(leaf, node));

                case CloneExpression { PendingInto: null, PendingFrom: null } copy when OwnershipAnalyzer.Selected(copy.Source).Any(leaf => IsThisOrAlias(OwnershipAnalyzer.Unwrapped(leaf))):
                    return OwnershipAnalyzer.Selected(copy.Source).Where(leaf => !IsThisOrAlias(OwnershipAnalyzer.Unwrapped(leaf))).Any(leaf => Leaks(leaf, copy));

                case IsPatternExpression { Scrutinee: var scrutinee } test when IsThisOrAlias(OwnershipAnalyzer.Unwrapped(scrutinee)):
                    aliases.UnionWith(BodyWalker.DescendantsAndSelf(test.Pattern).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>());
                    return Leaks(test.Pattern, test);

                case LambdaExpression when BodyWalker.DescendantsAndSelf(node).Any(inner => ReachesThis(inner, self)):
                    return false;

                case FunctionReferenceExpression { Method.Modifiers.IsStatic: false, Receiver: var receiver } when receiver is null || IsThisOrAlias(receiver):
                    return false;

                case LocalFunctionStatement:
                    return BodyWalker.ChildrenOf(node).Any(child => Leaks(child, node));

                case Expression argument when OwnershipAnalyzer.Selected(argument).Any(leaf => Aliases(OwnershipAnalyzer.Unwrapped(leaf))) && Passed(parent, argument) is { } pair:
                    return !(pair.Taken is { Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.Owned } or { IsRef: true, IsReadonly: true }
                        || HandOuts.Refuses(owned!, pair.Parameter.Type, OwnedSlots.Clones, interner: null))
                        || OwnershipAnalyzer.Selected(argument).Where(leaf => !Aliases(OwnershipAnalyzer.Unwrapped(leaf))).Any(leaf => Leaks(leaf, argument));

                default:
                    return null;
            }
        }

        private static CallArgument? Passed(object? parent, Expression argument)
        {
            return parent is not null && CallArguments.Of(parent, OwnedSlots.Clones)?.FirstOrDefault(pair => ReferenceEquals(pair.Argument, argument)) is { Argument: not null } pair
                ? pair
                : null;
        }
    }

    private static Expression? OtherThanWholeThis(Expression node)
    {
        return node switch
        {
            AssignmentExpression store when OwnershipAnalyzer.Unwrapped(store.Target) is ThisExpression => store.Value,
            SwapExpression swap when OwnershipAnalyzer.Unwrapped(swap.Left) is ThisExpression => swap.Right,
            SwapExpression swap when OwnershipAnalyzer.Unwrapped(swap.Right) is ThisExpression => swap.Left,
            ReplaceExpression replace when OwnershipAnalyzer.Unwrapped(replace.Slot) is ThisExpression => replace.Value,
            _ => null,
        };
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

    internal static bool ReachesThis(object node, LocalVariable? self)
    {
        return (node is Expression expression && IsThis(expression, self)) || node is FieldReferenceExpression { Field.Modifiers.IsStatic: false } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false }
            or BackingFieldReferenceExpression
            || (node is InvocationExpression { Method: { Modifiers.IsStatic: false, DeclaringType: not null } } call && ThisTiers.ReceiverOf(call) is null);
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