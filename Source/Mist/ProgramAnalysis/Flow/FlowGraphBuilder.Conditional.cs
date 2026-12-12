using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowGraphBuilder
{
    private FlowBlock ConditionalCall(InvocationExpression call, MemberAccessExpression access, FlowBlock current)
    {
        var (present, absent) = ConditionalReceiver(access, current);
        present.Steps.Add(Evaluate(access));
        foreach(var argument in call.Arguments)
        {
            present = Expression(argument, present);
        }

        present.Steps.Add(Evaluate(call));
        return Join(present, absent);
    }

    private FlowBlock Assignment(AssignmentExpression assignment, FlowBlock current)
    {
        if(assignment is { IsCoalescing: false, Target: MemberAccessExpression { IsConditional: true, Type: not ErrorType } access })
        {
            var (receiverPresent, receiverAbsent) = ConditionalReceiver(access, current);
            return Join(Store(assignment, receiverPresent), receiverAbsent);
        }

        current = TargetParts(assignment.Target, current);
        if(!assignment.IsCoalescing)
        {
            return Store(assignment, current);
        }

        current.Steps.Add(Evaluate(assignment.Target));
        current.Steps.Add(Run(assignment));
        var (present, absent) = Assumed(assignment.Target, Split(current), FlowStepKind.AssumePresence);
        return Join(present, Store(assignment, absent));
    }

    private FlowBlock Store(AssignmentExpression assignment, FlowBlock current)
    {
        current = Expression(assignment.Value, current);
        current.Steps.Add(Evaluate(assignment));
        return current;
    }

    private (FlowBlock Present, FlowBlock Absent) ConditionalReceiver(MemberAccessExpression access, FlowBlock current)
    {
        return Assumed(access.Receiver, Split(Expression(access.Receiver, current)), FlowStepKind.AssumePresence);
    }

    private static (FlowBlock, FlowBlock) Assumed(Expression condition, (FlowBlock WhenTrue, FlowBlock WhenFalse) exits, FlowStepKind kind = FlowStepKind.Assume)
    {
        exits.WhenTrue.Steps.Add(new FlowStep(kind, condition));
        exits.WhenFalse.Steps.Add(new FlowStep(kind, condition, Holds: false));
        return exits;
    }
}