using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowGraphBuilder
{
    private FlowBlock ConditionalCall(InvocationExpression call, MemberAccessExpression access, FlowBlock current)
    {
        current = Expression(access.Receiver, current);
        var (present, absent) = Assumed(access.Receiver, Split(current), FlowStepKind.AssumePresence);
        present.Steps.Add(Evaluate(access));
        foreach(var argument in call.Arguments)
        {
            present = Expression(argument, present);
        }

        present.Steps.Add(Evaluate(call));
        return Join(present, absent);
    }

    private static (FlowBlock, FlowBlock) Assumed(Expression condition, (FlowBlock WhenTrue, FlowBlock WhenFalse) exits, FlowStepKind kind = FlowStepKind.Assume)
    {
        exits.WhenTrue.Steps.Add(new FlowStep(kind, condition));
        exits.WhenFalse.Steps.Add(new FlowStep(kind, condition, Holds: false));
        return exits;
    }
}