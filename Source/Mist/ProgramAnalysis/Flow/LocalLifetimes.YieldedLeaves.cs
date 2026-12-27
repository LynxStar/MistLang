using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class LocalLifetimes
{
    private static void LendYieldedLeaves(FlowGraphs flowGraphs, object root, LifetimePlan plan)
    {
        var choices = BodyWalker.DescendantsAndSelf(root).OfType<SwitchExpression>().ToList();
        var yielding = choices.Select(choice => (Choice: choice, Leaves: PatternBindings.YieldedLeaves(flowGraphs, choice))).Where(found => found.Leaves.Count > 0).ToList();
        if(yielding.Count == 0)
        {
            return;
        }

        var held = BodyWalker.DescendantsAndSelf(root).SelectMany(node => LentValues.Of(flowGraphs, node)).Select(lent => lent.Value)
            .Concat(BodyWalker.DescendantsAndSelf(root).SelectMany(node => LentValues.HeldReceiversAt(flowGraphs, node, root)))
            .Concat(choices.SelectMany(plan.HeldLeaves)).ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        foreach(var (choice, leaves) in yielding.Where(found => found.Leaves.All(held.Contains)))
        {
            plan.LendLeaves(choice, leaves);
        }
    }
}