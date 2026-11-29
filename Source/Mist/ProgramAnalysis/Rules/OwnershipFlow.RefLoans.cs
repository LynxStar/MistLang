using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// An exchange of an owned value writes and moves each location it takes from (ownership-v3 Requirement 8.7): each must be
/// Live, so nothing moved out of it or installed in it and no lease on it, its holders or anything inside it, judged once
/// its value is evaluated and at the place its location names, a <c>ref</c> local's referent or a copy's root. A swap moves
/// neither operand; each location takes a fresh identity, which ends every loan of what it held. A replace's value is stored
/// as an assignment's is. A location another rule already refuses is left to it: not an operand or readonly, not an
/// Owning_Slot, a pattern variable's, or <c>this</c>. A <c>ref</c> local lends each location <see cref="RefLoans"/> names.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private ImmutableHashSet<Loan> RefLoansOf(State state, Expression initializer, Lease kind)
    {
        return [.. RefLoans.Of(initializer, self, Referred)
            .SelectMany(loan => ValuesOf(state.Values, loan.Place).Select(value => new Loan(loan.Place, kind, value) { Interior = loan.Interior }))];
    }

    private State HoldInside(State call, Expression argument, Action action)
    {
        foreach(var (place, interior) in RefLoans.Of(argument, self, Referred).Where(loan => Stateful(loan.Place)))
        {
            var kind = action == Action.View ? Lease.ReadonlyRef : Lease.Ref;
            var loans = ValuesOf(call.Values, place).Select(value => new Loan(place, kind, value) { Interior = interior });
            call = call with { Leases = call.Leases.SetItem(place.Root, (call.Leases.TryGetValue(place.Root, out var prior) ? prior : []).Union(loans)) };
        }

        return call;
    }

    private State Exchanged(State state, object node)
    {
        if(Overlaps(node))
        {
            return state;
        }

        if(node is ReplaceExpression { Slot: var slot, Value: var value })
        {
            state = slot is LocalReferenceExpression { Local: var local }
                ? MovedSources(value).Where(source => MovesInto(local, source)).Aggregate(state, (current, source) => Move(current, source, value))
                : TakesStore(slot) ? MovedSources(value).Aggregate(state, (current, source) => Move(current, source, value)) : state;
        }

        foreach(var location in Exchanges.Written(node))
        {
            state = Renewed(state, node, location);
        }

        return state;
    }

    private State Renewed(State state, object node, Expression location)
    {
        if(PlaceOf(location) is { } place)
        {
            var renewed = state.Values.Keys.Where(held => held.Equals(place) || place.IsAncestorOf(held)).Prepend(place).Distinct().ToList();
            state = state with
            {
                Moved = Without(state.Moved, place).Remove(place),
                Values = renewed.Aggregate(state.Values, (values, held) => values.SetItem(held, ImmutableHashSet.Create<object>(new Refresh(node, held)))),
            };
        }

        return location is LocalReferenceExpression { Local: { IsRef: false } local } ? state with { Leases = state.Leases.Remove(local) } : state;
    }

    private void JudgeExchange(FlowGraph graph, State state, object node)
    {
        if(Overlaps(node))
        {
            return;
        }

        var live = Live(state, graph, node);
        var call = CallScope(state);
        var taken = Exchanges.Written(node).Where(location => OwnedSlots.IsOwnedValue(location.Type)).ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var location in taken.Cast<Expression>().Where(location => !RefusedOperand(location)))
        {
            JudgeExchanged(live, location);
        }

        foreach(var (target, value) in Exchanges.Stores(node))
        {
            if(node is ReplaceExpression && SelfMove(node, target, value) is { } moved)
            {
                context.Report(ProgramAnalysisDiagnostics.UseAfterMove, value.Node, [value], new NameValue(moved.Display), new EnumValue("moved"));
            }
            else if(!taken.Contains(target))
            {
                JudgeThroughAlias(state, call, target);
                call = target is LocalReferenceExpression ? call : JudgeWrite(state, call, target, value);
            }
            else if(node is ReplaceExpression && target is LocalReferenceExpression { Local: var local })
            {
                call = JudgeMoves(state, call, value, local);
            }
            else if(node is ReplaceExpression && TakesStore(target))
            {
                call = JudgeMoves(state, call, value, into: null);
            }
        }
    }

    private void JudgeExchanged(State state, Expression location)
    {
        if(OwnershipAnalyzer.Unwrapped(location) is LocalReferenceExpression { Local.IsContextBound: true } || PlaceOf(location) is not { } place || !Stateful(place) || ThroughRefusedLease(place))
        {
            return;
        }

        if(place.AncestorsAndSelf().FirstOrDefault(state.Moved.ContainsKey) is { } gone)
        {
            context.Report(ProgramAnalysisDiagnostics.UseAfterMove, location.Node, [location], new NameValue(gone.Display), new EnumValue(state.Moved[gone].Dropped ? "dropped" : "moved"));
            return;
        }

        if((state.Values.Keys.Prepend(place).FirstOrDefault(held => (held.Equals(place) || place.IsAncestorOf(held)) && Installed(state, held)) ?? InstalledHit(state, place)) is { } installed)
        {
            RefuseInstalledConsumption(installed, location, Verb(Action.Exchange));
            return;
        }

        if(Lent(state, place, Action.Exchange, evaluated: true) is var (lent, kind))
        {
            if(kind == Lease.Borrowed && Complained(state, place))
            {
                return;
            }

            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, location.Node, [location], new NameValue(lent.Display), new EnumValue(Verb(Action.Exchange)), new EnumValue(Display(kind)), Reading(state, lent, location));
            return;
        }

        if(!Composite(state, place, location, Action.Exchange))
        {
            _ = JudgeGuardEnds(place, location, Action.Exchange);
        }
    }

    private static bool Complained(State state, Place place)
    {
        return place.AncestorsAndSelf().Any(state.Complained.Contains);
    }

    private bool RefusedOperand(Expression location)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);

        if(ExchangeDecision.NotAnOperand(current) is not null)
        {
            return true;
        }

        while(true)
        {
            switch(current)
            {
                case MemberAccessExpression { Receiver: var receiver }:
                    current = OwnershipAnalyzer.Unwrapped(receiver);
                    continue;
                case LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } when Aliased(alias) is { } referent:
                    current = OwnershipAnalyzer.Unwrapped(referent);
                    continue;
                case ThisExpression when ReferenceEquals(current, OwnershipAnalyzer.Unwrapped(location)):
                    return true;
                case LocalReferenceExpression { Local: var root } when(locals.IsPatternVariable(root) && Grant(root) is null) || (locals.IsReceiver(root) && ReferenceEquals(current, OwnershipAnalyzer.Unwrapped(location))):
                    return true;
            }

            break;
        }

        var body = context.RootOf(location);
        var slot = SlotRoot.Of(location, LocalOwnership.For(body ?? location), tiers, context.MemberOf(location), body);
        return slot.Silent || OwningSlots.Why(slot) is not null;
    }
}