using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityFunctionValueTests : PurityJudgeFixture
{
    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void EvaluatePureFunctionArgument(PurityPromise promise, string? expected)
    {
        var promised = Input("f", Function(pure: true));

        var body = HandBuiltModel.Block(Return(Invoke(promised, Lit(1))));
        Judge(promise, expected, host, integer, body, [promised]);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure)]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void EvaluateUnmarkedFunctionArgument(PurityPromise promise, string? expected)
    {
        var plain = Input("f", Function(pure: false));

        var body = HandBuiltModel.Block(Return(Invoke(plain, Lit(1))));
        Judge(promise, expected, host, integer, body, [plain]);
    }

    [Fact]
    public void EvaluateUninvokedLambda()
    {
        var held = new LocalVariable("f", Function(pure: false));
        var argument = new LocalVariable("n", integer);

        var body = HandBuiltModel.Block(
            Declare(held, new LambdaExpression(Node(), [argument], Sum(Ref(argument), Lit(1)), null, false, held.Type)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, null, host, integer, body, []);
    }
}