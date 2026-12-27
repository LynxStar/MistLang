using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class ActivationPlan(FlowActivation activation)
{
    public bool Starts => activation.Kind == ActivationKind.Start;
    public Block? Block => activation.Body as Block;
    public Expression? Result => activation.Body as Expression;
    public Expression? Receiver => activation.Creation.Any(action => action.Phase == CallPhase.Receiver)
        ? activation.Capture.Source as Expression : null;
    public CallPlan Invocation => new(activation.Invocation!);

    public IEnumerable<int> Forwarded => activation.Invocation!.Order.Where(action => action.Phase == CallPhase.Transfer).Select(action => action.Index);
}

internal sealed partial class BodyContent
{
    public ActivationPlan Activation(Expression site)
    {
        return new(content.Of(site).Activation!);
    }
}