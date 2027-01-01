using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal enum TaskHomeKind
{
    Now,
    Holder,
    Block,
    Escapes,
}

internal sealed record TaskHome(TaskHomeKind Kind, object? At, LocalVariable? Holder = null);

internal sealed record TaskSplit(TupleDeconstructionStatement Statement, int Index);

/// <summary>
/// Where a task that an expression yields is held until it completes (ownership-v3 Requirement 12.2). The climb passes
/// only through parents that forward the same task. A sync context settles a producer it does not suppress; a test or a
/// switch that only lends the task leaves it with the local it tests; a discarded task is awaited at the end of its block
/// where tasks are not awaited at once; and anywhere else it escapes the body's view. <see cref="TaskHome.At"/> is the
/// await or the settled producer, the node that stores, tests or takes the task, or the block whose exit awaits it.
/// </summary>
internal static class TaskHomes
{
    public static TaskHome Of(Expression task, IReadOnlyDictionary<object, object> parents)
    {
        var use = TaskUse.Of(task, parents.GetValueOrDefault);
        var suppressed = false;
        while(use.ForwardsTask && use.Next is { } next)
        {
            suppressed |= use.Role == TaskRole.Suppress;
            use = next;
        }

        if(use.Site is null)
        {
            return new TaskHome(TaskHomeKind.Escapes, null);
        }

        if(use.Role == TaskRole.Await)
        {
            return new TaskHome(TaskHomeKind.Now, use.Site);
        }

        if(!suppressed && task is InvocationExpression { InAsyncContext: false })
        {
            return new TaskHome(TaskHomeKind.Now, task);
        }

        return use switch
        {
            { Role: TaskRole.Pattern or TaskRole.Split } => new TaskHome(TaskHomeKind.Holder, use.Site, use.Local),
            { Role: TaskRole.Declaration or TaskRole.LocalWrite, SuppliesValue: true, Local: { IsRef: false } local } when TaskResult.Awaits(local.Type)
                => new TaskHome(TaskHomeKind.Holder, use.Site, local),
            { Role: TaskRole.Discard, Site: Block block } => new TaskHome(TaskHomeKind.Block, block),
            _ => new TaskHome(TaskHomeKind.Escapes, use.Parent),
        };
    }

    public static bool IsLinear(IMistType holder)
    {
        return OwnedTypes.DisciplineOf(holder) == SubstructuralDiscipline.Linear;
    }
}