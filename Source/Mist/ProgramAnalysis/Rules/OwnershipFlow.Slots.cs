using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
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
        return action is Action.SlotBorrow or Action.Exchange;
    }

    private State JudgeSlotBorrow(State state, State call, Expression argument, bool takesContext)
    {
        var places = PinnedPlaces(argument).Where(Stateful).ToList();
        var spelled = PlaceOf(OwnershipAnalyzer.Unwrapped(SlotBorrowArguments.Location(argument)));

        foreach(var place in places)
        {
            var lent = new SlotLending(argument, takesContext, place.Equals(spelled));

            if(Lives(call, place, lent, inCall: true) && Lives(state, place, lent, inCall: false))
            {
                if(JudgeGuardEnds(place, argument, Action.SlotBorrow))
                {
                    break;
                }

                continue;
            }

            _ = refusedInCall.Add(argument);
            break;
        }

        return places.Aggregate(call, (current, place) => Hold(current, place, argument, Action.SlotBorrow));
    }

    private static bool TakesContext(object node)
    {
        return node switch
        {
            InvocationExpression invocation => invocation.ContextTypes.Count > 0,
            NewExpression creation => creation.ContextTypes.Count > 0,
            _ => false,
        };
    }

    private sealed record SlotLending(Expression At, bool TakesContext, bool Spelled);

    private bool Lives(State state, Place place, SlotLending lent, bool inCall)
    {
        var at = lent.At;
        var readJudged = lent.Spelled && !inCall;

        if(place.AncestorsAndSelf().FirstOrDefault(state.Moved.ContainsKey) is { } gone)
        {
            if(!readJudged || IsSelf(gone.Root))
            {
                context.Report(ProgramAnalysisDiagnostics.UseAfterMove, at.Node, [at], new NameValue(gone.Display), new EnumValue(state.Moved[gone].Dropped ? "dropped" : "moved"));
            }

            return false;
        }

        var installed = state.Values.Keys.Prepend(place).FirstOrDefault(held => (held.Equals(place) || place.IsAncestorOf(held)) && Installed(state, held))
            ?? (lent.TakesContext ? place.AncestorsAndSelf().Skip(1).FirstOrDefault(holder => Installed(state, holder)) : null);

        if(installed is not null)
        {
            if(at is not LocalReferenceExpression { Local.IsContextBound: true })
            {
                RefuseInstalledConsumption(installed, at, Verb(Action.SlotBorrow));
            }

            return false;
        }

        foreach(var (lender, kind, value) in AllLoans(state))
        {
            if(kind is not (Lease.ReadonlyRef or Lease.Ref) && !ValuesOf(state.Values, lender).Contains(value))
            {
                continue;
            }

            var located = Located(lender);

            if((located.Equals(place) || located.IsAncestorOf(place)) && (inCall || kind != Lease.Ref))
            {
                if(!(readJudged && kind == Lease.Borrowed && located.Equals(lender) && !IsSelf(lender.Root)))
                {
                    context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(located.Display), new EnumValue(Verb(Action.SlotBorrow)), new EnumValue(Display(kind)), Reading(state, located, at));
                }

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
        var location = SlotBorrowArguments.Location(argument);
        var referent = Referent(location);
        JudgeLocationHolder(state, call, referent, ReferenceEquals(referent, OwnershipAnalyzer.Unwrapped(location)) ? null : argument);
    }

    private void JudgeThroughAlias(State state, State call, Expression target)
    {
        if(target is LocalReferenceExpression { Local: { IsRef: true, Parameter: null } } && !MovedSources(target).Any(Stateful))
        {
            JudgeLocationHolder(state, call, Referent(target), target);
        }
    }

    private void JudgeLocationHolder(State state, State call, Expression location, Expression? through)
    {
        var (written, spelled) = location switch
        {
            MemberAccessExpression { Receiver: var receiver } => (Place.Nearest(receiver, self), receiver),
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } when self is not null => (Place.Of(self), location),
            _ => (null, location),
        };

        if(written is not null && (Lent(call, written, Action.Write, evaluated: true) ?? Lent(state, written, Action.Write, evaluated: true)) is var (lent, kind))
        {
            var at = through ?? spelled;
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue("mutate"), new EnumValue(Display(kind)), Reading(state, lent, location));
        }
    }

    private Expression Referent(Expression location)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        while(current is LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } && seen.Add(alias) && Aliased(alias) is { } referent)
        {
            current = referent;
        }

        return current;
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