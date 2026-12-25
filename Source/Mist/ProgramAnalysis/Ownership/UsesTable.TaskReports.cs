using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static RowRefusal EscapingTask(object at, Lending lender, string action)
    {
        var task = at switch
        {
            Expression value when Operands.Unwrapped(value) is LocalReferenceExpression { Local: var local } => $"task '{local.Name}'",
            LambdaExpression or LocalFunctionStatement => "a task it captures",
            _ => "this task",
        };

        return new RowRefusal(RowReason.PendingTaskEscapes, at, lender, Escape: new TaskEscape(action, task));
    }

    private static string EscapingThrough(Expression source, BodyView view)
    {
        object value = source;

        for(var taker = view.Taker(value); ; taker = view.Taker(value))
        {
            switch(taker)
            {
                case AsyncExpression or ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null }
                    or AsExpression or CoalesceExpression:
                case SwitchExpression when value is SwitchArm:
                case SwitchArm arm when ReferenceEquals(arm.Result, value):
                    value = taker;
                    break;
                case FunctionReferenceExpression or MethodGroupExpression:
                    return "capture";
                case ReturnStatement:
                case null when view.Returns is not null:
                    return "return";
                case null when view.Body is not null && !ReferenceEquals(view.Body, value):
                    return "pass";
                case LocalDeclarationStatement { Local.IsRef: true }:
                    return "alias";
                case AssignmentExpression assignment when ReferenceEquals(assignment.Target, value):
                case CompoundAssignmentExpression compound when ReferenceEquals(compound.Target, value):
                    return "assign";
                case SwapExpression:
                case ReplaceExpression replace when ReferenceEquals(replace.Slot, value):
                    return "exchange";
                case InvocationExpression invocation when !ReferenceEquals(invocation.Receiver, value):
                case NewExpression or ImplicitConversionExpression or CastExpression:
                case BinaryExpression { Operator: not null } or UnaryExpression { Operator: not null }:
                case ObjectInitializerAssignment { Add: not null }:
                case IndexExpression index when ReferenceEquals(index.Index, value):
                    return "pass";
                case MemberAccessExpression or ExtensionPropertyAccessExpression or IndexExpression or InvocationExpression:
                    return "use";
                default:
                    return "store";
            }
        }
    }
}