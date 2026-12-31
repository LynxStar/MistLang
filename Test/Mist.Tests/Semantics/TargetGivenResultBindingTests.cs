using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TargetGivenResultBindingTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType task;

    public TargetGivenResultBindingTests()
    {
        task = f.Built.Type("Task<>");
        task.TypeParametersList.Add(new TypeParameter("TResult", 0, task.Scope, task));
        f.Register(task);
        _ = f.Local("value", f.Built.Type("Int32"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Int32", true)]
    [InlineData("Int64", false)]
    public void AnAsyncBlockIsTargetTypedOnlyWhenItsTargetIsTheTaskItBuilds(string? targetResult, bool targeted)
    {
        var bound = Assert.IsType<AsyncBlockExpression>(Bind(ParsedSyntax.Expression("async { return value; }"), targetResult));

        Assert.Equal(targeted, bound.IsTargetTyped);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Int32", true)]
    [InlineData("Int64", false)]
    public void TheAsyncFunctorsLiftIsTargetTypedOnlyWhenItsTargetIsTheTaskItBuilds(string? targetResult, bool targeted)
    {
        var bound = Assert.IsType<AsyncExpression>(Bind(ParsedSyntax.Expression("async value"), targetResult));

        Assert.True(bound.IsLift);
        Assert.Equal(targeted, bound.IsTargetTyped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALambdaIsTargetTypedOnlyWhenBoundAgainstAFunctionType(bool targeted)
    {
        var integer = f.Built.Type("Int32");
        var lambda = ParsedSyntax.Parse("(Int32 x) => x", MistParser.WithPositions.ParseLambdaExpression);

        var bound = targeted
            ? LambdaTrials.BindAgainst(new UnboundLambdaExpression(lambda), new FunctionType([integer], integer), f.Binding, f.Builder)
            : LambdaBinder.Bind(lambda, f.Binding, f.Builder);

        Assert.Equal(targeted, Assert.IsType<LambdaExpression>(bound).IsTargetTyped);
    }

    private Expression Bind(ExpressionNode syntax, string? targetResult)
    {
        IMistType? target = targetResult is null ? null : f.Built.Interner.GetOrCreateConstructedType(task, [f.Built.Type(targetResult)]);
        using(f.Binding.PushTargetType(target))
        {
            return ExpressionBinder.BindExpression(syntax, f.Binding, f.Builder);
        }
    }
}