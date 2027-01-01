// Tier 2 (Functional): the assignability, cast and declaration-shape rules judge hand-built pure function type fragments, naming the pure type in what they report.

using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PureFunctionTypeRefusalTests
{
    private readonly PurityFragments fixture = new();

    [Fact]
    public void ARefusedConversionToAPureFunctionType_NamesThePureType()
    {
        var error = Assert.Single(fixture.PlainFuncToPureFunc());

        Assert.Equal("MIST0157", error.Number.Value);
        Assert.Contains("pure func<", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgramModelToAnalysis_ACastToAPureFunctionTypeIsRefused()
    {
        var error = Assert.Single(PureFunctionTypeFragments.CastToPureFunctionType());

        Assert.Equal("MIST0149", error.Number.Value);
        Assert.Contains("pure func<", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgramModelToAnalysis_OverloadsDifferingOnlyInPurityAreDuplicateSignatures()
    {
        var error = Assert.Single(PureFunctionTypeFragments.OverloadsDifferingOnlyInPurity());

        Assert.Equal("MIST0176", error.Number.Value);
    }
}