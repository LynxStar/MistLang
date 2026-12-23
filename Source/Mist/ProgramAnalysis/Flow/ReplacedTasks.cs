using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal enum HeldTask
{
    Nothing,
    Unread,
    Read,
    HandedOn,
}

/// <summary>
/// The assignments that put another task in a task local, each with what may have become of the task it replaces. The
/// local's scope owes a replaced task its completion too (structured-concurrency 7.2), with two limits. A task something may
/// have read is owed only while it runs, because its reader saw its fault. A task that may have been handed on is not owed,
/// as a local whose task is handed on is not released at its scope's end.
/// </summary>
internal sealed class ReplacedTasks : IFlowLattice<HeldTask>
{
    private readonly LocalVariable local;

    private ReplacedTasks(LocalVariable local)
    {
        this.local = local;
    }

    public static IReadOnlyDictionary<AssignmentExpression, HeldTask> Owed(
        LocalDeclarationStatement declaration, IEnumerable<Statement> later, LifetimeRelease release)
    {
        return Owed(declaration.Local, declaration, later, release, declaration.Initializer is null ? HeldTask.Nothing : HeldTask.Unread);
    }

    public static IReadOnlyDictionary<AssignmentExpression, HeldTask> Owed(
        LocalVariable local, Statement declaration, IEnumerable<Statement> later, LifetimeRelease release, HeldTask first)
    {
        var owed = new Dictionary<AssignmentExpression, HeldTask>(ReferenceEqualityComparer.Instance);
        if(local.IsRef || !TaskResult.Awaits(local.Type) || (release is LifetimeRelease.None && TaskHolders.HoldsValueTask(local.Type)))
        {
            return owed;
        }

        var scope = new Block(new BlockNode()) { Statements = [declaration, .. later] };
        var nodes = BodyWalker.DescendantsAndSelf(scope).ToList();
        if(!nodes.Exists(node => Replaces(node, local)))
        {
            return owed;
        }

        var inside = nodes.Where(node => node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression).SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        var captured = inside.Exists(node => TaskHolders.Names(node, local));
        first = captured && (first is not HeldTask.Nothing || inside.Exists(node => Replaces(node, local))) ? HeldTask.Read : first;
        var nested = nodes.Exists(node => HandsOn(node, local)) ? HeldTask.HandedOn : HeldTask.Read;
        var lattice = new ReplacedTasks(local);
        solve(FlowGraphBuilder.Build(scope), first);

        return owed.Where(entry => entry.Value is not (HeldTask.Nothing or HeldTask.HandedOn)).ToDictionary(ReferenceEqualityComparer.Instance);

        void solve(FlowGraph graph, HeldTask entry)
        {
            FlowSolution<HeldTask>.Solve(graph, lattice, entry).Replay((state, step) =>
            {
                if(step.Kind is FlowStepKind.Evaluate && Replaces(step.Node, local))
                {
                    var assignment = (AssignmentExpression)step.Node;
                    var held = captured && state is not HeldTask.Nothing ? lattice.Join(state, HeldTask.Read) : state;
                    owed[assignment] = owed.TryGetValue(assignment, out var other) ? lattice.Join(other, held) : held;
                }
            });

            foreach(var inner in graph.Nested.Values)
            {
                solve(inner, nested);
            }
        }
    }

    public HeldTask Join(HeldTask left, HeldTask right)
    {
        return left > right ? left : right;
    }

    public bool Same(HeldTask left, HeldTask right)
    {
        return left == right;
    }

    public HeldTask Transfer(HeldTask state, FlowStep step)
    {
        return step.Kind is not FlowStepKind.Evaluate ? state
            : Replaces(step.Node, local) ? HeldTask.Unread
            : HandsOn(step.Node, local) ? HeldTask.HandedOn
            : TaskHolders.Names(step.Node, local) || Exchanges.Written(step.Node).Any(written => TaskHolders.Names(written, local)) ? Join(state, HeldTask.Read)
            : state;
    }

    private static bool HandsOn(object node, LocalVariable local)
    {
        return node is not ReturnStatement && PurityJudge.Moves(node, moved => TaskHolders.Names(moved, local));
    }

    private static bool Replaces(object node, LocalVariable local)
    {
        return node is AssignmentExpression { IsCoalescing: false } assignment && TaskHolders.Names(assignment.Target, local);
    }
}