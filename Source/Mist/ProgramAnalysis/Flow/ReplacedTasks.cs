using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal enum HeldTask
{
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
        var owed = new Dictionary<AssignmentExpression, HeldTask>(ReferenceEqualityComparer.Instance);
        if(declaration is not { Local: { IsRef: false } local, Initializer: not null } || !TaskResult.Awaits(local.Type)
            || (release is LifetimeRelease.None && HoldsValueTask(local.Type)))
        {
            return owed;
        }

        var scope = new Block(new BlockNode()) { Statements = [declaration, .. later] };
        var nodes = BodyWalker.DescendantsAndSelf(scope).ToList();
        if(!nodes.Exists(node => Replaces(node, local)))
        {
            return owed;
        }

        var captured = nodes.Exists(node => node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression
            && BodyWalker.DescendantsAndSelf(node).Any(inner => Names(inner, local)));
        var nested = nodes.Exists(node => HandsOn(node, local)) ? HeldTask.HandedOn : HeldTask.Read;
        var lattice = new ReplacedTasks(local);
        solve(FlowGraphBuilder.Build(scope), captured ? HeldTask.Read : HeldTask.Unread);

        return owed.Where(entry => entry.Value is not HeldTask.HandedOn).ToDictionary(ReferenceEqualityComparer.Instance);

        void solve(FlowGraph graph, HeldTask entry)
        {
            FlowSolution<HeldTask>.Solve(graph, lattice, entry).Replay((state, step) =>
            {
                if(step.Kind is FlowStepKind.Evaluate && Replaces(step.Node, local))
                {
                    var assignment = (AssignmentExpression)step.Node;
                    var held = captured ? lattice.Join(state, HeldTask.Read) : state;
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
            : Names(step.Node, local) || Exchanges.Written(step.Node).Any(written => Names(written, local)) ? Join(state, HeldTask.Read)
            : state;
    }

    private static bool HandsOn(object node, LocalVariable local)
    {
        return node is not ReturnStatement && PurityJudge.Moves(node, moved => Names(moved, local));
    }

    private static bool HoldsValueTask(IMistType type)
    {
        return TaskResult.IsValueTask(type) || (UnionMembers.Of(type) is { } members && members.Any(HoldsValueTask));
    }

    private static bool Replaces(object node, LocalVariable local)
    {
        return node is AssignmentExpression { IsCoalescing: false } assignment && Names(assignment.Target, local);
    }

    private static bool Names(object node, LocalVariable local)
    {
        return node is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local);
    }
}