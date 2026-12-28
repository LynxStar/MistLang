using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal abstract record PatternLifetime(MovingPatternSite Site);

internal sealed record PatternHandoff(MovingPatternSite Site, object Holder, bool Temporary) : PatternLifetime(Site);

internal sealed record RelevantPatternLifetime(MovingPatternSite Site) : PatternLifetime(Site);

internal sealed record PatternReleases(ILookup<object, PatternHandoff> ByHolder, IEnumerable<ExitValue> Alternatives);

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<object, List<PatternLifetime>> bound = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, PatternLifetime> bindings = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PatternLifetime> failing = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SwitchExpression> heldSwitches = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SwitchExpression, Expression> heldFieldOwners = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SwitchExpression, IReadOnlyList<Expression>> heldLeaves = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SwitchExpression, IReadOnlyList<Expression>> lentLeaves = new(ReferenceEqualityComparer.Instance);

    public bool HoldsScrutinee(SwitchExpression choice)
    {
        return heldSwitches.Contains(choice);
    }

    internal void HoldSwitch(SwitchExpression choice)
    {
        RequireWritable();
        _ = heldSwitches.Add(choice);
    }

    public IReadOnlyList<Expression> HeldLeaves(SwitchExpression choice)
    {
        return heldLeaves.GetValueOrDefault(choice) ?? [];
    }

    internal void HoldLeaves(SwitchExpression choice, IReadOnlyList<Expression> leaves)
    {
        RequireWritable();
        if(leaves.Count > 0)
        {
            heldLeaves[choice] = leaves;
        }
    }

    public IReadOnlyList<Expression> LentLeaves(SwitchExpression choice)
    {
        return lentLeaves.GetValueOrDefault(choice) ?? [];
    }

    internal void LendLeaves(SwitchExpression choice, IReadOnlyList<Expression> leaves)
    {
        RequireWritable();
        lentLeaves[choice] = leaves;
    }

    public Expression? SwitchFieldOwner(SwitchExpression choice)
    {
        return heldFieldOwners.GetValueOrDefault(choice);
    }

    internal void HoldSwitchFieldOwner(SwitchExpression choice, Expression owner)
    {
        RequireWritable();
        heldFieldOwners[choice] = owner;
    }

    public IEnumerable<PatternHandoff> Handoffs => bound.Values.SelectMany(sites => sites).OfType<PatternHandoff>();

    public IEnumerable<RelevantPatternLifetime> ReleasedCallResults => bound.Values.SelectMany(sites => sites).OfType<RelevantPatternLifetime>();

    public PatternReleases MatchedReleases(IReadOnlyList<SwitchExpression> choices, IEnumerable<Expression> tested, IReadOnlySet<object> scope)
    {
        var moves = Handoffs.Where(move => scope.Contains(move.Site.Test)).ToList();
        var byHolder = moves.ToLookup(move => move.Holder, ReferenceEqualityComparer.Instance);
        var unmatched = choices.Where(choice => HoldsScrutinee(choice) && !byHolder.Contains(choice.Scrutinee)).Select(choice => choice.Scrutinee);
        var temporaries = choices.SelectMany(HeldLeaves).Concat(unmatched).Concat(tested);
        return new(byHolder, temporaries.Select(value => ExitValue.Temporary("matched temporary", value))
            .Concat(moves.SelectMany(Alternatives)).Concat(ReleasedResults(scope)));
    }

    private IEnumerable<ExitValue> ReleasedResults(IReadOnlySet<object> scope)
    {
        foreach(var site in ReleasedCallResults.Select(lifetime => lifetime.Site))
        {
            if(scope.Contains(site.Test) && ReleaseOf(site.Binding) != LifetimeRelease.None)
            {
                yield return new(site.Binding, site.Binding.Name, site.Binding.Type, site.Pattern.Node, Awaitable: true);
            }
        }
    }

    // Each test has its own diagnostic site even when a failed guard returns the same temporary to another arm.
    private IEnumerable<ExitValue> Alternatives(PatternHandoff move)
    {
        var site = move.Site;
        if(ReleaseOf(site.Binding) != LifetimeRelease.None)
        {
            yield return new(site.Binding, site.Binding.Name, site.Binding.Type, site.Pattern.Node);
        }

        if(move.Temporary && ReleaseOf(move.Holder) != LifetimeRelease.None)
        {
            yield return new(move.Holder, "matched temporary", site.Scrutinee.Type, site.Pattern.Node);
        }
    }

    public IReadOnlyList<PatternLifetime> Bound(object scope)
    {
        return bound.TryGetValue(scope, out var sites) ? sites : [];
    }

    public bool EndsOnFailure(PatternLifetime lifetime)
    {
        return failing.Contains(lifetime);
    }

    public PatternLifetime? BindingAt(object test)
    {
        return bindings.GetValueOrDefault(test);
    }

    public bool EndsMatched(object match)
    {
        return BindingAt(match) is not null || (match is SwitchExpression choice
            && (HoldsScrutinee(choice) || HeldLeaves(choice).Count > 0 || choice.Arms.Any(arm => BindingAt(arm) is not null)));
    }

    public bool AwaitsPatternExit(object test)
    {
        return BindingAt(test) is RelevantPatternLifetime lifetime && TaskResult.Awaits(lifetime.Site.Binding.Type);
    }

    public PatternHandoff? Taken(object test)
    {
        return BindingAt(test) as PatternHandoff;
    }

    internal void Bind(PatternLifetime lifetime)
    {
        RequireWritable();
        var site = lifetime.Site;
        bindings.Add(site.Test, lifetime);
        bindings.Add(site.Pattern, lifetime);

        if(!bound.TryGetValue(site.Scope, out var sites))
        {
            sites = [];
            bound.Add(site.Scope, sites);
        }

        sites.Add(lifetime);
        if(site.Scope is IfStatement branch && !PatternBindings.BindsWhenFalse(branch.Condition, site))
        {
            _ = failing.Add(lifetime);
        }

        _ = changing.Add(site.Binding);
        Cover(site.Binding);
        if(lifetime is PatternHandoff handoff)
        {
            _ = changing.Add(handoff.Holder);
            if(!handoff.Temporary)
            {
                Owe(handoff.Holder);
            }
        }
        else
        {
            Owe(site.Binding);
        }
    }

    internal PatternHandoff? Handoff(FlowStep step)
    {
        return step.Kind == FlowStepKind.Bind && step.Node is Pattern ? Taken(step.Node) : null;
    }
}