using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityReleaseCallTests : PurityJudgeFixture
{
    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure)]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void ReleaseResourceWithImpureRelease(PurityPromise promise, string? expected)
    {
        var r = new LocalVariable("r", res);

        var body = HandBuiltModel.Block(
            new WithBlockStatement(New(res, null), HandBuiltModel.Block(), r),
            Return(Lit(1)));
        Judge(promise, expected, host, integer, body, []);
    }
}