using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    private readonly Dictionary<object, FlowGraph> nestedBodies = new(ReferenceEqualityComparer.Instance);

    public FlowGraph? Nested(object site)
    {
        return nestedBodies.GetValueOrDefault(site);
    }

    private static FlowActivation? Activation(object site, StepContent step)
    {
        return site switch
        {
            FunctionReferenceExpression when step.Runs is [{ Kind: RunKind.Deferred } run] =>
                new(ActivationKind.Function, null)
                {
                    Capture = run.Receiver,
                    Creation = [.. run.Order.Where(action => action.Phase is CallPhase.Receiver or CallPhase.Capture)],
                    Invocation = run with { Order = [.. run.Order.Where(action => action.Phase is not (CallPhase.Receiver or CallPhase.Capture))] },
                },
            LambdaExpression lambda => new(ActivationKind.Function, (object?)lambda.Body ?? lambda.Result),
            LocalFunctionStatement local => new(ActivationKind.Function, local.Body),
            AsyncBlockExpression block => new(ActivationKind.Start, block.Body),
            AsyncExpression task => new(task.IsLift ? ActivationKind.Start : ActivationKind.ExistingTask, task.Operand),
            _ => null,
        };
    }
}