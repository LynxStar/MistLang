using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using ConstructionFacts = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, Mist.ProgramAnalysis.Flow.ConstructionFact>;

namespace Mist.ProgramAnalysis.Flow;

internal enum ConstructionFact
{
    PathDependent,
    Empty,
    Constructed,
}

internal sealed partial class LocalLifetimes
{
    private static void PlanConstruction(object root, FlowGraph graph, LifetimePlan plan)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToArray();
        var assignments = nodes.OfType<AssignmentExpression>().Where(assignment => ReplacementLifetimes.UsesLocationConstruction(assignment.Target)).ToArray();
        if(assignments.Length == 0)
        {
            return;
        }

        var direct = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        foreach(var assignment in assignments.Where(assignment => !assignment.IsCoalescing))
        {
            _ = direct.Add(assignment.Target);
            _ = direct.Add(assignment.Value);
        }

        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>().Where(declaration => !declaration.Local.IsRef))
        {
            if(declaration.Initializer is { } value)
            {
                _ = direct.Add(value);
            }
        }

        // An address use or a capture makes the location's runtime state authoritative.
        var exposed = nodes.OfType<LocalReferenceExpression>().Where(reference => !direct.Contains(reference))
            .Concat(graph.Nested.Keys.SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>())
            .Select(reference => reference.Local)
            .ToHashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var lattice = new ConstructionFlow(exposed);
        solveBody(graph);

        void solveBody(FlowGraph body)
        {
            FlowSolution<ConstructionFacts>.Solve(body, lattice, ConstructionFacts.Empty).Replay((state, step) =>
            {
                if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }
                    && ReplacementLifetimes.UsesLocationConstruction(assignment.Target))
                {
                    plan.RecordConstruction(assignment, ConstructionFlow.Read(state, assignment.Target));
                }
            });

            foreach(var nested in body.Nested.Values)
            {
                solveBody(nested);
            }
        }
    }

    private sealed class ConstructionFlow(HashSet<LocalVariable> exposed) : IFlowLattice<ConstructionFacts>
    {
        public ConstructionFacts Join(ConstructionFacts left, ConstructionFacts right)
        {
            return left.RemoveRange(left.Keys.Where(local => left[local] != right.GetValueOrDefault(local)));
        }

        public bool Same(ConstructionFacts left, ConstructionFacts right)
        {
            return left.Count == right.Count && left.All(pair => right.GetValueOrDefault(pair.Key) == pair.Value);
        }

        public ConstructionFacts Transfer(ConstructionFacts state, FlowStep step)
        {
            return step switch
            {
                { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration }
                    => Write(state, declaration.Local, Read(state, declaration.Initializer)),
                { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false, Target: LocalReferenceExpression target } assignment }
                    => Write(state, target.Local, Read(state, assignment.Value)),
                _ => state,
            };
        }

        public static ConstructionFact Read(ConstructionFacts state, Expression? expression)
        {
            return expression switch
            {
                null => ConstructionFact.Empty,
                NewExpression or DefaultExpression => ConstructionFact.Constructed,
                LocalReferenceExpression reference => state.GetValueOrDefault(reference.Local),
                _ => ConstructionFact.PathDependent,
            };
        }

        private ConstructionFacts Write(ConstructionFacts state, LocalVariable local, ConstructionFact fact)
        {
            if(local.IsRef || local.Parameter is not null || exposed.Contains(local) || !ReplacementLifetimes.TracksConstruction(local.Type))
            {
                return state;
            }

            return fact == ConstructionFact.PathDependent ? state.Remove(local) : state.SetItem(local, fact);
        }
    }
}