using Mist.Common.Diagnostics;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An explicit call of a <c>Drop</c> the program model synthesized is judged as the drops it runs (drop-semantics 10.4):
/// a pure member may make it where every field's drop, closed over the receiver's type arguments, is pure, and is refused at
/// the call where one is not.
/// </summary>
[Trait("Tier", "2")]
public sealed class SynthesizedDropPurityTests
{
    [Theory]
    [InlineData("a field with an impure drop", "MIST0139")]
    [InlineData("a field with a pure drop", null)]
    [InlineData("a type parameter closed over a pure drop", null)]
    [InlineData("a type parameter closed over an impure drop", "MIST0139")]
    public void AnExplicitSynthesizedDropInAPureMemberIsJudgedAsTheDropsItRuns(string held, string? expected)
    {
        var reported = new PurityFragments().PureMethodDropsAHolderExplicitly(held);

        Assert.Equal(expected is null ? [] : [expected], reported.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(reported, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("a field with an impure drop", false)]
    [InlineData("a field with a pure drop", true)]
    public void ASynthesizedDropPromisesWhatTheDropsItRunsPromise(string held, bool pure)
    {
        Assert.Equal(pure, new PurityFragments().SynthesizedDropIsInferredPure(held));
    }
}