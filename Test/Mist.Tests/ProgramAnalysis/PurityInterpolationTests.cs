using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityInterpolationTests : PurityJudgeFixture
{
    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void FormatReadonlyStaticInterpolationHole(PurityPromise promise, string? expected)
    {
        var greeting = new LocalVariable("s", text);

        var body = HandBuiltModel.Block(
            Declare(greeting, Interpolated("limit=", StaticRead(limit))),
            Return(StaticRead(limit)));
        Judge(promise, expected, host, integer, body, []);
    }
}