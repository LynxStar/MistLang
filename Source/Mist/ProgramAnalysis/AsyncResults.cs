using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 12.1: a <c>Task</c> may be awaited many times, so an async member, local function, lambda or
/// block whose task would answer an owned value is refused. A <c>ValueTask</c> is not: its result is reachable only by
/// consuming the linear task. A lambda or block is judged only where no written type gave its task, which is where the
/// generic-argument rule would otherwise judge the same task's result.
/// </summary>
internal static class AsyncResults
{
    public static bool Refuses(Method method, CloneDerivation clones)
    {
        return method.Modifiers.IsAsync && RefusesTask(method.ReturnType, clones);
    }

    public static bool Refuses(Expression closure, CloneDerivation clones)
    {
        return closure switch
        {
            LambdaExpression { IsAsync: true, Type: IFunctionType function } lambda when !lambda.IsTargetTyped || lambda.ResultInferred
                => RefusesTask(function.ReturnType, clones),
            AsyncBlockExpression { IsTargetTyped: false } block => RefusesTask(block.Type, clones),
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