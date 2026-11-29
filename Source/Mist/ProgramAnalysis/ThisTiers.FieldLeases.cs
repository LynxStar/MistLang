using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    private ThisTier LeaseDemand(LocalDemands locals, object body, LocalVariable? receiver, bool ownDrop)
    {
        var needed = ThisTier.None;
        foreach(var local in locals.Candidates.Where(local => locals.ValuesOf(local).Any(value => NamesOwnedPath(value, receiver) || NamesPathOfCopy(locals, value, receiver))))
        {
            needed = Max(needed, Reach(locals, local, ownDrop, []));
        }

        foreach(var scope in Bindings(body, receiver))
        {
            needed = Max(needed, BindingReach(locals, scope, ownDrop));
        }

        return needed;
    }

    private IEnumerable<Expression> LeasedPaths(object body, bool ownDrop, LocalVariable? receiver)
    {
        var locals = LocalDemands.Of(body, this);
        var named = locals.Candidates.Where(local => Reach(locals, local, ownDrop, []) >= ThisTier.Borrowed).SelectMany(locals.ValuesOf)
            .Concat(Bindings(body, receiver).Where(scope => BindingReach(locals, scope, ownDrop) >= ThisTier.Borrowed).Select(scope => scope.Value));
        return named.SelectMany(Leaves).Where(leaf => IsOwnedPath(leaf, receiver) && OwnedSlots.IsOwnedValue(leaf.Type)).ToList();
    }

    private static IEnumerable<WithBlockStatement> Bindings(object body, LocalVariable? receiver)
    {
        return BodyWalker.DescendantsAndSelf(body).OfType<WithBlockStatement>().Where(scope => scope.Binding is not null && NamesOwnedPath(scope.Value, receiver));
    }

    private static bool NamesOwnedPath(Expression value, LocalVariable? receiver)
    {
        return Leaves(value).Any(leaf => IsOwnedPath(leaf, receiver) && OwnedSlots.IsOwnedValue(leaf.Type));
    }

    private static bool NamesPathOfCopy(LocalDemands locals, Expression value, LocalVariable? receiver)
    {
        return Leaves(value).Any(leaf => OwnedSlots.IsOwnedValue(leaf.Type) && CopiesThis(locals, HolderRoot(leaf), receiver, []));
    }

    private static LocalVariable? HolderRoot(Expression leaf)
    {
        var current = leaf;
        while(current is MemberAccessExpression { Receiver: var holder, Member: FieldResult { Field: var field } } && OwnedSlots.IsOwned(field, holder.Type))
        {
            current = OwnershipAnalyzer.Unwrapped(holder);
            if(current is LocalReferenceExpression { Local: var root })
            {
                return root;
            }
        }

        return null;
    }

    private static bool CopiesThis(LocalDemands locals, LocalVariable? local, LocalVariable? receiver, HashSet<LocalVariable> visiting)
    {
        return local is not null && locals.Candidates.Contains(local) && visiting.Add(local) && locals.ValuesOf(local).Count > 0
            && locals.ValuesOf(local).SelectMany(Leaves).All(leaf => IsSelf(leaf, receiver)
                || (leaf is LocalReferenceExpression { Local: var source } && CopiesThis(locals, source, receiver, visiting)));
    }

    /// <summary>
    /// What a lease of an owned field asks of its holder: its own uses and those of every local copied from it, where a
    /// use that needs ownership is served by a clone (ownership-v3 Requirement 6.5), which only reads the field, except in
    /// the type's own <c>Drop()</c>, where the field moves.
    /// </summary>
    private static ThisTier Reach(LocalDemands locals, LocalVariable local, bool ownDrop, HashSet<LocalVariable> visiting)
    {
        if(!visiting.Add(local))
        {
            return ThisTier.None;
        }

        var required = locals.Required(local);
        var own = required == ThisTier.Owned && !ownDrop && locals.ValuesOf(local).All(value => Cloned(value, local)) ? ThisTier.ReadonlyRef : FromPath(required);
        return Copies(locals, local).Aggregate(own, (tier, copy) => Max(tier, Reach(locals, copy, ownDrop, visiting)));
    }

    private ThisTier BindingReach(LocalDemands locals, WithBlockStatement scope, bool ownDrop)
    {
        var visiting = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        return Copies(locals, scope.Binding!).Aggregate(FromPath(BindingDemand(scope.Body, scope.Binding!)), (tier, copy) => Max(tier, Reach(locals, copy, ownDrop, visiting)));
    }

    private static IEnumerable<LocalVariable> Copies(LocalDemands locals, LocalVariable source)
    {
        return locals.Candidates.Where(copy => locals.ValuesOf(copy).SelectMany(Leaves).Any(leaf => leaf is LocalReferenceExpression { Local: var named } && ReferenceEquals(named, source)));
    }

    private static bool Cloned(Expression value, LocalVariable local)
    {
        return OwnershipAnalyzer.Selected(value).All(leaf => IsClone(leaf, local));
    }

    private static bool ClonesSelf(Expression value, LocalVariable local, LocalVariable? receiver)
    {
        return OwnershipAnalyzer.Selected(value).All(leaf => IsClone(leaf, local)
            || (OwnershipAnalyzer.Unwrapped(leaf) is var bare && !IsSelf(bare, receiver) && !IsOwnedPath(bare, receiver) && bare is not LocalReferenceExpression));
    }

    private static bool IsClone(Expression leaf, LocalVariable local)
    {
        return leaf is CloneExpression { IsPending: true, PendingInto: var into } && ReferenceEquals(into, local);
    }

    private static IEnumerable<Expression> Leaves(Expression value)
    {
        return OwnershipAnalyzer.Selected(value).Select(leaf => OwnershipAnalyzer.Unwrapped(leaf is CloneExpression { IsPending: true } clone ? clone.Source : leaf));
    }

    private ThisTier BindingDemand(Block body, LocalVariable binding)
    {
        var demand = ThisTier.None;
        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            if(node is InvocationExpression { Method: { } callee } call && ReceiverOf(call) is { } on && Binds(on, binding))
            {
                demand = Max(demand, Consumes(callee) ? ThisTier.Owned : Required(callee));
            }

            if(Written(node).Any(target => target is MemberAccessExpression { Receiver: var holder } && Binds(holder, binding)))
            {
                demand = Max(demand, ThisTier.Borrowed);
            }

            foreach(var (argument, parameter, taken) in CallArguments.Of(node, OwnedSlots.Clones) ?? [])
            {
                if(Binds(argument, binding))
                {
                    demand = Max(demand, taken is { Ownership: OwnershipKind.Owned, IsRef: false } ? ThisTier.Owned : LendTier(parameter));
                }
            }
        }

        return demand;
    }

    private static IEnumerable<Expression> Written(object node)
    {
        return node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => pair.Target),
            CompoundAssignmentExpression compound => [compound.Target],
            _ => [],
        };
    }

    private static bool Binds(Expression expression, LocalVariable binding)
    {
        return OwnershipAnalyzer.Unwrapped(expression) is LocalReferenceExpression { Local: var local } && ReferenceEquals(local, binding);
    }
}