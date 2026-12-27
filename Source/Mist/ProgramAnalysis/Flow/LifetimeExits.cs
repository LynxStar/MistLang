using Mist.ProgramModel.Model.Expressions;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class LifetimeExits
{
    private readonly Dictionary<object, Holdings> leaving = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Holdings> failing = new(ReferenceEqualityComparer.Instance);

    public Holdings? Leaving(object site)
    {
        return leaving.GetValueOrDefault(site);
    }

    public Holdings? Failure(object site)
    {
        return failing.GetValueOrDefault(site);
    }

    internal void Leave(object site, Holdings state)
    {
        Include(leaving, site, state);
    }

    internal void Fail(object site, Holdings after, Holdings? gated)
    {
        var state = after.Remove(site);
        if(gated is not null)
        {
            foreach(var (owner, before) in gated)
            {
                state = state.SetItem(owner, state.GetValueOrDefault(owner) | before);
            }
        }

        Include(failing, site, state);
    }

    private static void Include(Dictionary<object, Holdings> exits, object site, Holdings state)
    {
        if(exits.TryGetValue(site, out var existing))
        {
            foreach(var (owner, holding) in existing)
            {
                state = state.SetItem(owner, holding | state.GetValueOrDefault(owner, Holding.Unowned));
            }

            foreach(var owner in state.Keys.Where(owner => !existing.ContainsKey(owner)))
            {
                state = state.SetItem(owner, state[owner] | Holding.Unowned);
            }
        }

        exits[site] = state;
    }
}

internal sealed partial class LifetimePlan
{
    public LifetimeExits? Exits { get; init; }

    public bool CanFail(FlowGraphs flowGraphs, Expression site)
    {
        return Exits?.Failure(site) is not null || LocalLifetimes.MayThrow(flowGraphs, site);
    }
}