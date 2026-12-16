using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An async lambda's delegate returns a task whose payload is the body's result (first-class-functions
/// 9.2 and 9.6), so it returns nothing exactly when that payload is void. A synchronous lambda's
/// delegate returns its own return type, so one that returns a task returns that task.
/// </summary>
[Trait("Tier", "1")]
public sealed class AsyncLambdaDiscardDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, "void", true)]
    [InlineData(false, "task-of-void", false)]
    [InlineData(true, "task-of-void", true)]
    [InlineData(true, "task-of-token", false)]
    public void ALambdaReturnsNothingOnlyWhenWhatItsDelegateYieldsIsVoid(bool isAsync, string returned, bool nothing)
    {
        var returnType = returned switch
        {
            "void" => f.Void,
            "task-of-void" => TaskOf(f.Void),
            _ => TaskOf(f.Token),
        };
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], f.Call(f.Make), null, false, f.Model.Interner.GetOrCreateFunctionType([], returnType))
        {
            IsAsync = isAsync,
        };

        Assert.Equal(nothing, EndedValues.ReturnsNothing(lambda));
    }

    private IMistType TaskOf(IMistType result)
    {
        return f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [result]);
    }
}