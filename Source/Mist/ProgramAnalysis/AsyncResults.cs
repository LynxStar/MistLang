using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 12.1: a <c>Task</c> may be awaited many times, so an async member, local function, lambda or
/// block whose task would answer an owned value is refused. A <c>ValueTask</c> is not: its result is reachable only by
/// consuming the linear task.
/// </summary>
internal static class AsyncResults
{
    public static bool Refuses(Expression closure, CloneDerivation clones)
    {
        return closure switch
        {
            LambdaExpression { IsAsync: true, Type: IFunctionType function } => RefusesTask(function.ReturnType, clones),
            AsyncBlockExpression block => RefusesTask(block.Type, clones),
            _ => false,
        };
    }

    public static bool Refuses(DeclarationSite site, CloneDerivation clones)
    {
        return site is { Kind: SiteKind.Return or SiteKind.LocalFunctionResult, IsAsync: true } && OwnedTypes.IsOwnedValue(site.Type, clones);
    }

    public static bool RefusesTask(IMistType task, CloneDerivation clones)
    {
        return TaskResult.IsTask(task) && !TaskResult.IsValueTask(task) && TaskResult.Of(task) is { } result && OwnedTypes.IsOwnedValue(result, clones);
    }
}