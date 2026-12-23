using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The assignments that put another task in a task local. Its scope owes the replaced one its completion too
/// (structured-concurrency 7.2), except that a task something may have read already had its fault seen by that reader, so
/// <see cref="Unread"/> keeps apart the assignments whose old task nothing can have read. The state is whether the task now
/// held may have been read.
/// </summary>
internal sealed class ReplacedTasks : IFlowLattice<bool>
{
    private readonly LocalVariable local;

    private ReplacedTasks(LocalVariable local)
    {
        this.local = local;
    }

    public static bool Any(LocalDeclarationStatement declaration, IEnumerable<Statement> later, LifetimeRelease release)
    {
        return declaration is { Local: { IsRef: false } local, Initializer: not null } && TaskResult.Awaits(local.Type)
            && (release is not LifetimeRelease.None || !HoldsValueTask(local.Type))
            && later.SelectMany(BodyWalker.DescendantsAndSelf).Any(node => Replaces(node, local));
    }

    public static IReadOnlySet<AssignmentExpression> Unread(LocalDeclarationStatement declaration, IEnumerable<Statement> later)
    {
        var scope = new Block(new BlockNode()) { Statements = [declaration, .. later] };
        var unread = new HashSet<AssignmentExpression>(ReferenceEqualityComparer.Instance);
        if(BodyWalker.DescendantsAndSelf(scope).Any(node => node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression
            && BodyWalker.DescendantsAndSelf(node).Any(inner => Names(inner, declaration.Local))))
        {
            return unread;
        }

        var read = new HashSet<AssignmentExpression>(ReferenceEqualityComparer.Instance);
        FlowSolution<bool>.Solve(FlowGraphBuilder.Build(scope), new ReplacedTasks(declaration.Local), false).Replay((state, step) =>
        {
            if(step.Kind is FlowStepKind.Evaluate && Replaces(step.Node, declaration.Local))
            {
                _ = (state ? read : unread).Add((AssignmentExpression)step.Node);
            }
        });

        unread.ExceptWith(read);
        return unread;
    }

    public bool Join(bool left, bool right)
    {
        return left || right;
    }

    public bool Same(bool left, bool right)
    {
        return left == right;
    }

    public bool Transfer(bool state, FlowStep step)
    {
        return step.Kind is FlowStepKind.Evaluate
            ? !Replaces(step.Node, local) && (state || Names(step.Node, local) || Exchanges.Written(step.Node).Any(written => Names(written, local)))
            : state;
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