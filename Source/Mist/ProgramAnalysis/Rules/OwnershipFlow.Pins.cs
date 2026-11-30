using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Enforces <see cref="ProgramAnalysisDiagnostics.OperandChangedInCall"/> (ownership-v3 Requirement 7): a call's operand is
/// pinned from the step that evaluates it to the call's own step, so what is evaluated in between, a nested call or an
/// assignment among the later operands, cannot end or replace it. The operands of one call judged against each other at its
/// step belong to <see cref="RefusedInCall"/>, so a pin covers only the steps between.
/// </summary>
internal sealed partial class OwnershipFlow
{
    internal sealed record Pin(Place Place, Action Action, bool Copied, bool ByLocation, object Call, bool OnAccessor = false);

    private Dictionary<Expression, (object Call, CallOperand Operand, bool OnAccessor)>? pinSites;

    private static State Unpinned(State state, FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate && state.Pinned.ContainsKey(step.Node) ? state with { Pinned = state.Pinned.Remove(step.Node) } : state;
    }

    private State Pinning(State state, FlowStep step)
    {
        if(step is not { Kind: FlowStepKind.Evaluate, Node: Expression operand } || !PinSites().TryGetValue(operand, out var site))
        {
            return state;
        }

        var places = PinnedPlaces(operand).ToList();
        if(places.Count == 0 && site.Operand.Action is Action.Write or Action.View or Action.SlotBorrow)
        {
            places = [.. RefLoans.Of(operand, self, Referred).Select(loan => loan.Place)];
        }

        var pins = places.Where(Stateful)
            .Select(place => new Pin(place, site.Operand.Action, site.Operand.Copied, site.Operand.ByLocation, site.Call, site.OnAccessor)).ToImmutableHashSet();

        return pins.IsEmpty ? state : state with
        {
            Pinned = state.Pinned.SetItem(site.Call, state.Pinned.TryGetValue(site.Call, out var prior) ? prior.Union(pins) : pins),
        };
    }

    private IEnumerable<Place> PinnedPlaces(Expression operand)
    {
        return locals.Selected(operand).SelectMany(leaf => Placed(leaf, lending: false)).Distinct();
    }

    private Dictionary<Expression, (object Call, CallOperand Operand, bool OnAccessor)> PinSites()
    {
        if(pinSites is { } known)
        {
            return known;
        }

        var sites = new Dictionary<Expression, (object, CallOperand, bool)>(ReferenceEqualityComparer.Instance);

        foreach(var use in parents.Values.Distinct(ReferenceEqualityComparer.Instance))
        {
            foreach(var operand in IsCall(use) ? CallOperands.Of(use, tiers).Where(operand => FlowGraphs.Shared.Reads.ReadOf(operand.Operand) is null) : [])
            {
                _ = sites.TryAdd(operand.Operand, (use, operand, false));
            }

            if(Accessed(use) is { } accessed)
            {
                var receiver = accessed is IndexExpression index ? index.Receiver : ((MemberAccessExpression)accessed).Receiver;
                _ = sites.TryAdd(receiver, (use, new CallOperand(receiver, Action.View, Copied: false), true));
            }
        }

        return pinSites = sites;
    }

    private Expression? Accessed(object use)
    {
        var accessed = use switch
        {
            AssignmentExpression { IsCoalescing: false, Target: var target } => target,
            CompoundAssignmentExpression { Target: var target } => target,
            IndexExpression index when !(parents.TryGetValue(index, out var store) && Accessed(store) is { } stored && ReferenceEquals(stored, index)) => index,
            _ => null,
        };

        return accessed is MemberAccessExpression { Member: PropertyResult } or IndexExpression { Indexer: not null } ? accessed : null;
    }

    private static bool IsCall(object node)
    {
        return node is InvocationExpression or NewExpression or ObjectInitializerAssignment { Add: not null } || CallArguments.IsOperatorCall(node);
    }

    private void JudgePins(State state, FlowStep step)
    {
        if(state.Pinned.IsEmpty)
        {
            return;
        }

        var pins = state.Pinned.Where(pair => !ReferenceEquals(pair.Key, step.Node)).SelectMany(pair => pair.Value).ToList();

        if(pins.Count == 0)
        {
            return;
        }

        var acts = step.Kind == FlowStepKind.Evaluate ? Acts(step.Node).ToList() : [];
        foreach(var (place, action, at, byLocation, whole) in acts.Concat(Ended(state, step, acts)))
        {
            if(pins.FirstOrDefault(pin => Changes(pin, place, action, byLocation, whole)) is { } pinned)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.OperandChangedInCall, at.Node, [at],
                    new EnumValue(Verb(action)), new NameValue(place.Display), new NameValue(Callee(pinned)), new NameValue(pinned.Place.Display));
            }
        }
    }

    private string Callee(Pin pin)
    {
        if(pin.OnAccessor)
        {
            return Accessed(pin.Call) is MemberAccessExpression { Member: PropertyResult { Property.Name: var name } } ? name : "this[]";
        }

        return CallArguments.Callee(pin.Call)?.Name ?? "the call";
    }

    private IEnumerable<(Place Place, Action Action, Expression At, bool ByLocation, bool Whole)> Ended(State state, FlowStep step, IReadOnlyList<(Place Place, Action Action, Expression At, bool ByLocation, bool Whole)> spelled)
    {
        foreach(var (place, moved) in Transferred(state, step).Moved)
        {
            if(!state.Moved.ContainsKey(place) && !spelled.Any(act => act.Action == Action.Move && act.Place.Equals(place)) && MoveSite(moved, step) is { } at)
            {
                yield return (place, Action.Move, at, false, true);
            }
        }
    }

    private Expression? MoveSite(Moved moved, FlowStep step)
    {
        return moved.Node as Expression ?? step.Node as Expression ?? SnapshotAt(step)?.Source ?? (step.Variable is { } bound ? SiteOf(bound)?.Scrutinee : null);
    }

    internal static bool Changes(Pin pin, Place place, Action action, bool byLocation, bool whole = true)
    {
        var ending = action is Action.Move or Action.Write || RequiresLive(action);

        // A borrow above an accessor's receiver reaches it only through a field the borrowing call writes, which Acts yields as
        // a write of that field, whole only where the callee stores the field itself (StaleTargetAnalyzer.Replaces). A
        // value-typed receiver is run on in its Storage_Location (ownership-v3 Requirement 7.2), so a later store into that
        // location changes what the accessor runs on without ending it: only a move ends it.
        if(pin.OnAccessor)
        {
            return (ThisTiers.IsValue(pin.Place.Type) ? action == Action.Move : ending) && ((whole && place.Equals(pin.Place)) || place.IsAncestorOf(pin.Place));
        }

        if(ending && (place.Equals(pin.Place) || place.IsAncestorOf(pin.Place)))
        {
            return true;
        }

        if(action == Action.Borrow && place.IsAncestorOf(pin.Place))
        {
            return true;
        }

        if(!pin.Copied)
        {
            return false;
        }

        return (ending && pin.Place.IsAncestorOf(place))
            || (action == Action.Borrow && byLocation && (place.Equals(pin.Place) || (pin.Place.IsAncestorOf(place) && ThroughValues(pin.Place, place))));
    }

    private static bool ThroughValues(Place ancestor, Place place)
    {
        return place.Path.Skip(ancestor.Path.Length).SkipLast(1).All(field => ThisTiers.IsValue(field.Type)) && ThisTiers.IsValue(ancestor.Type);
    }

    private IEnumerable<(Place Place, Action Action, Expression At, bool ByLocation, bool Whole)> Acts(object node)
    {
        switch(node)
        {
            case InvocationExpression invocation:
                var receiver = ThisTiers.ReceiverOf(invocation) ?? invocation;
                var acting = ReceiverAction(invocation, tiers);

                foreach(var held in ReceiverPlaces(invocation).Where(Stateful))
                {
                    yield return (held, acting, receiver, ThisTiers.IsValue(held.Type), true);

                    if(acting == Action.Borrow && invocation.Method is { } method)
                    {
                        foreach(var (field, use) in tiers.FieldUses(method))
                        {
                            if(use.HasFlag(FieldUse.Writes) && Place.Holds(field, held.Type))
                            {
                                yield return (held.Child(field), Action.Write, receiver, false, method.Body is not { } body || StaleTargetAnalyzer.Replaces(body, field, tiers));
                            }
                        }
                    }
                }

                break;

            case AssignmentExpression assignment:
                foreach(var (target, value) in Deconstructions.Pairs(assignment))
                {
                    foreach(var act in Stores(target, value))
                    {
                        yield return act;
                    }
                }

                break;

            case CompoundAssignmentExpression compound:
                foreach(var act in Stores(compound.Target, null))
                {
                    yield return act;
                }

                break;

            case SwapExpression or ReplaceExpression:
                foreach(var location in Exchanges.Written(node))
                {
                    var exchanged = OwnedSlots.IsOwnedValue(location.Type) ? Placed(location, lending: false).ToList() : [];

                    foreach(var act in exchanged.Count > 0 ? exchanged.Select(place => (place, Action.Exchange, location, false, true)) : Stores(location, null))
                    {
                        yield return act;
                    }
                }

                if(node is ReplaceExpression { Slot: var slot, Value: var put })
                {
                    foreach(var act in Taken(slot, put))
                    {
                        yield return act;
                    }
                }

                break;
        }

        if(IsCall(node))
        {
            foreach(var (argument, parameter, taken) in CallArguments.Of(node, OwnedSlots.Clones) ?? [])
            {
                if(CallAction(argument, taken) is { } action and not Action.Read)
                {
                    foreach(var place in PinnedPlaces(argument).Where(Stateful))
                    {
                        yield return (place, action, argument, LendingConvention.PassesLocation(parameter), true);
                    }
                }
            }
        }
    }

    private IEnumerable<(Place Place, Action Action, Expression At, bool ByLocation, bool Whole)> Stores(Expression target, Expression? value)
    {
        if(PlaceOf(target) is { } slot)
        {
            yield return (slot, Action.Write, target, false, true);
        }
        else if(target is MemberAccessExpression { Member: PropertyResult, Receiver: var receiver } && Place.Nearest(receiver, self, Referred) is { } holder)
        {
            yield return (holder, Action.Borrow, target, ThisTiers.IsValue(holder.Type), true);
        }

        if(value is not null)
        {
            foreach(var act in Taken(target, value))
            {
                yield return act;
            }
        }
    }

    private IEnumerable<(Place Place, Action Action, Expression At, bool ByLocation, bool Whole)> Taken(Expression target, Expression value)
    {
        return MovedSources(value).Where(source => Tracked(source) && (TakesStore(target) || (target is LocalReferenceExpression { Local: var local } && MovesInto(local, source))))
            .Select(moved => (moved, Action.Move, value, false, true));
    }

    private static ImmutableDictionary<object, ImmutableHashSet<Pin>> JoinPins(
        ImmutableDictionary<object, ImmutableHashSet<Pin>> left, ImmutableDictionary<object, ImmutableHashSet<Pin>> right)
    {
        foreach(var (call, pins) in right)
        {
            left = left.SetItem(call, left.TryGetValue(call, out var prior) ? prior.Union(pins) : pins);
        }

        return left;
    }

    private static bool SamePins(ImmutableDictionary<object, ImmutableHashSet<Pin>> left, ImmutableDictionary<object, ImmutableHashSet<Pin>> right)
    {
        return left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var found) && pair.Value.SetEquals(found));
    }
}