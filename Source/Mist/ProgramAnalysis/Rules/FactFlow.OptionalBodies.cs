using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private sealed class OptionalBodies
    {
        private readonly FlowGraph root;
        private readonly BodyHolders holders;
        private readonly LiftedReturns lifted;
        private readonly FieldEffects effects;
        private readonly IReadOnlyList<Parameter> parameters;
        private readonly Dictionary<object, FlowGraph> nested = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Method, LocalFunctionStatement> functions = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<FlowGraph, BodyEffects> reached = [];

        public OptionalBodies(FlowGraph root, BodyHolders holders, LiftedReturns lifted, FieldEffects effects, IReadOnlyList<Parameter> parameters)
        {
            this.root = root;
            this.holders = holders;
            this.lifted = lifted;
            this.effects = effects;
            this.parameters = parameters;
            Index(root);
        }

        public (Dictionary<object, HashSet<Expression>> Clearing, Dictionary<object, HashSet<Expression>> Filling) OptionalWrites(FlowGraphs flowGraphs)
        {
            var clearing = new Dictionary<object, HashSet<Expression>>(ReferenceEqualityComparer.Instance);
            var filling = new Dictionary<object, HashSet<Expression>>(ReferenceEqualityComparer.Instance);
            foreach(var body in ReachableClosures(flowGraphs, root).Select(closure => nested[closure]))
            {
                var effects = Reached(flowGraphs, body);
                foreach(var (node, targets) in effects.ClearingWrites)
                {
                    clearing[node] = targets;
                }

                foreach(var (node, targets) in effects.FillingWrites)
                {
                    filling[node] = targets;
                }
            }

            return (clearing, filling);
        }

        public Dictionary<object, List<object>> ClosureSites(FlowGraphs flowGraphs, FlowGraph graph, Dictionary<object, HashSet<LocalVariable>> captures)
        {
            var sites = new Dictionary<object, List<object>>(ReferenceEqualityComparer.Instance);
            var hasFunctions = captures.Keys.Any(closure => closure is LocalFunctionStatement);
            var targets = new Dictionary<object, List<object>>(ReferenceEqualityComparer.Instance);
            foreach(var node in graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node))
            {
                if(ClosureAt(node) is not { } closure || !graph.Nested.TryGetValue(closure, out var body))
                {
                    continue;
                }

                if(!targets.TryGetValue(closure, out var active))
                {
                    active = captures.ContainsKey(closure) ? [closure] : [];
                    if(hasFunctions)
                    {
                        // An enclosing capture can become callable as soon as a closure that references it becomes reachable.
                        active.AddRange(ReachableClosures(flowGraphs, body).OfType<LocalFunctionStatement>()
                            .Where(function => !ReferenceEquals(function, closure) && captures.ContainsKey(function)));
                    }

                    targets.Add(closure, active);
                }

                if(active.Count != 0)
                {
                    sites[node] = active;
                }
            }

            return sites;
        }

        private void Index(FlowGraph graph)
        {
            foreach(var (closure, body) in graph.Nested)
            {
                nested.Add(closure, body);
                if(closure is LocalFunctionStatement function)
                {
                    functions.Add(function.Function, function);
                }

                Index(body);
            }
        }

        private object? ClosureAt(object node)
        {
            return node is MethodReferenceExpression reference
                ? functions.GetValueOrDefault(reference.Method.SourceDeclaration ?? reference.Method)
                : nested.ContainsKey(node) ? node : null;
        }

        private IEnumerable<object> ReachableClosures(FlowGraphs flowGraphs, FlowGraph graph)
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var pending = new Stack<FlowGraph>();
            pending.Push(graph);
            while(pending.TryPop(out var body))
            {
                foreach(var closure in Reached(flowGraphs, body).Closures.Where(seen.Add))
                {
                    yield return closure;
                    pending.Push(nested[closure]);
                }
            }
        }

        private BodyEffects Reached(FlowGraphs flowGraphs, FlowGraph graph)
        {
            if(reached.TryGetValue(graph, out var found))
            {
                return found;
            }

            var closures = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var clearing = new Dictionary<object, HashSet<Expression>>(ReferenceEqualityComparer.Instance);
            var filling = new Dictionary<object, HashSet<Expression>>(ReferenceEqualityComparer.Instance);
            new FactFlow(flowGraphs, holders, lifted, effects, graph).Solve(graph, Nothing, ReferenceEquals(graph, root) ? parameters : []).Replay((state, step) =>
            {
                if(state.Bag.Unreachable || (step.Kind is not (FlowStepKind.Evaluate or FlowStepKind.Declare)
                    && step is not { Kind: FlowStepKind.Run, Node: NewExpression }))
                {
                    return;
                }

                if(step.Kind == FlowStepKind.Evaluate && ClosureAt(step.Node) is { } closure)
                {
                    _ = closures.Add(closure);
                }

                foreach(var (target, value) in WriteEffects.Captured(step.Node, flowGraphs.Compounds))
                {
                    var mayClear = value is null || MayBeVoid(value, state);
                    if(step.Node is CompoundAssignmentExpression compound && UsesLiftedUpdate(compound))
                    {
                        if(!MayBeVoid(SourceWrite.Of(compound).Operand, state))
                        {
                            continue;
                        }

                        mayClear = true;
                    }

                    var writes = mayClear ? clearing : filling;
                    if(!writes.TryGetValue(step.Node, out var targets))
                    {
                        writes.Add(step.Node, targets = new HashSet<Expression>(ReferenceEqualityComparer.Instance));
                    }

                    _ = targets.Add(target);
                }
            });

            var summary = new BodyEffects(closures, clearing, filling);
            reached.Add(graph, summary);
            return summary;
        }

        private sealed record BodyEffects(HashSet<object> Closures, Dictionary<object, HashSet<Expression>> ClearingWrites,
            Dictionary<object, HashSet<Expression>> FillingWrites);
    }
}