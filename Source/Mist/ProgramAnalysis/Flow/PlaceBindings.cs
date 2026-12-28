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
            foreach(var root in context.Bodies.Where(body => BodyWalker.DescendantsAndSelf(body.Root).OfType<AssignmentExpression>().Any(a => Exchanges.TakeOf(a) is not null)))
            {
                var graph = context.GraphOf(root);
                new PlaceBindings(new FlowContent(context.Model.Clones, graph)).Collect(graph, found);
            }
        }

        return found;
    }

    private void Collect(FlowGraph graph, HashSet<AssignmentExpression> found)
    {
        var solution = FlowSolution<Bindings>.Solve(graph, this, Bindings.Empty);
        solution.Replay((bindings, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } && Exchanges.TakeOf(assignment) is { } take
                && PlaceIdentity.SameLocation(assignment.Target, take.Slot, bindings))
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
        if(step is not ({ Kind: FlowStepKind.Declare, Variable.IsRef: true } or { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement }))
        {
            return state;
        }

        foreach(var write in step.Content(content).Writes)
        {
            if(write is { Kind: WriteKind.RefBind or WriteKind.RefRebind, Destination.Root.Binding: { } local, Referent: { } source })
            {
                var target = PlaceIdentity.Resolve(source.Source, state);
                return target.FixedAddress ? state.SetItem(local, target.Site!) : state.Remove(local);
            }
        }

        return state;
    }
}