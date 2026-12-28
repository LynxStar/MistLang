using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class NestedCalls
{
    private readonly Dictionary<object, FlowGraph> bodies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, LocalFunctionStatement> functions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FlowGraph, Sites> sites = [];

    public NestedCalls(FlowGraph root, NestedBodies nested)
    {
        Source = nested;
        Index(root);
        _ = Describe(root);
    }

    public NestedBodies Source { get; }

    public FlowGraph this[object node] => bodies[node];

    public IReadOnlySet<LocalVariable> NarrowedIn(FlowGraph graph)
    {
        return sites[graph].Narrowed;
    }

    public IReadOnlyDictionary<object, object> ReferencesIn(FlowGraph graph)
    {
        return sites[graph].References;
    }

    public object? DeclarationAt(object site)
    {
        if(site is Expression && bodies.ContainsKey(site))
        {
            return site;
        }

        var use = Source.At(site);
        return use.Reference is null && (use.Selected ?? use.HandedOn) is { } target ? functions.GetValueOrDefault(target) : null;
    }

    public object? LaunchAt(FlowGraph graph, object site)
    {
        var launch = sites[graph].Launches.GetValueOrDefault(site);
        return launch is not null && sites[graph].Descendants.Contains(launch) ? launch : null;
    }

    public IEnumerable<object> LaunchedBy(FlowGraph scope, object launch)
    {
        var descendants = sites[scope].Descendants;
        return Follow([launch], graph => sites[graph].Reachable.Where(descendants.Contains));
    }

    public IEnumerable<object> Follow(IEnumerable<object> starts, Func<FlowGraph, IEnumerable<object>> next)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<IEnumerable<object>>();
        pending.Push(starts);
        while(pending.TryPop(out var candidates))
        {
            foreach(var node in candidates.Where(seen.Add))
            {
                yield return node;
                pending.Push(next(bodies[node]));
            }
        }
    }

    private void Index(FlowGraph graph)
    {
        foreach(var (closure, body) in graph.Nested)
        {
            bodies[closure] = body;
            if(closure is LocalFunctionStatement function)
            {
                functions[function.Function] = function;
            }

            Index(body);
        }
    }

    private Sites Describe(FlowGraph graph)
    {
        var found = new Sites();
        sites[graph] = found;
        var reachable = bodies.Count == 0 ? [] : graph.ReachableBlocks().ToHashSet();
        foreach(var block in graph.Blocks)
        {
            foreach(var step in block.Steps)
            {
                var node = step.Node;
                if(node is LocalReferenceExpression { IsNarrowed: true } read)
                {
                    _ = found.Narrowed.Add(read.Local);
                }

                if(bodies.Count == 0 || step.Kind != FlowStepKind.Evaluate)
                {
                    continue;
                }

                var use = Source.At(node);
                if(bodies.ContainsKey(node))
                {
                    found.References[node] = node;
                }
                else if(use.Reference is { } named && functions.TryGetValue(named, out var reference))
                {
                    found.References[node] = reference;
                }

                object? launch = null;
                if(node is Expression && graph.Nested.ContainsKey(node))
                {
                    launch = node;
                }
                else if(use.Entered is { } method)
                {
                    launch = functions.GetValueOrDefault(method);
                }

                if(launch is not null)
                {
                    found.Launches[node] = launch;
                    if(reachable.Contains(block))
                    {
                        found.Reachable.Add(launch);
                    }
                }
            }
        }

        foreach(var (node, child) in graph.Nested)
        {
            var below = Describe(child);
            _ = found.Descendants.Add(node);
            found.Descendants.UnionWith(below.Descendants);
            found.Narrowed.UnionWith(below.Narrowed);
        }

        return found;
    }

    private sealed class Sites
    {
        public HashSet<object> Descendants { get; } = new(ReferenceEqualityComparer.Instance);
        public HashSet<LocalVariable> Narrowed { get; } = new(ReferenceEqualityComparer.Instance);
        public Dictionary<object, object> References { get; } = new(ReferenceEqualityComparer.Instance);
        public Dictionary<object, object> Launches { get; } = new(ReferenceEqualityComparer.Instance);
        public List<object> Reachable { get; } = [];
    }
}