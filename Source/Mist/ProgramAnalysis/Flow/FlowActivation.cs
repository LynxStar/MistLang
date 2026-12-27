using System.Collections.Immutable;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal enum ActivationKind
{
    Function,
    Start,
    ExistingTask,
}

internal sealed record FlowActivation(ActivationKind Kind, object? Body, FlowGraph? Nested = null)
{
    public RunReceiver Capture { get; init; }

    public ImmutableArray<InputAction> Creation { get; init; } = [];

    public MemberRun? Invocation { get; init; }
}

internal sealed partial class FlowContent
{
    private readonly Dictionary<object, FlowGraph> nestedBodies = new(ReferenceEqualityComparer.Instance);

    private FlowActivation? Activation(object site, StepContent step)
    {
        var nested = nestedBodies.GetValueOrDefault(site);
        return site switch
        {
            FunctionReferenceExpression when step.Runs is [{ Kind: RunKind.Deferred } run] =>
                new(ActivationKind.Function, null)
                {
                    Capture = run.Receiver,
                    Creation = [.. run.Order.Where(action => action.Phase is CallPhase.Receiver or CallPhase.Capture)],
                    Invocation = run with { Order = [.. run.Order.Where(action => action.Phase is not (CallPhase.Receiver or CallPhase.Capture))] },
                },
            LambdaExpression lambda => new(ActivationKind.Function, (object?)lambda.Body ?? lambda.Result, nested),
            LocalFunctionStatement local => new(ActivationKind.Function, local.Body, nested),
            AsyncBlockExpression block => new(ActivationKind.Start, block.Body, nested),
            AsyncExpression task => new(task.IsLift ? ActivationKind.Start : ActivationKind.ExistingTask, task.Operand),
            _ => null,
        };
    }
}