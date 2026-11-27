using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A slot borrow (ownership-v3 Requirement 7.3 and 7.4) lends a location that must be Live: nothing moved out of it or its
/// holders, no lease on it, its holders or anything inside it, and no installed value in it. A bare <c>ref</c> local is its
/// referent's location, so a lease taken through one is a lease of that location, and the location a <c>ref</c> local
/// itself aliases is no lease at all before the call; inside the call every earlier operand's loan forbids it. A
/// copyable location has no ownership state, so lending it is a write its holder must allow.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private sealed record Refresh(object Call, Place Place);

    internal static bool RequiresLive(Action action)
    {
        return action == Action.SlotBorrow;
    }

    private State JudgeSlotBorrow(State state, State call, Expression argument)
    {
        var places = PinnedPlaces(argument).Where(Stateful).ToList();

        foreach(var place in places)
        {
            if(Lives(call, place, argument, inCall: true) && Lives(state, place, argument, inCall: false))
            {
                continue;
            }

            _ = refusedInCall.Add(argument);
            break;
        }

        return places.Aggregate(call, (current, place) => Hold(current, place, argument, Action.SlotBorrow));
    }

    private bool Lives(State state, Place place, Expression at, bool inCall)
    {
        if(place.AncestorsAndSelf().FirstOrDefault(state.Moved.ContainsKey) is { } gone)
        {
            context.Report(ProgramAnalysisDiagnostics.UseAfterMove, at.Node, [at], new NameValue(gone.Display), new EnumValue(state.Moved[gone].Dropped ? "dropped" : "moved"));
            return false;
        }

        if(state.Values.Keys.Prepend(place).FirstOrDefault(held => (held.Equals(place) || place.IsAncestorOf(held)) && Installed(state, held)) is { } installed)
        {
            RefuseInstalledConsumption(installed, at, Verb(Action.SlotBorrow));
            return false;
        }

        foreach(var (lender, kind, value) in state.Leases.Values.SelectMany(loans => loans))
        {
            if(kind is not (Lease.ReadonlyRef or Lease.Ref) && !ValuesOf(state.Values, lender).Contains(value))
            {
                continue;
            }

            var located = Located(lender);

            if((located.Equals(place) || located.IsAncestorOf(place)) && (inCall || kind != Lease.Ref))
            {
                context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(located.Display), new EnumValue(Verb(Action.SlotBorrow)), new EnumValue(Display(kind)));
                return false;
            }

            if(place.IsAncestorOf(located))
            {
                ReportComposite(place, located, Lent(kind), at);
                return false;
            }
        }

        if(state.Moved.Keys.FirstOrDefault(place.IsAncestorOf) is { } child)
        {
            ReportComposite(place, child, Held.Moved, at);
            return false;
        }

        return true;
    }

    private void ReportComposite(Place place, Place child, Held held, Expression at)
    {
        context.Report(
            ProgramAnalysisDiagnostics.CompositeState, at.Node, [at],
            new EnumValue(Verb(Action.SlotBorrow)), new NameValue(place.Display), new NameValue(child.RelativeTo(place)), new EnumValue(Describe(held)));
    }

    private Place Located(Place lender)
    {
        if(lender.Root is not { IsRef: true, Parameter: null } alias || Aliased(alias) is not { } referent || Place.Of(referent, self, Aliased) is not { } at)
        {
            return lender;
        }

        return lender.Path.Aggregate(at, (holder, field) => holder.Child(field));
    }

    private void JudgeHolderWrite(State state, State call, Expression argument)
    {
        var location = OwnershipAnalyzer.Unwrapped(SlotBorrowArguments.Location(argument));
        var holder = location switch
        {
            MemberAccessExpression { Receiver: var receiver } => (Place.Nearest(receiver, self), receiver),
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } when self is not null => (Place.Of(self), location),
            _ => (null, location),
        };

        if(holder is ({ } written, var at) && (Lent(call, written, Action.Write, evaluated: true) ?? Lent(state, written, Action.Write, evaluated: true)) is var (lent, kind))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue("mutate"), new EnumValue(Display(kind)));
        }
    }

    private State Refreshed(State state, object call)
    {
        foreach(var (argument, _, taken) in CallArguments.Of(call, OwnedSlots.Clones) ?? [])
        {
            if(CallAction(argument, taken) != Action.SlotBorrow)
            {
                continue;
            }

            foreach(var place in PinnedPlaces(argument).Where(Stateful))
            {
                var renewed = state.Values.Keys.Where(held => held.Equals(place) || place.IsAncestorOf(held)).Prepend(place).Distinct();
                state = state with
                {
                    Values = renewed.Aggregate(state.Values, (values, held) => values.SetItem(held, ImmutableHashSet.Create<object>(new Refresh(call, held)))),
                };
            }
        }

        return state;
    }
}