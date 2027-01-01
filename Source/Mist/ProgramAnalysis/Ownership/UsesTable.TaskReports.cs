using Mist.ProgramAnalysis.Content;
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

    private static string EscapingThrough(TaskUse task)
    {
        return task.Escaping switch
        {
            { Role: TaskRole.Capture } => "capture",
            { Role: TaskRole.Return } => "return",
            { Role: TaskRole.Declaration, Local.IsRef: true } => "alias",
            { Role: TaskRole.Exchange } => "exchange",
            { Role: TaskRole.Assign } => "assign",
            { Role: TaskRole.Argument or TaskRole.EntryArgument } => "pass",
            { Role: TaskRole.Receiver or TaskRole.Await } => "use",
            _ => "store",
        };
    }
}