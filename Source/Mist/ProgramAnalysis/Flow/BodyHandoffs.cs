using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class BodyHandoffs
{
    private readonly ILookup<object, ValueHandoff> transfers;
    private readonly ILookup<object, Expression> loans;

    public BodyHandoffs(FlowGraphs graphs, object root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).Distinct(ReferenceEqualityComparer.Instance).ToList();
        var ordered = nodes.SelectMany(node => graphs.HandoffsOf(node).Ordered()).ToList();
        transfers = ordered.Where(item => !item.IsLoan).ToLookup(item => item.Site, ReferenceEqualityComparer.Instance);
        var arguments = ordered.Where(item => item.IsLoan).SelectMany(item => item.Lent(graphs).Select(value => (item.Site, Value: value)));
        var receivers = nodes.SelectMany(node => LentValues.HeldReceiversAt(graphs, node, root).Select(value => (Site: node, Value: value)));
        loans = arguments.Concat(receivers).ToLookup(item => item.Site, item => item.Value, ReferenceEqualityComparer.Instance);
    }

    public IEnumerable<ValueHandoff> Transfers => transfers.SelectMany(group => group);

    public IEnumerable<ValueHandoff> At(object site)
    {
        return transfers[site];
    }

    public IEnumerable<Expression> LoansAt(object site)
    {
        return loans[site];
    }

    public IEnumerable<ValueHandoff> Entering(FlowStep step)
    {
        return step.Kind switch
        {
            FlowStepKind.Introduce when step.Node is TupleDeconstructionStatement => At(step.Node).Where(item => ReferenceEquals(item.Recipient, step.Variable)),
            FlowStepKind.Evaluate when step.Node is InvocationExpression => CallEntryOrder(At(step.Node)),
            FlowStepKind.Evaluate or FlowStepKind.Declare => At(step.Node),
            _ => [],
        };
    }

    private static IEnumerable<ValueHandoff> CallEntryOrder(IEnumerable<ValueHandoff> inputs)
    {
        ValueHandoff? receiver = null;
        foreach(var input in inputs)
        {
            if(input.Role == HandoffRole.Argument)
            {
                yield return input;
            }
            else
            {
                receiver = input;
            }
        }

        if(receiver is not null)
        {
            yield return receiver;
        }
    }

    public void LendYieldedLeaves(FlowGraphs graphs, IReadOnlyList<SwitchExpression> choices, LifetimePlan plan)
    {
        var yielding = choices.Select(choice => (Choice: choice, Leaves: PatternBindings.YieldedLeaves(graphs, choice)))
            .Where(found => found.Leaves.Count > 0).ToList();
        if(yielding.Count == 0)
        {
            return;
        }

        var held = loans.SelectMany(group => group).Concat(choices.SelectMany(plan.HeldLeaves)).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach(var (choice, leaves) in yielding.Where(found => found.Leaves.All(held.Contains)))
        {
            plan.LendLeaves(choice, leaves);
        }
    }
}