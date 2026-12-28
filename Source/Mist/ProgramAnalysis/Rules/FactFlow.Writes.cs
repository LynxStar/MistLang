using System.Collections.Immutable;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private FactState ApplyWrites(FactState state, StepChanges changes)
    {
        if(changes.StructReceiver is { } receiver)
        {
            state = ForgetMembers(state, receiver);
        }

        if(changes.Fields.Mutable)
        {
            foreach(var holder in state.Bindings.Order)
            {
                if(changes.Fields.Includes(holder))
                {
                    state = End(state, holder);
                }
            }
        }

        foreach(var place in changes.Arguments)
        {
            state = Replace(state, place, argument: true);
        }

        return EndCovered(state, changes.Called, null);
    }

    private FactState End(FactState state, object holder)
    {
        var old = state.Bindings.Values[holder];
        var value = reading.Fresh(ref state, HolderType(holder) ?? old.Type, old.DisplayName, old.Node);
        state = Release(state, old) with { Bindings = state.Bindings.Set(holder, value) };
        return EndAliases(StorePresence(state, holder, null, throughAlias: false), holder);
    }

    private FactState EndCovered(FactState state, WriteReach reach, object? written)
    {
        if(ReferenceEquals(reach, WriteReach.Nothing))
        {
            return state;
        }

        foreach(var holder in state.Bindings.Order.ToList())
        {
            if(!Equals(holder, written) && reach.Covers(holder))
            {
                state = End(state, holder);
            }
        }

        return state;
    }

    private FactState EndAliases(FactState state, object holder)
    {
        foreach(var alias in holders.AliasesOf(holder))
        {
            if(state.Bindings.Get(alias) is { } old)
            {
                var value = reading.Fresh(ref state, HolderType(alias) ?? old.Type, old.DisplayName, old.Node);
                state = state with { Bindings = state.Bindings.Set(alias, value) };
                state = StorePresence(state, alias, null, throughAlias: false);
            }
        }

        return state;
    }

    private static IMistType? HolderType(object holder)
    {
        return holder switch
        {
            Field field => field.Type,
            LocalVariable local => local.Type,
            _ => null,
        };
    }

    private FactState Replace(FactState state, ChangedPlace place, bool argument)
    {
        var target = place.Target;
        var resolved = place.Resolve(ref state, reading);
        if(resolved.Holder is { } holder)
        {
            var type = argument ? HolderType(holder) ?? target.Type : target.Type;
            var value = reading.Fresh(ref state, type, RefinementFindings.Display(target), target.Node);
            state = state with { Bindings = state.Bindings.Set(holder, value), StableHolders = state.StableHolders.Remove(holder) };
            state = EndAliases(StorePresence(state, holder, null, throughAlias: false), holder);
        }

        return EndStore(state, resolved);
    }

    private FactState EndStore(FactState state, ResolvedPlace place)
    {
        foreach(var holder in place.Referents)
        {
            state = state.Bindings.Get(holder) is not null ? End(state, holder) : EndAliases(state, holder);
        }

        return EndCovered(state, place.Reach, place.Holder);
    }

    private FactState Exchanged(FactState state, object exchange, ImmutableArray<StoreChange> stores)
    {
        var before = state;
        foreach(var store in stores)
        {
            state = Replace(state, store.Place, argument: false);
        }

        if(exchange is ReplaceExpression replace)
        {
            state = state with { Bindings = state.Bindings.Set(replace, flowGraphs.FactValues.Create(replace.Type, RefinementFindings.Display(replace), replace.Node)) };
            state = RememberPayload(state, replace, PayloadTag(before, stores[0].Place.Target));
        }

        foreach(var (place, value, _) in stores)
        {
            var target = place.Target;
            if(reading.Holder(ref state, target) is { } stored)
            {
                state = RememberPayload(state, stored, PayloadTag(before, value));
            }

            state = StorePresence(state, BodyHolders.Named(target), value, before: before);
        }

        return state;
    }
}