using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A pattern variable that lends its scrutinee (ownership-v3 Requirement 10.1) is granted its lease where it binds, from the
/// scrutinee's state as a borrow is: each place the scrutinee names is judged for the lease's action and holds the loan until
/// the pattern's scope is left. Its loans survive a join only where both paths bound it, since a path that never bound it
/// lends nothing.
/// </summary>
internal sealed partial class OwnershipFlow
{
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
                JudgeAction(state, source, scrutinee, Lending(lease));
            }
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