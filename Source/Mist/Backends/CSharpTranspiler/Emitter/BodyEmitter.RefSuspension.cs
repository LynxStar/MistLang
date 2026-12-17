using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static RefSuspensionResult? RefReadsResumed(IReadOnlyList<Statement> following, LocalVariable local)
    {
        if(!following.Any(statement => Reads(statement, local)))
        {
            return null;
        }

        var body = new Block(new BlockNode()) { Statements = following };
        var nodes = BodyWalker.DescendantsAndSelf(body, (Statement: (Statement)body, Nested: false),
                (node, state) => (node as Statement ?? state.Statement,
                    state.Nested || node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true }))
            .Where(entry => !entry.State.Nested).ToList();
        var awaits = nodes.Select(entry => EvaluatedAwait(entry.Node, awaitsCleanup))
            .OfType<Expression>().ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        var deferred = DeferredAwaits(nodes.Select(entry => entry.Node));
        var plan = LifetimeLowering.Active;
        var hasAwaitingPatterns = nodes.Any(entry => plan.AwaitsPatternExit(entry.Node));
        if(awaits.Count == 0 && deferred.Count == 0 && !hasAwaitingPatterns)
        {
            return null;
        }

        var graph = FlowGraphBuilder.Build(body);
        var exits = hasAwaitingPatterns ? PatternSuspensions.AwaitingExits(graph, plan) : [];
        var lattice = new RefSuspension(awaits, deferred, local, exits);
        var flow = Solve(graph, lattice);
        RefRebindStatement? crossing = null;
        var resumed = false;
        flow.Replay((state, step) =>
        {
            if(!UsesRef(step, local))
            {
                return;
            }

            foreach(var path in state.Where(path => path.Suspended))
            {
                resumed = true;
                if(path.Rebind is { } rebind && (crossing is null || rebind.Node.Span.Start < crossing.Node.Span.Start))
                {
                    crossing = rebind;
                }
            }
        });
        return resumed ? new RefSuspensionResult(graph, lattice, flow, nodes, crossing) : null;
    }

    private static FlowSolution<ImmutableHashSet<RefPath>> Solve(FlowGraph graph, RefSuspension lattice)
    {
        var pending = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);
        return FlowSolution<ImmutableHashSet<RefPath>>.Solve(graph, lattice, ImmutableHashSet.Create(new RefPath(null, false, pending)));
    }

    private static bool PlanRefReplay(RefSuspensionResult resume, LocalVariable alias, LocalVariable lender)
    {
        var after = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var statements = new Dictionary<object, Statement>(ReferenceEqualityComparer.Instance);
        foreach(var (node, (statement, _)) in resume.Nodes)
        {
            _ = statements.TryAdd(node, statement);
        }

        resume.Flow.Replay((state, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression }
                && IsWholeStatementValue(statements.GetValueOrDefault(expression), expression)
                && resume.Lattice.Awaits.Contains(expression)
                && !DropInsertion.CompletesConditionalTaskImmediately(expression)
                && expression is not (InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } }
                    or MemberAccessExpression { IsConditional: true })
                && state.Any(path => path.Rebind is null))
            {
                // A successful crossing check makes the rebound location dead on each path that suspends here.
                _ = after.Add(expression);
            }
        });

        var before = new HashSet<Statement>(ReferenceEqualityComparer.Instance);
        var rebound = new HashSet<Statement>(ReferenceEqualityComparer.Instance);
        var flow = after.Count > 0 ? Solve(resume.Graph, resume.Lattice with { Replayed = after }) : resume.Flow;
        flow.Replay((state, step) =>
        {
            if(!UsesRef(step, alias) || !statements.TryGetValue(step.Node, out var statement))
            {
                return;
            }

            if(state.Any(path => path is { Rebind: null, Suspended: true }))
            {
                _ = before.Add(statement);
            }

            if(state.Any(path => path.Rebind is not null))
            {
                _ = rebound.Add(statement);
            }
        });

        if(before.Overlaps(rebound))
        {
            return false;
        }

        foreach(var statement in before)
        {
            LocalNames.ReplayRef(statement, alias, lender, after: false);
        }

        foreach(var expression in after)
        {
            LocalNames.ReplayRef(statements[expression], alias, lender, after: true);
        }

        return true;
    }

    private static bool IsWholeStatementValue(Statement? statement, Expression expression)
    {
        return ReferenceEquals(expression, statement switch
        {
            ExpressionStatement evaluated => evaluated.Expression,
            LocalDeclarationStatement declaration => declaration.Initializer,
            TupleDeconstructionStatement tuple => tuple.Initializer,
            _ => null,
        });
    }

    private sealed record RefSuspensionResult(
        FlowGraph Graph, RefSuspension Lattice, FlowSolution<ImmutableHashSet<RefPath>> Flow,
        IReadOnlyList<(object Node, (Statement Statement, bool Nested) State)> Nodes, RefRebindStatement? Rebind);

    private readonly record struct RefPath(RefRebindStatement? Rebind, bool Suspended, ImmutableHashSet<object> Pending)
    {
        public bool Equals(RefPath other)
        {
            return ReferenceEquals(Rebind, other.Rebind) && Suspended == other.Suspended && Pending.SetEquals(other.Pending);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Rebind, Suspended, Pending.Count);
        }
    }

    private sealed record RefSuspension(HashSet<Expression> Awaits, Dictionary<object, object> Deferred, LocalVariable Alias, HashSet<FlowStep> PatternExits)
        : IFlowLattice<ImmutableHashSet<RefPath>>
    {
        public HashSet<Expression>? Replayed { get; init; }

        public ImmutableHashSet<RefPath> Join(ImmutableHashSet<RefPath> left, ImmutableHashSet<RefPath> right)
        {
            return left.Union(right);
        }

        public bool Same(ImmutableHashSet<RefPath> left, ImmutableHashSet<RefPath> right)
        {
            return left.SetEquals(right);
        }

        public ImmutableHashSet<RefPath> Transfer(ImmutableHashSet<RefPath> state, FlowStep step)
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement rebind } && ReferenceEquals(Alias, rebind.Local))
            {
                return Transform(state, path => path with { Rebind = rebind, Suspended = false });
            }

            if(step.Kind == FlowStepKind.Evaluate && step.Node is Expression expression && Awaits.Contains(expression))
            {
                var suspended = Replayed?.Contains(expression) != true;
                return Transform(state, path => path with { Suspended = suspended });
            }

            if(PatternExits.Contains(step))
            {
                return Transform(state, path => path with { Suspended = true });
            }

            if(step.Kind == FlowStepKind.Leave && state.Any(path => path.Pending.Contains(step.Node)))
            {
                return Transform(state, path => path.Pending.Contains(step.Node)
                    ? path with { Suspended = true, Pending = path.Pending.Remove(step.Node) } : path);
            }

            if(step.Kind is FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.End
                && Deferred.TryGetValue(step.Node, out var scope))
            {
                return Transform(state, path => path with { Pending = path.Pending.Add(scope) });
            }

            return state;
        }

        private static ImmutableHashSet<RefPath> Transform(ImmutableHashSet<RefPath> state, Func<RefPath, RefPath> transfer)
        {
            return state.Select(transfer).ToImmutableHashSet();
        }
    }
}