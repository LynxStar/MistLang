using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityIterationTests : PurityJudgeFixture
{
    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void IterateFreshArray(PurityPromise promise, string? expected)
    {
        var xs = new LocalVariable("xs", integers);
        var t = new LocalVariable("t", integer);
        var element = new LocalVariable("x", integer);

        var body = HandBuiltModel.Block(
            Declare(xs, Elements(1, 2)),
            Declare(t, Lit(0)),
            Loop(element, xs, t),
            Return(Ref(t)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, ReadsMutable)]
    [InlineData(PurityPromise.Local, ReadsArgument)]
    [InlineData(PurityPromise.LocalReadonly, ReadsArgument)]
    public void IterateArrayArgument(PurityPromise promise, string? expected)
    {
        var handed = Input("xs", integers);
        var t = new LocalVariable("t", integer);
        var element = new LocalVariable("x", integer);

        var body = HandBuiltModel.Block(
            Declare(t, Lit(0)),
            Loop(element, handed, t),
            Return(Ref(t)));
        Judge(promise, expected, host, integer, body, [handed]);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void IterateFlagsEnum(PurityPromise promise, string? expected)
    {
        var access = HandBuiltModel.Enum("Access", integer);
        access.IsFlags = true;
        var combined = Input("a", access);

        var body = HandBuiltModel.Block(
            new ForEachStatement(new LocalVariable("x", access), Ref(combined), HandBuiltModel.Block()),
            Return(Lit(1)));
        Judge(promise, expected, host, integer, body, [combined]);
    }
}