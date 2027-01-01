using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityAllocationTests : PurityJudgeFixture
{
    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void AllocateImplicitConstructorWithNoEffects(PurityPromise promise, string? expected)
    {
        var h = new LocalVariable("h", holder);

        var body = HandBuiltModel.Block(
            Declare(h, New(holder, null)),
            Return(Access(Ref(h), holderNumber)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Fact]
    public void AllocateSizedArray()
    {
        var xs = new LocalVariable("xs", integers);

        var body = HandBuiltModel.Block(
            Declare(xs, new ArrayCreationExpression(Node(), integer, Lit(2), integers)),
            Return(Index(xs)));
        Judge(PurityPromise.Pure, null, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure)]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void AllocateConstructorWritingStatic(PurityPromise promise, string? expected)
    {
        var l = new LocalVariable("l", loud);

        var body = HandBuiltModel.Block(
            Declare(l, New(loud, loudConstructor)),
            Return(Access(Ref(l), volume)));
        Judge(promise, expected, host, integer, body, []);
    }
}