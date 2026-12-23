using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The locals a condition has assigned on every path it holds on, read from the paths definite assignment judges, so a
/// variable missing here is one its branch writes before reading. Null for a condition that never holds.
/// </summary>
internal sealed class HeldAssignments : IFlowLattice<ImmutableHashSet<LocalVariable>>
{
    private static readonly ImmutableHashSet<LocalVariable> Nothing = ImmutableHashSet.Create<LocalVariable>(ReferenceEqualityComparer.Instance);

    public static ImmutableHashSet<LocalVariable>? Of(Expression condition)
    {
        var held = new Block(new BlockNode());
        ImmutableHashSet<LocalVariable>? assigned = null;
        FlowSolution<ImmutableHashSet<LocalVariable>>.Solve(FlowGraphBuilder.Build(new IfStatement(condition, held, null)), new HeldAssignments(), Nothing).Replay((state, step) =>
        {
            if(ReferenceEquals(step.Node, held))
            {
                assigned = state;
            }
        });

        return assigned;
    }

    public ImmutableHashSet<LocalVariable> Join(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
    {
        return left.Intersect(right);
    }

    public bool Same(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
    {
        return left.SetEquals(right);
    }

    public ImmutableHashSet<LocalVariable> Transfer(ImmutableHashSet<LocalVariable> state, FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Bind, Variable: { } bound } => state.Add(bound),
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false, Target: LocalReferenceExpression { Local: var written } } } => state.Add(written),
            _ => state,
        };
    }
}