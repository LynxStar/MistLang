using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    /// <summary>
    /// The changes a getter body makes to its receiver, which a getter holds at readonly ref (<see cref="Source"/>): each store,
    /// update, setter, exchange, writable <c>ref</c> alias, by-reference lend or view write of a path of the receiver, and each
    /// call or lend that needs it at borrowed or above, read as <see cref="Needed"/> reads a member's body.
    /// </summary>
    public IEnumerable<Expression> GetterWrites(object member, object body)
    {
        var receiver = ExtensionReceiver(member);
        var held = receiver?.Type ?? DeclaringOf(member);
        var views = new LeaseViews(BodyWalker.DescendantsAndSelf(body));

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            var written = node switch
            {
                AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => pair.Target).Where(target => IsOwnedLocation(target, receiver) || Sets(target, receiver)),
                CompoundAssignmentExpression compound when IsOwnedLocation(compound.Target, receiver) || Sets(compound.Target, receiver) => [compound.Target],
                SwapExpression or ReplaceExpression => Exchanges.Written(node).Where(location => IsOwnedLocation(location, receiver)),
                LocalDeclarationStatement declaration when RefBound(declaration) is { } bound && IsOwnedLocation(bound, receiver) => [bound],
                InvocationExpression or NewExpression => (CallArguments.Of(node, OwnedSlots.Clones) ?? [])
                    .Where(pair => pair.Taken is { IsRef: true, IsReadonly: false } && Locations(SlotBorrowArguments.Location(pair.Argument), body).Any(location => IsOwnedLocation(location, receiver)))
                    .Select(pair => pair.Argument).Concat(Changing(node, receiver, held)),
                _ => [],
            };

            foreach(var target in written.Concat(ViewWrites(node, views, member, receiver)).Distinct(ReferenceEqualityComparer.Instance).Cast<Expression>())
            {
                yield return target;
            }
        }
    }

    private IEnumerable<Expression> Changing(object call, LocalVariable? receiver, IMistType? held)
    {
        if(call is InvocationExpression { Method: { } callee } invocation)
        {
            if(invocation.Receiver is MemberAccessExpression { Receiver: var self } && SelectsSelf(self, receiver))
            {
                if((DropsReceiver(callee) ? ThisTier.Owned : Required(callee, receiver?.Type ?? held)) >= ThisTier.Borrowed)
                {
                    yield return Leaves(self, leaf => IsSelf(leaf, receiver)).First();
                }
            }
            else if(IsImplicit(invocation))
            {
                if(Required(callee, held) >= ThisTier.Borrowed)
                {
                    yield return invocation;
                }
            }
            else if(ReceiverOf(invocation) is { } path && IsOwnedPath(path, receiver) && (OwnedSlots.IsOwnedValue(path.Type) || IsValue(path.Type))
                && FromPath(Consumes(callee) ? ThisTier.Owned : PathDemand(callee, path.Type)) >= ThisTier.Borrowed)
            {
                yield return OwnedLeaves(path, receiver).First();
            }
        }

        foreach(var (argument, parameter, taken) in CallArguments.WithContext(call, OwnedSlots.Clones))
        {
            var demand = taken is { Ownership: OwnershipKind.Owned, IsRef: false } ? ThisTier.Owned : LendTier(parameter);
            var path = OwnershipAnalyzer.Unwrapped(argument);
            if(demand >= ThisTier.Borrowed && IsSelf(argument, receiver) && (!IsValue(argument.Type) || OwnedSlots.IsOwnedValue(argument.Type)))
            {
                yield return argument;
            }
            else if(demand >= ThisTier.Borrowed && IsOwnedPath(path, receiver) && OwnedSlots.IsOwnedValue(path.Type))
            {
                yield return OwnedLeaves(argument, receiver).First();
            }
        }
    }

    private static IEnumerable<Expression> OwnedLeaves(Expression path, LocalVariable? receiver)
    {
        return Leaves(path, leaf => IsOwnedPath(leaf, receiver));
    }

    private static bool SelectsSelf(Expression path, LocalVariable? receiver)
    {
        return Leaves(path, leaf => IsSelf(leaf, receiver)).Any(leaf => IsSelf(leaf, receiver));
    }

    private static IEnumerable<Expression> Leaves(Expression path, Func<Expression, bool> kept)
    {
        return IsSelection(path) ? OwnershipAnalyzer.Selected(path).Where(kept) : [Through(path)];
    }

    /// <summary>
    /// A reference behind a conversion that converts nothing, and any value behind an identity <c>!</c>, is the operand's own
    /// object, so a call, a write or a copy through it is one through the operand; a struct behind a cast is a copy, which
    /// <see cref="ReceiverSites.Unsupported"/> judges.
    /// </summary>
    internal static Expression Through(Expression path)
    {
        var current = path;
        while(true)
        {
            if(current is ResultIdentityExpression identity)
            {
                current = identity.Operand;
            }
            else if(OwnershipAnalyzer.Unwrapped(current) is var operand && !ReferenceEquals(operand, current) && Shares(operand))
            {
                current = operand;
            }
            else
            {
                return current;
            }
        }
    }

    /// <summary>
    /// A selection of a value type yields a copy of the value it selects, but a reference read out of that copy is the
    /// selected value's own, so a path through it continues into what it selects only where it is <paramref name="shared"/>:
    /// below a reference-typed value on the path.
    /// </summary>
    internal static bool IsSelection(Expression expression, bool shared = false)
    {
        return OwnershipAnalyzer.Unwrapped(expression) is SwitchExpression or CoalesceExpression && (shared || Shares(expression));
    }

    internal static bool Shares(Expression value)
    {
        return !IsValue(Requirement.Unrefined(value.Type));
    }

    /// <summary>
    /// The places a path denotes, read as <see cref="IsOwnedPath(Expression, LocalVariable?, bool)"/> reads it: through an
    /// identity <c>!</c>, a conversion that converts nothing and each value a selection selects, except where a value-typed
    /// wrapper copies what it wraps, so a write through the path is a write to each place it may name.
    /// </summary>
    private static IEnumerable<Expression> Places(Expression path, bool shared)
    {
        if(path is ResultIdentityExpression identity)
        {
            return Places(identity.Operand, shared);
        }

        if(IsSelection(path, shared))
        {
            return OwnershipAnalyzer.Selected(path).Select(OwnershipAnalyzer.Unwrapped).SelectMany(leaf => Places(leaf, shared));
        }

        var operand = shared ? OwnershipAnalyzer.Unwrapped(path) : Through(path);
        return ReferenceEquals(operand, path) ? [path] : Places(operand, shared);
    }

    private static IEnumerable<Expression> RootsOf(Expression place, LocalVariable? self, bool shared)
    {
        return place is MemberAccessExpression { Receiver: var holder } && !IsReceiver(holder, self)
            ? Places(holder, shared || Shares(holder)).SelectMany(denoted => RootsOf(denoted, self, shared || Shares(holder)))
            : [place];
    }

    /// <summary>
    /// A conversion that converts nothing and an identity <c>!</c> make no new value (ownership-v3 Requirement 7.2), so a
    /// holder wrapping the receiver is the receiver wherever <see cref="Places"/> resolves the wrapper, and a selection is
    /// wherever one of its arms is.
    /// </summary>
    public static bool IsReceiver(Expression holder, LocalVariable? self)
    {
        return Places(holder, Shares(holder)).Any(place => IsSelf(place, self));
    }

    private static void Merge(Dictionary<Field, FieldUse> found, IEnumerable<KeyValuePair<Field, FieldUse>> reached)
    {
        foreach(var (field, use) in reached)
        {
            found[field] = found.TryGetValue(field, out var known) ? known | use : use;
        }
    }

    private static (object Setter, Expression? Holder)? Setting(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } property }, Receiver: var holder } => (property, holder),
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null } property } => (property, null),
            IndexExpression { Indexer: { Setter: not null } indexer, Receiver: var holder } => (indexer, holder),
            ExtensionPropertyAccessExpression { Property: { Setter: not null } property, Receiver: var holder } => (property, holder),
            _ => null,
        };
    }
}