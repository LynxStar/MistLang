using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class BodyHandoffs
{
    private readonly ILookup<object, ValueHandoff> transfers;
    private readonly ILookup<object, Expression> held;
    private readonly ILookup<object, (Expression Value, Parameter Parameter)> arguments;
    private readonly ILookup<object, Expression> receivers;

    public BodyHandoffs(FlowGraphs graphs, object root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).Distinct(ReferenceEqualityComparer.Instance).ToList();
        var ordered = nodes.SelectMany(node => graphs.HandoffsOf(node).Ordered()).ToList();
        transfers = ordered.Where(item => !item.IsLoan).ToLookup(item => item.Site, ReferenceEqualityComparer.Instance);
        held = Transfers.SelectMany(item => item.Held(graphs).Select(value => (item.Site, Value: value)))
            .ToLookup(item => item.Site, item => item.Value, ReferenceEqualityComparer.Instance);
        arguments = ordered.Where(item => item.IsLoan).SelectMany(item => item.Lent(graphs).Select(value => (item.Site, Value: value, Parameter: (Parameter)item.Recipient)))
            .ToLookup(item => item.Site, item => (item.Value, item.Parameter), ReferenceEqualityComparer.Instance);
        receivers = nodes.SelectMany(node => LentValues.HeldReceiversAt(graphs, node, root).Select(value => (Site: node, Value: value)))
            .ToLookup(item => item.Site, item => item.Value, ReferenceEqualityComparer.Instance);
    }

    public IEnumerable<Expression> HeldAt(object site)
    {
        return held[site];
    }

    public IEnumerable<(Expression Value, Parameter Parameter)> ArgumentLoansAt(object site)
    {
        return arguments[site];
    }

    public IEnumerable<Expression> ReceiversAt(object site)
    {
        return receivers[site];
    }

    public IEnumerable<ValueHandoff> Transfers => transfers.SelectMany(group => group);

    public IEnumerable<ValueHandoff> At(object site)
    {
        return transfers[site];
    }

    public IEnumerable<Expression> LoansAt(object site)
    {
        return arguments[site].Select(loan => loan.Value).Concat(receivers[site]);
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

        var lent = arguments.SelectMany(group => group.Select(loan => loan.Value)).Concat(receivers.SelectMany(group => group));
        var held = lent.Concat(choices.SelectMany(plan.HeldLeaves)).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach(var (choice, leaves) in yielding.Where(found => found.Leaves.All(held.Contains)))
        {
            plan.LendLeaves(choice, leaves);
        }
    }
}