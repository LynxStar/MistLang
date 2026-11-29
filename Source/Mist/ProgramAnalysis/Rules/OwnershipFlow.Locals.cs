using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A statement's stores, whether an assignment's or a deconstruction's, are made in two steps: every
/// move is made against the state before the statement, and then each local takes what its new value held before the
/// statement, so that <c>(a, b) = (b, a)</c> leaves both live. A tuple the statement takes apart is consumed once, as a
/// whole, and its elements move nothing of their own. A lease target moves nothing and replaces its loans. Writing a
/// local writes its own place, which a frozen or borrowed loan of it refuses, and so does a copied loan whose holder is
/// read again after the write; a ref local stands for what it refers to. A store whose value moves its own target is
/// two moves of one place in one step. An exchange's stores are <see cref="Exchanged"/>.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private State Written(State state, object node, IReadOnlyList<(Expression Target, Expression Value, Expression? Operand)> stores, bool coalescing)
    {
        if(node is SwapExpression or ReplaceExpression)
        {
            return Exchanged(state, node);
        }

        var before = state;
        stores = Retargeted(stores);

        foreach(var operand in Operands(stores))
        {
            state = MovedSources(operand).Aggregate(state, (current, source) => Move(current, source, operand));
        }

        foreach(var (target, value, operand) in stores)
        {
            if(target is LocalReferenceExpression { Local: var local })
            {
                state = operand is not null ? state
                    : MovedSources(value).Where(source => MovesInto(local, source)).Aggregate(state, (current, source) => Move(current, source, value));
                continue;
            }

            state = Stored(state, target, value);
        }

        foreach(var (target, value, _) in stores)
        {
            if(target is LocalReferenceExpression { Local: var local } && !StoreRefused(before, target, value))
            {
                state = Rebound(state, before, local, value, node, coalescing);
            }
        }

        return state;
    }

    private List<(Expression Target, Expression Value, Expression? Operand)> Retargeted(IReadOnlyList<(Expression Target, Expression Value, Expression? Operand)> stores)
    {
        return [.. stores.Select(store => (Retargeted(store.Target), store.Value, store.Operand))];
    }

    private Expression Retargeted(Expression target)
    {
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var current = target;

        while(current is LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } && seen.Add(alias) && Aliased(alias) is LocalReferenceExpression named)
        {
            current = named;
        }

        return current;
    }

    private bool StoreRefused(State state, Expression target, Expression value)

    {
        var owning = OwnedBinding(target);
        return locals.Selected(value).Where(leaf => !refused.Contains(leaf) && OwnedSlots.IsOwnedValue(leaf.Type)).Any(leaf =>
            (owning && OwnershipAnalyzer.Unwrapped(leaf) is LocalReferenceExpression { Local: var lease } && NonOwningKind(lease) is "borrowed" or "frozen" or "readonly ref")
            || Placed(leaf).Any(source => owning ? InstalledHit(state, source) is not null : target is LocalReferenceExpression { Local: var into } && LeavesInstallation(state, into, source)));
    }

    /// <summary>
    /// A lease stored into an Owning_Slot is refused there (<see cref="OwnedDestinations"/>), and an installed value stored into an
    /// Owning_Slot, or into any local declared outside the <c>with</c> block that installed it and not declared a lease, is taken
    /// out of the scope that owns it whatever tier the local is inferred (ownership-v3 Requirement 13.4), the move MIST0479
    /// refuses; a declared lease is lent the value, and the lifetime rules refuse a use of it once the scope ends. A refused store moves nothing, so
    /// the local keeps the value it held and a later use of it is not refused a second time.
    /// </summary>
    private bool LeavesInstallation(State state, LocalVariable into, Place source)
    {
        if(OwnershipAnalyzer.IsDeclaredLease(into) || InstalledHit(state, source) is not { } installed)
        {
            return false;
        }

        var values = ValuesOf(state.Values, installed);
        foreach(var block in state.Installed.Where(pair => pair.Value.Overlaps(values)).Select(pair => pair.Key))
        {
            for(var node = declaringBlocks.GetValueOrDefault(into); node is not null; node = parents.GetValueOrDefault(node))
            {
                if(ReferenceEquals(node, block))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private State Rebound(State state, State before, LocalVariable local, Expression value, object node, bool coalescing)
    {
        if(local.IsRef)
        {
            return Tracked(Place.Of(local)) ? BindValue(state, local, value, node, assignment: true, from: before) : state;
        }

        var prior = ValuesOf(state.Values, Place.Of(local));
        state = BindValue(state, local, value, node, assignment: true, from: before);

        if(LeaseOf(local) is { } lease)
        {
            state = state with { Leases = state.Leases.SetItem(local, LoansOf(before, value, lease)) };
        }

        return coalescing ? state with { Values = state.Values.SetItem(Place.Of(local), ValuesOf(state.Values, Place.Of(local)).Union(prior)) } : state;
    }

    private ImmutableHashSet<Loan> LoansOf(State state, Expression value, Lease lease)
    {
        return MovedSources(value).SelectMany(source => ValuesOf(state.Values, source).Select(held => new Loan(source, lease, held))).ToImmutableHashSet();
    }

    private void JudgeStores(FlowGraph graph, State state, object node, IReadOnlyList<(Expression Target, Expression Value, Expression? Operand)> stores)
    {
        if(node is SwapExpression or ReplaceExpression)
        {
            JudgeExchange(graph, state, node);
            return;
        }

        if(Overlaps(node))
        {
            return;
        }

        stores = Retargeted(stores);
        var call = CallScope(state);

        foreach(var operand in Operands(stores))
        {
            call = JudgeMoves(state, call, operand, into: null);
        }

        foreach(var (target, value, operand) in stores)
        {
            JudgeThroughAlias(state, call, target);

            if(operand is null && SelfMove(node, target, value) is { } self)
            {
                context.Report(ProgramAnalysisDiagnostics.UseAfterMove, value.Node, [value], new NameValue(self.Display), new EnumValue("moved"));
            }
            else if(target is not LocalReferenceExpression { Local: var local })
            {
                call = JudgeWrite(StoredInPlace(target) ? Live(state, graph, node) : state, call, target, value);
            }
            else if(operand is null && !local.IsRef && LeaseOf(local) is { } lease && !MovedSources(value).Any(source => LeavesInstallation(state, local, source)))
            {
                foreach(var source in MovedSources(value))
                {
                    JudgeLending(state, local, source, value, Lending(lease));
                }
            }
            else if(operand is null)
            {
                call = JudgeMoves(state, call, value, local);
            }
        }

        var live = Live(state, graph, node);

        foreach(var (target, value, operand) in stores)
        {
            if(target is LocalReferenceExpression { Local: var local } && WrittenPlace(local) is { } place && OwnedSlots.IsOwnedValue(place.Type)
                && !(operand is null && StoresItsOwnLease(state, target, place, value)))
            {
                JudgeAction(live, place, target, Action.Write, evaluated: false);
            }
        }
    }

    private bool StoresItsOwnLease(State state, Expression target, Place slot, Expression value)
    {
        return OwnedBinding(target) && OwnershipAnalyzer.Unwrapped(value) is LocalReferenceExpression { Local: var lease }
            && state.Leases.TryGetValue(lease, out var loans) && loans.Any(loan => loan.Lender.Equals(slot) || slot.IsAncestorOf(loan.Lender));
    }

    private bool Overlaps(object node)
    {
        return node is SwapExpression swap && OwnedSlots.IsOwnedValue(swap.Left.Type) && (ExchangeDecision.SameLocation(swap.Left, swap.Right, Aliased)
            || ExchangeDecision.Holds(swap.Left, swap.Right, Aliased) || ExchangeDecision.Holds(swap.Right, swap.Left, Aliased));
    }

    private Place? SelfMove(object node, Expression target, Expression value)
    {
        if(node is SwapExpression || (node is not ReplaceExpression && target is not LocalReferenceExpression { Local.IsRef: false }))
        {
            return null;
        }

        var written = MovedSources(target).ToHashSet();
        return MovedSources(value).Where(Tracked).FirstOrDefault(written.Contains);
    }

    private static State Live(State state, FlowGraph graph, object node)
    {
        var dead = state.Leases.Where(pair => pair.Value.Any(loan => loan.Kind == Lease.Copied) && !ReadAfter(graph, node, pair.Key)).ToList();

        return state with
        {
            Leases = state.Leases.SetItems(dead.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Where(loan => loan.Kind != Lease.Copied).ToImmutableHashSet()))),
        };
    }

    private static bool ReadAfter(FlowGraph graph, object node, LocalVariable holder)
    {
        var pending = new Stack<(FlowBlock Block, int Start)>();
        var entered = new HashSet<FlowBlock>(ReferenceEqualityComparer.Instance);

        foreach(var block in graph.Blocks)
        {
            for(var i = 0; i < block.Steps.Count; i++)
            {
                if(block.Steps[i] is { Kind: FlowStepKind.Evaluate, Node: var at } && ReferenceEquals(at, node))
                {
                    pending.Push((block, i + 1));
                }
            }
        }

        while(pending.TryPop(out var next))
        {
            for(var i = next.Start; i < next.Block.Steps.Count; i++)
            {
                if(next.Block.Steps[i] is { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression { Local: var read } } && ReferenceEquals(read, holder))
                {
                    return true;
                }
            }

            foreach(var successor in next.Block.Successors.Where(entered.Add))
            {
                pending.Push((successor, 0));
            }
        }

        return false;
    }

    /// <summary>
    /// A member's clause binding of an owned value leases what its caller's <c>with</c> scope installed and still owns
    /// (ownership-v3 Requirement 20.1), so a store that would make an Owning_Slot or an owning local its holder is a move of the
    /// installed value, the one MIST0479 refuses, although the binding is not an owner the flow tracks.
    /// </summary>
    private bool TakesClauseBinding(LocalVariable? into, Place source)
    {
        return source is { IsRoot: true, Root: { IsClauseBound: true } bound } && OwnershipAnalyzer.IsInstalledContext(bound)
            && (into is null || OwningSlot(into) || (!into.IsRef && LeaseOf(into) is null && !locals.Failed(into)
                && (LocalOwnership.IsCandidate(into) ? locals.Of(into) == ThisTier.Owned : DeclarationTiers.Honoured(into, OwnedSlots.Clones) == OwnershipKind.Owned)));
    }

    private State JudgeMoves(State state, State call, Expression value, LocalVariable? into)
    {
        foreach(var moved in MovedSources(value).Where(source => TakesClauseBinding(into, source) || (Tracked(source) && (into is null || MovesInto(into, source) || LeavesInstallation(state, into, source)))).ToList())
        {
            if(!RefusedInCall(call, moved, value, Action.Move))
            {
                JudgeAction(state, moved, value, Action.Move);
            }

            call = Hold(call, moved, value, Action.Move);
        }

        return call;
    }

    private Place? WrittenPlace(LocalVariable local)
    {
        if(!local.IsRef || local.Parameter is { Modifier: { IsRef: true, IsReadonly: false, Ownership: OwnershipKind.Borrowed } })
        {
            return Place.Of(local);
        }

        return Aliased(local) is { } referent ? Place.Of(referent) : null;
    }

    private static Action Lending(Lease lease)
    {
        return lease switch
        {
            Lease.Borrowed => Action.Borrow,
            Lease.Frozen => Action.Freeze,
            _ => Action.View,
        };
    }

    private IEnumerable<Expression> Operands(IReadOnlyList<(Expression Target, Expression Value, Expression? Operand)> stores)
    {
        return stores.Select(store => store.Operand).OfType<Expression>().Distinct(ReferenceEqualityComparer.Instance).Cast<Expression>()
            .Where(operand => !HandOuts.RefusesAny(
                stores.Where(store => ReferenceEquals(store.Operand, operand)).Select(store => (store.Value.Type, store.Target.Type)), OwnedSlots.Clones, context.Model.TypeInterner));
    }
}