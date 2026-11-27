using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A statement's stores, whether an assignment's, a deconstruction's or an exchange's, are made in two steps: every
/// move is made against the state before the statement, and then each local takes what its new value held before the
/// statement, so that <c>(a, b) = (b, a)</c> leaves both live. A tuple the statement takes apart is consumed once, as a
/// whole, and its elements move nothing of their own. A lease target moves nothing and replaces its loans. Writing a
/// local writes its own place, which a frozen, borrowed or copied loan of it refuses; a ref local stands for what it
/// refers to. What an exchange means for an owned value beyond that is ownership-v3 Requirements 8.6, 8.7 and 9.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private State Written(State state, object node, IReadOnlyList<(Expression Target, Expression Value, Expression? Operand)> stores, bool coalescing)
    {
        var before = state;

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

            if(LocalStoragePath.Of(target) is { Receiver: not null } storage)
            {
                state = state with { Moved = state.Moved.Remove(Place.Of(storage.Local)) };
            }

            state = Stored(state, target, value);
        }

        foreach(var (target, value, _) in stores)
        {
            if(target is LocalReferenceExpression { Local: var local })
            {
                state = Rebound(state, before, local, value, node, coalescing);
            }
        }

        return state;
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

    private void JudgeStores(State state, IReadOnlyList<(Expression Target, Expression Value, Expression? Operand)> stores)
    {
        var call = CallScope(state);

        foreach(var operand in Operands(stores))
        {
            call = JudgeMoves(state, call, operand, into: null);
        }

        foreach(var (target, value, operand) in stores)
        {
            if(target is not LocalReferenceExpression { Local: var local })
            {
                call = JudgeWrite(state, call, target, value);
            }
            else if(operand is null && !local.IsRef && LeaseOf(local) is { } lease)
            {
                foreach(var source in MovedSources(value))
                {
                    JudgeAction(state, source, value, Lending(lease));
                }
            }
            else if(operand is null)
            {
                call = JudgeMoves(state, call, value, local);
            }
        }

        foreach(var (target, _, _) in stores)
        {
            if(target is LocalReferenceExpression { Local: var local } && WrittenPlace(local) is { } place && OwnedSlots.IsOwnedValue(place.Type))
            {
                JudgeAction(state, place, target, Action.Write, evaluated: false);
            }
        }
    }

    private State JudgeMoves(State state, State call, Expression value, LocalVariable? into)
    {
        foreach(var moved in MovedSources(value).Where(source => Tracked(source) && (into is null || MovesInto(into, source))).ToList())
        {
            if(!RefusedInCall(call, moved, value, Action.Move))
            {
                JudgeAction(state, moved, value, Action.Move);

                if(into is not null)
                {
                    JudgeShared(state, value, $"owned binding '{into.Name}'", Honoured(into) == OwnershipKind.Owned);
                }
            }

            call = Hold(call, moved, value, Action.Move);
        }

        return call;
    }

    private Place? WrittenPlace(LocalVariable local)
    {
        if(!local.IsRef)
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