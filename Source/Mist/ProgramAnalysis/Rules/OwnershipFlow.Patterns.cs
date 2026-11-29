using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A pattern variable that lends its scrutinee (ownership-v3 Requirement 10.1) is granted its lease where it binds, from the
/// scrutinee's state as a borrow is: each place the scrutinee names is judged for the lease's action and holds the loan until
/// the pattern's scope is left. Its loans survive a join only where both paths bound it, since a path that never bound it
/// lends nothing. Those loans lie on what the variable leases, not on the variable, so a lend of it or a call that changes it
/// is judged at those places too (<see cref="Lenders"/>). A moving binding reserves its holder where it binds, reading it as
/// moved until <see cref="LifetimeOwners.Bind"/>'s hand-off makes the move final or a scope left unentered gives it back.
/// A move its holder's loans or installation refuse moves nothing and gives the binding a value of its own, so the binding's
/// later uses are not a second report of it.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private readonly IReadOnlySet<LocalVariable>? movers = moving;

    private Dictionary<LocalVariable, PatternSite>? sitesOf;

    private PatternSite? SiteOf(LocalVariable binding)
    {
        if(sitesOf is null)
        {
            sitesOf = new Dictionary<LocalVariable, PatternSite>(ReferenceEqualityComparer.Instance);
            foreach(var site in PatternBindings.Sites(parents.Keys))
            {
                _ = sitesOf.TryAdd(site.Binding, site);
            }
        }

        return sitesOf.GetValueOrDefault(binding);
    }

    private bool Moves(LocalVariable bound)
    {
        return movers?.Contains(bound) ?? SiteOf(bound) is { Moves: true, Nested: false, Payload: false };
    }

    private bool OwnsByRole(LocalVariable bound)
    {
        return locals.OwnsByRole(bound) || SiteOf(bound) is { Moves: true, Nested: false, Payload: false };
    }

    private Expression? ScrutineeOf(LocalVariable bound)
    {
        return SiteOf(bound) is { Nested: false } site ? site.Scrutinee : null;
    }

    private State Bound(State state, LocalVariable bound, object pattern)
    {
        if(!OwnsByRole(bound))
        {
            return Granted(BindValue(state, bound, ScrutineeOf(bound), pattern), bound);
        }

        var site = SiteOf(bound);
        var holders = Moves(bound) && site is not null ? MovedSources(site.Scrutinee).Where(Tracked).ToImmutableHashSet() : [];
        if(holders.Any(holder => InstalledHit(state, holder) is not null || LoanAccess(state, holder) is not null || Lent(state, holder, Action.Move, evaluated: true) is not null))
        {
            return BindValue(state, bound, null, pattern);
        }

        state = BindValue(state, bound, holders.IsEmpty || holders.All(holder => !holder.Via.IsEmpty) ? null : site!.Scrutinee, pattern);
        if(holders.IsEmpty)
        {
            return state;
        }

        return state with
        {
            Moved = holders.Aggregate(state.Moved, (moved, holder) => moved.SetItem(holder, new Moved(site!.Pattern, Dropped: false))),
            Unentered = state.Unentered.SetItem(bound, holders),
        };
    }

    private State Unreserved(State state, object key)
    {
        foreach(var (binding, holders) in state.Unentered)
        {
            if(!declaringBlocks.TryGetValue(binding, out var home) || !ReferenceEquals(home, key))
            {
                continue;
            }

            var pattern = SiteOf(binding)?.Pattern;
            state = state with
            {
                Moved = state.Moved.RemoveRange(holders.Where(holder => state.Moved.TryGetValue(holder, out var moved) && ReferenceEquals(moved.Node, pattern))),
                Unentered = state.Unentered.Remove(binding),
            };
        }

        return state;
    }

    private State HandOffs(State before, State after, FlowStep step)
    {
        foreach(var binding in before.Unentered.Keys)
        {
            if(after.Unentered.ContainsKey(binding) && HandsOff(before, after, step, binding) && !InEndingGuard(step.Node, binding))
            {
                after = after with { Unentered = after.Unentered.Remove(binding) };
            }
        }

        return after;
    }

    private static bool HandsOff(State before, State after, FlowStep step, LocalVariable binding)
    {
        return after.Moved.Keys.Any(place => ReferenceEquals(place.Root, binding) && !before.Moved.ContainsKey(place))
            || after.Values.Keys.Concat(before.Values.Keys).Distinct().Any(place => ReferenceEquals(place.Root, binding)
                && !(before.Values.TryGetValue(place, out var was) && after.Values.TryGetValue(place, out var now) && was.SetEquals(now)))
            || (step is { Kind: FlowStepKind.Evaluate, Node: var call } && (CallArguments.Of(call, OwnedSlots.Clones) ?? []).Any(pair =>
                OwnershipAnalyzer.Unwrapped(pair.Argument) is LocalReferenceExpression { Local: var lent } && ReferenceEquals(lent, binding)
                && CallAction(pair.Argument, pair.Taken) is { } action && PatternBindings.HandsOff(action, binding.Type)));
    }

    private bool InEndingGuard(object node, LocalVariable binding)
    {
        return SwitchTests.GuardOf(node, parents) is var (choice, arm) && SwitchTests.TestedAfter(choice, arm) && SiteOf(binding) is { Test: SwitchArm tested }
            && choice.Arms.Contains(tested);
    }

    private bool EndsTested(Place place, Expression at, Action action)
    {
        if(SwitchTests.GuardOf(at, parents) is not var (choice, arm))
        {
            return false;
        }

        var handsOff = PatternBindings.HandsOff(action, at.Type);
        var tested = handsOff ? Tests(choice, place) : action == Action.Borrow && MovedSources(choice.Scrutinee).Any(place.IsAncestorOf);
        return SwitchTests.Ends(choice, arm, handsOff || action == Action.Borrow, tested);
    }

    private bool Tests(SwitchExpression choice, Place place)
    {
        return MovedSources(choice.Scrutinee).Any(tested => tested.Equals(place) || place.IsAncestorOf(tested))
            || (SiteOf(place.Root) is { Test: SwitchArm arm } && choice.Arms.Contains(arm) && OwnsByRole(place.Root));
    }

    private bool JudgeReserved(State state, Place place, Expression at)
    {
        foreach(var holders in state.Unentered.Values)
        {
            foreach(var holder in holders)
            {
                if((holder.Equals(place) || holder.IsAncestorOf(place) || place.IsAncestorOf(holder)) && state.Moved.ContainsKey(holder))
                {
                    context.Report(ProgramAnalysisDiagnostics.UseAfterMove, at.Node, [at], new NameValue(holder.Display), new EnumValue("moved"));
                    return true;
                }
            }
        }

        return false;
    }

    private bool JudgeGuardEnds(Place place, Expression at, Action action)
    {
        if(!EndsTested(place, at, action))
        {
            return false;
        }

        context.Report(ProgramAnalysisDiagnostics.GuardEndsTestedValue, at.Node, [at], new EnumValue(Verb(action)), new NameValue(place.Display));
        return true;
    }

    private void JudgeCalleeWrites(InvocationExpression invocation, Method method, Expression receiver, Place held)
    {
        if(ThisTiers.ExtensionReceiver(method) is not null)
        {
            _ = tiers.Required(method) >= ThisTier.Borrowed && JudgeGuardEnds(held, receiver, Action.Borrow);
            return;
        }

        foreach(var (field, use) in tiers.FieldUses(method))
        {
            if(use.HasFlag(FieldUse.Writes) && Place.Holds(field, held.Type) && JudgeGuardEnds(held.Child(field), invocation, Action.Write))
            {
                return;
            }
        }
    }

    private void JudgeBind(State state, FlowStep step)
    {
        if(step is { Kind: FlowStepKind.Bind, Variable: { } bound } && Moves(bound) && SiteOf(bound) is { } site)
        {
            foreach(var holder in MovedSources(site.Scrutinee).Where(Tracked))
            {
                JudgeAction(state, holder, site.Scrutinee, Action.Move);
            }
        }
    }

    private static ImmutableDictionary<LocalVariable, ImmutableHashSet<Place>> JoinUnentered(
        ImmutableDictionary<LocalVariable, ImmutableHashSet<Place>> left, ImmutableDictionary<LocalVariable, ImmutableHashSet<Place>> right)
    {
        foreach(var (binding, holders) in right)
        {
            left = left.SetItem(binding, left.TryGetValue(binding, out var prior) ? prior.Union(holders) : holders);
        }

        return left;
    }
    private (Expression Scrutinee, Lease Kind)? Grant(LocalVariable bound)
    {
        return locals.PatternOf(bound) is { Scrutinee: var scrutinee } && !locals.Failed(bound) && LeaseOf(bound) is { } lease ? (scrutinee, lease) : null;
    }

    private IEnumerable<Place> Anchors(Expression scrutinee)
    {
        return MovedSources(scrutinee).Select(ProgramAnalysis.Anchors.Cut).Distinct();
    }

    private State Granted(State state, LocalVariable bound)
    {
        if(Grant(bound) is not var (scrutinee, lease))
        {
            return state;
        }

        var loans = Anchors(scrutinee).SelectMany(source => ValuesOf(state.Values, source).Select(value => new Loan(source, lease, value))).ToImmutableHashSet();
        return state with { Leases = state.Leases.SetItem(bound, loans) };
    }

    private void JudgeGrant(State state, FlowStep step)
    {
        if(step is { Kind: FlowStepKind.Bind, Variable: { } bound } && Grant(bound) is var (scrutinee, lease))
        {
            foreach(var source in Anchors(scrutinee))
            {
                JudgeLending(state, bound, source, scrutinee, Lending(lease));
            }
        }
    }

    private IEnumerable<Place> Lenders(Place place)
    {
        return Grant(place.Root) is var (scrutinee, _) ? Anchors(scrutinee).Select(anchor => place.Path.Aggregate(anchor, (current, field) => current.Child(field))) : [];
    }

    private void JudgeLenders(State state, Place place, Expression at, Action action)
    {
        foreach(var lender in Lenders(place))
        {
            if(Blocking(state, lender, action) is var (child, held))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.CompositeState, at.Node, [at], new EnumValue(Verb(action)), new NameValue(place.Display), new NameValue(child.RelativeTo(lender)),
                    new EnumValue(Describe(held)));
                return;
            }
        }
    }

    private void JudgeLenderUses(State state, InvocationExpression invocation)
    {
        if(invocation.Method is not { } method || ThisTiers.ReceiverOf(invocation) is not { } receiver)
        {
            return;
        }

        foreach(var lender in ReceiverPlaces(invocation).SelectMany(Lenders).Where(lender => StateOf(state, lender) != Held.Live))
        {
            _ = JudgeFieldUses(state, invocation, method, receiver, lender);
        }
    }

    private ImmutableDictionary<LocalVariable, ImmutableHashSet<Loan>> JoinLeases(
        ImmutableDictionary<LocalVariable, ImmutableHashSet<Loan>> left, ImmutableDictionary<LocalVariable, ImmutableHashSet<Loan>> right)
    {
        var leases = left;
        foreach(var (recipient, lease) in right)
        {
            leases = leases.SetItem(recipient, leases.TryGetValue(recipient, out var prior) ? prior.Union(lease) : lease);
        }

        return leases.RemoveRange(leases.Keys.Where(recipient => locals.PatternOf(recipient) is not null && !(left.ContainsKey(recipient) && right.ContainsKey(recipient))));
    }
}