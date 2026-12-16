using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record PatternHandoff(MovingPatternSite Site, object Holder, bool Temporary);

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<object, List<PatternHandoff>> bound = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, PatternHandoff> taken = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PatternHandoff> failing = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SwitchExpression> heldSwitches = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SwitchExpression, Expression> heldFieldOwners = new(ReferenceEqualityComparer.Instance);

    public bool HoldsScrutinee(SwitchExpression choice)
    {
        return heldSwitches.Contains(choice);
    }

    internal void HoldSwitch(SwitchExpression choice)
    {
        _ = heldSwitches.Add(choice);
    }

    public Expression? SwitchFieldOwner(SwitchExpression choice)
    {
        return heldFieldOwners.GetValueOrDefault(choice);
    }

    internal void HoldSwitchFieldOwner(SwitchExpression choice, Expression owner)
    {
        heldFieldOwners[choice] = owner;
    }

    public IEnumerable<PatternHandoff> Handoffs => bound.Values.SelectMany(sites => sites);

    public IReadOnlyList<PatternHandoff> Bound(object scope)
    {
        return bound.TryGetValue(scope, out var sites) ? sites : [];
    }

    public bool EndsOnFailure(PatternHandoff handoff)
    {
        return failing.Contains(handoff);
    }

    public PatternHandoff? Taken(object test)
    {
        return taken.GetValueOrDefault(test);
    }

    internal void Bind(PatternHandoff handoff)
    {
        var site = handoff.Site;
        taken.Add(site.Test, handoff);
        taken.Add(site.Pattern, handoff);

        if(!bound.TryGetValue(site.Scope, out var sites))
        {
            sites = [];
            bound.Add(site.Scope, sites);
        }

        sites.Add(handoff);
        if(site.Scope is IfStatement branch && !PatternBindings.BindsWhenFalse(branch.Condition, site))
        {
            _ = failing.Add(handoff);
        }

        _ = changing.Add(handoff.Holder);
        _ = changing.Add(site.Binding);
        if(!handoff.Temporary)
        {
            Owe(handoff.Holder);
        }
    }

    internal PatternHandoff? Handoff(FlowStep step)
    {
        return step.Kind == FlowStepKind.Bind && step.Node is Pattern ? Taken(step.Node) : null;
    }
}