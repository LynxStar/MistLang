using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record PatternHandoff(MovingPatternSite Site, object Holder, bool Temporary);

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<object, List<PatternHandoff>> bound = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, PatternHandoff> taken = new(ReferenceEqualityComparer.Instance);

    public IEnumerable<PatternHandoff> Handoffs => bound.Values.SelectMany(sites => sites);

    public IReadOnlyList<PatternHandoff> Bound(object scope)
    {
        return bound.TryGetValue(scope, out var sites) ? sites : [];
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