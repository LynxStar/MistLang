using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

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
        return !TaskResult.IsValueTask(task) && TaskResult.Of(task) is { } result && OwnedTypes.IsOwnedValue(result, clones);
    }
}