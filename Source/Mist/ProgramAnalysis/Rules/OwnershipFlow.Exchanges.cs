using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// An exchange read as the stores it makes, each judged and applied as an assignment's is. Every move is made
/// before any location is written, and every local takes what its new value held before the exchange, so that a
/// swap leaves each operand live and holding the other's value. What an exchange means for an owned value
/// beyond that, the Owning_Slot and Live checks and the ending of an old value, is ownership-v3 Requirement 8.6,
/// 8.7 and 9, which this does not decide.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private void JudgeExchange(State state, object exchange)
    {
        foreach(var (target, value) in Exchanges.Stores(exchange))
        {
            if(target is not LocalReferenceExpression written)
            {
                JudgeWrite(state, target, value);
                continue;
            }

            if(RefusedAliasStore(written, value) is { } aliased)
            {
                JudgeNonOwningFieldStore(value, aliased);
                continue;
            }

            foreach(var moved in LocalOwnership.Sources(value).Where(source => Tracked(source) && MovesInto(written.Local, source)))
            {
                JudgeAction(state, moved, value, Action.Move);
                JudgeShared(state, value, $"owned binding '{written.Local.Name}'", written.Local.Ownership == OwnershipKind.Owned);
            }
        }
    }

    private State Exchanged(State state, object exchange)
    {
        var before = state;
        var stores = Exchanges.Stores(exchange);

        foreach(var (target, value) in stores)
        {
            state = target is LocalReferenceExpression written
                ? LocalOwnership.Sources(value).Where(source => MovesInto(written.Local, source)).Aggregate(state, (current, source) => Move(current, source, value))
                : Stored(state, target, value);
        }

        foreach(var (target, value) in stores)
        {
            if(target is LocalReferenceExpression { Local: var local } written)
            {
                if(RefusedAliasStore(written, value) is not null || (local.IsRef && !Tracked(Place.Of(local))))
                {
                    continue;
                }

                state = local.IsRef
                    ? BindValue(state, local, value, exchange, assignment: true)
                    : Forget(state, local) with { Values = state.Values.SetItem(Place.Of(local), BindValue(before, local, value, exchange, assignment: true).Values[Place.Of(local)]) };
            }
            else if(Place.Of(target) is { } slot)
            {
                state = state with { Moved = Without(state.Moved, slot).Remove(slot) };
            }

            if(LocalStoragePath.Of(target) is { Receiver: not null } storage)
            {
                state = state with { Moved = state.Moved.Remove(Place.Of(storage.Local)) };
            }
        }

        return state;
    }
}