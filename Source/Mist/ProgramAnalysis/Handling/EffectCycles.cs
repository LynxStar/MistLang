using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Handling;

// Entering a cycle through a different member changes which calls return to an active proof. Only those calls use the unknown effects.
internal sealed class EffectCycles
{
    private readonly Dictionary<object, List<object>> calls = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<object>> callers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, ImmutableHashSet<object>> components = new(ReferenceEqualityComparer.Instance);

    public ImmutableHashSet<object> Component(object member)
    {
        return components.GetValueOrDefault(member, []);
    }

    public void Register(object caller, object callee, Action<object> changed)
    {
        if(!callers.TryGetValue(callee, out var incoming))
        {
            callers[callee] = incoming = new HashSet<object>(ReferenceEqualityComparer.Instance);
        }

        if(!incoming.Add(caller))
        {
            return;
        }

        if(!calls.TryGetValue(caller, out var outgoing))
        {
            calls[caller] = outgoing = [];
        }

        outgoing.Add(callee);
        var reached = Reach(callee, calls);
        if(!reached.Contains(caller))
        {
            return;
        }

        var component = reached.Intersect(Reach(caller, callers));
        foreach(var member in component)
        {
            components[member] = component;
            changed(member);
        }
    }

    public HashSet<(object Caller, object Callee)> BackEdges(object entry)
    {
        var component = Component(entry);
        var back = new HashSet<(object, object)>();
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var done = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(object Member, int Index)>([(entry, 0)]);

        while(pending.TryPop(out var step))
        {
            var (member, index) = step;
            _ = active.Add(member);
            var next = calls[member];

            if(index == next.Count)
            {
                _ = active.Remove(member);
                _ = done.Add(member);
                continue;
            }

            pending.Push((member, index + 1));
            var callee = next[index];
            if(active.Contains(callee))
            {
                _ = back.Add((member, callee));
            }
            else if(component.Contains(callee) && !done.Contains(callee))
            {
                pending.Push((callee, 0));
            }
        }

        return back;
    }

    private static ImmutableHashSet<object> Reach<T>(object start, Dictionary<object, T> edges) where T : IEnumerable<object>
    {
        var found = ImmutableHashSet.CreateBuilder<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>([start]);

        while(pending.TryPop(out var member))
        {
            if(found.Add(member) && edges.TryGetValue(member, out var next))
            {
                foreach(var other in next)
                {
                    pending.Push(other);
                }
            }
        }

        return found.ToImmutable();
    }
}