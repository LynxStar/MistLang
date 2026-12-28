using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Bindings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, Mist.ProgramModel.Model.Expressions.Expression>;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class PlaceBindings(FlowContent content) : IFlowLattice<Bindings>
{
    public static IReadOnlySet<AssignmentExpression> SelfTakes(AnalysisContext context)
    {
        var found = new HashSet<AssignmentExpression>(ReferenceEqualityComparer.Instance);
        if(context.Nodes.OfType<LocalDeclarationStatement>().Any(local => local.Local.IsRef))
        {
            foreach(var root in context.Bodies.Where(body => BodyWalker.DescendantsAndSelf(body.Root).OfType<AssignmentExpression>().Any(a => SourceWrite.TakeOf(a) is not null)))
            {
                var graph = context.GraphOf(root);
                new PlaceBindings(new FlowContent(context.Model.Clones, graph)).Collect(graph, found);
            }
        }

        return found;
    }

    private void Collect(FlowGraph graph, HashSet<AssignmentExpression> found)
    {
        var solution = FlowSolution<Bindings>.Check(graph, this, Bindings.Empty);
        solution.Replay((bindings, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } && SourceWrite.Of(assignment) is { Target: var target, Peer: { } source }
                && PlaceIdentity.SameLocation(target, source, bindings))
            {
                _ = found.Add(assignment);
            }
        });

        foreach(var nested in graph.Nested.Values)
        {
            Collect(nested, found);
        }
    }

    public Bindings Join(Bindings left, Bindings right)
    {
        return left.RemoveRange(left.Keys.Where(local => !right.TryGetValue(local, out var other) || !PlaceIdentity.SameLocation(left[local], other)));
    }

    public bool Same(Bindings left, Bindings right)
    {
        return left.Count == right.Count && left.All(pair => ReferenceEquals(pair.Value, right.GetValueOrDefault(pair.Key)));
    }

    public Bindings Transfer(Bindings state, FlowStep step)
    {
        if(Binding(content, step) is not { } binding)
        {
            return state;
        }

        var target = PlaceIdentity.Resolve(binding.Source, state);
        return target.FixedAddress ? state.SetItem(binding.Local, target.Site!) : state.Remove(binding.Local);
    }

    private static (LocalVariable Local, Expression Source)? Binding(FlowContent content, FlowStep step)
    {
        if(step is { Kind: FlowStepKind.Declare, Variable.IsRef: true } or { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement })
        {
            foreach(var write in step.Content(content).Writes)
            {
                if(write is { Kind: WriteKind.RefBind or WriteKind.RefRebind, Destination.Root.Binding: { } local, Referent: { } source })
                {
                    return (local, source.Source);
                }
            }
        }

        return null;
    }

    public static bool MayWriteThrough(FlowGraphs graphs, object body, Func<Expression?, bool> names, Func<object, IEnumerable<Expression>> writes)
    {
        var graph = graphs.GraphOf(body);
        var lattice = new Possible(new FlowContent(graphs.Clones, graph), names);
        var solution = FlowSolution<ImmutableHashSet<LocalVariable>>.Solve(graph, lattice, []);
        var written = false;
        solution.Replay((state, step) =>
        {
            if(state.Count > 0 && step.Kind is FlowStepKind.Evaluate or FlowStepKind.Run)
            {
                written |= writes(step.Node).Any(target => SourcePlace.Of(target).Local is { } local && state.Contains(local));
            }
        });
        return written;
    }

    private sealed class Possible(FlowContent content, Func<Expression?, bool> names) : IFlowLattice<ImmutableHashSet<LocalVariable>>
    {
        public ImmutableHashSet<LocalVariable> Join(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
        {
            return left.Union(right);
        }

        public bool Same(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
        {
            return left.SetEquals(right);
        }

        public ImmutableHashSet<LocalVariable> Transfer(ImmutableHashSet<LocalVariable> state, FlowStep step)
        {
            if(Binding(content, step) is not { } binding)
            {
                return state;
            }

            return names(binding.Source) || (SourcePlace.Of(binding.Source).Local is { } alias && state.Contains(alias))
                ? state.Add(binding.Local) : state.Remove(binding.Local);
        }
    }
}
