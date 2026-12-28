using Mist.Generated;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal enum HeldTask
{
    Nothing,
    Unread,
    Read,
    Watched,
    HandedOn,
}

/// <summary>
/// The assignments that put another task in a task local, each with what may have become of the task it replaces. The
/// local's scope owes a replaced task its completion too (structured-concurrency 7.2), with two limits. A task something may
/// have read is owed only while it runs, because its reader saw its fault. A task that may have been handed on is not owed,
/// as a local whose task is handed on is not released at its scope's end. A task passed to a call that may still run is
/// watched: it is owed its completion, and its fault is that call's to see.
/// </summary>
internal sealed class ReplacedTasks : IFlowLattice<HeldTask>
{
    private readonly FlowGraphs flowGraphs;
    private readonly object holder;
    private readonly HashSet<object> watched;

    private ReplacedTasks(FlowGraphs flowGraphs, object holder, HashSet<object> watched)
    {
        this.flowGraphs = flowGraphs;
        this.holder = holder;
        this.watched = watched;
    }

    public static IReadOnlyDictionary<Expression, HeldTask> Owed(FlowGraphs flowGraphs,
        LocalDeclarationStatement declaration, IEnumerable<Statement> later, LifetimeRelease release)
    {
        return Owed(flowGraphs, declaration.Local, [declaration, .. later], release, declaration.Initializer is null ? HeldTask.Nothing : HeldTask.Unread);
    }

    public static IReadOnlyDictionary<Expression, HeldTask> Owed(FlowGraphs flowGraphs,
        LocalVariable local, IEnumerable<Statement> statements, LifetimeRelease release, HeldTask first)
    {
        return local.IsRef || (release is LifetimeRelease.None && TaskHolders.HoldsValueTask(local.Type))
            ? new Dictionary<Expression, HeldTask>()
            : Owed(flowGraphs, local, local.Type, statements, first);
    }

    public static IReadOnlyDictionary<Expression, HeldTask> Owed(FlowGraphs flowGraphs, Parameter parameter, Block body)
    {
        return Stores(parameter) ? Owed(flowGraphs, parameter, parameter.Type, body.Statements, HeldTask.Nothing) : new Dictionary<Expression, HeldTask>();
    }

    /// <summary>
    /// Whether a call the holder is lent to, or a coalescing assignment to a parameter, may leave a task in it that no
    /// release of the holder awaits.
    /// </summary>
    public static bool OwesLast(object holder, IMistType type, IEnumerable<Statement> statements, LifetimeRelease release)
    {
        if(release is LifetimeRelease.AtExit || !TaskHolders.IsTaskReference(type) || (holder is Parameter parameter && (parameter.Modifier.IsRef || !Stores(parameter))))
        {
            return false;
        }

        var nodes = statements.SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        return nodes.Exists(node => TaskHolders.LentAt(node, holder).Any()
                || (holder is Parameter && SourceWrite.Assignment(node) is { Coalescing: true } assignment && TaskHolders.Names(assignment.Target, holder)))
            && !nodes.OfType<ReturnStatement>().Any(returned => returned.Value is { } value && Operands.Selected(value).Any(leaf => TaskHolders.Names(leaf, holder)));
    }

    public static HeldTask AtEnd(FlowGraphs flowGraphs, object holder, object scope)
    {
        var watched = Watched(flowGraphs, BodyWalker.ScopeNodes(scope), holder);
        if(scope is not Statement statement || !BodyWalker.DescendantsAndSelf(scope).Any(node => Replaces(node, holder)))
        {
            return watched.Count > 0 ? HeldTask.Watched : HeldTask.Read;
        }

        var graph = FlowGraphBuilder.Build(statement as Block ?? new Block(new BlockNode()) { Statements = [statement] });
        var solution = FlowSolution<HeldTask>.Solve(graph, new ReplacedTasks(flowGraphs, holder, watched), HeldTask.Unread);
        return solution.ReachesExit ? solution.AtExit : HeldTask.Read;
    }

    private static HashSet<object> Watched(FlowGraphs flowGraphs, IEnumerable<object> nodes, object holder)
    {
        return PassedTasks.PassedIn(flowGraphs, nodes).Where(passed => passed.Held is HeldTask.Watched && TaskHolders.Names(passed.Argument, holder))
            .Select(passed => Operands.Unwrapped(passed.Argument)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
    }

    private static bool Stores(Parameter parameter)
    {
        return parameter.Modifier is { Direction: ByRefDirection.None or ByRefDirection.Ref, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) }
            && TaskHolders.IsTaskReference(parameter.Type);
    }

    private static Dictionary<Expression, HeldTask> Owed(FlowGraphs flowGraphs, object holder, IMistType type, IEnumerable<Statement> statements, HeldTask first)
    {
        var owed = new Dictionary<Expression, HeldTask>(ReferenceEqualityComparer.Instance);
        if(!TaskResult.Awaits(type))
        {
            return owed;
        }

        var scope = new Block(new BlockNode()) { Statements = [.. statements] };
        var nodes = BodyWalker.DescendantsAndSelf(scope).ToList();
        var lends = TaskHolders.IsTaskReference(type);
        if(!nodes.Exists(node => Replaces(node, holder) || (lends && TaskHolders.LentAt(node, holder).Any())))
        {
            return owed;
        }

        var inside = nodes.Where(node => node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression).SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        var captured = inside.Exists(node => TaskHolders.Names(node, holder));
        first = captured && (first is not HeldTask.Nothing || inside.Exists(node => Replaces(node, holder))) ? HeldTask.Read : first;
        var watched = Watched(flowGraphs, nodes, holder);
        var nested = nodes.Exists(node => HandsOn(flowGraphs, node, holder)) ? HeldTask.HandedOn : watched.Count > 0 ? HeldTask.Watched : HeldTask.Read;
        var lattice = new ReplacedTasks(flowGraphs, holder, watched);
        solve(FlowGraphBuilder.Build(scope), first);

        return owed.Where(entry => entry.Value is not (HeldTask.Nothing or HeldTask.HandedOn)).ToDictionary(ReferenceEqualityComparer.Instance);

        void solve(FlowGraph graph, HeldTask entry)
        {
            FlowSolution<HeldTask>.Solve(graph, lattice, entry).Replay((state, step) =>
            {
                if(step.Kind is not FlowStepKind.Evaluate)
                {
                    return;
                }

                var held = captured && state is not HeldTask.Nothing ? lattice.Join(state, HeldTask.Read) : state;
                foreach(var displacing in Replaces(step.Node, holder) ? [(Expression)step.Node] : lends ? TaskHolders.LentAt(step.Node, holder) : [])
                {
                    owed[displacing] = owed.TryGetValue(displacing, out var other) ? lattice.Join(other, held) : held;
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
        if(step.Kind is not FlowStepKind.Evaluate)
        {
            return state;
        }

        if(Replaces(step.Node, holder))
        {
            return HeldTask.Unread;
        }

        if(TaskHolders.LentAt(step.Node, holder).Any())
        {
            return Join(state, HandsOn(flowGraphs, step.Node, holder) ? HeldTask.HandedOn : HeldTask.Read);
        }

        return state is HeldTask.Nothing ? state
            : HandsOn(flowGraphs, step.Node, holder) ? HeldTask.HandedOn
            : watched.Contains(step.Node) ? Join(state, HeldTask.Watched)
            : TaskHolders.Names(step.Node, holder) || SourceWrite.Exchanged(step.Node).Any(written => TaskHolders.Names(written, holder)) ? Join(state, HeldTask.Read)
            : state;
    }

    private static bool HandsOn(FlowGraphs flowGraphs, object node, object holder)
    {
        return RelevantHandoffs.Direct(node).Any(move => move.Role != HandoffRole.Return && TaskHolders.Names(move.Value, holder) && move.Transfers(flowGraphs));
    }

    private static bool Replaces(object node, object holder)
    {
        return SourceWrite.Assignment(node) is { Coalescing: false } assignment && TaskHolders.Names(assignment.Target, holder);
    }
}