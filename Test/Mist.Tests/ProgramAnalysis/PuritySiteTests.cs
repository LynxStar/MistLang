// Tier 2 (Functional): each purity reporting site keeps its node.

using Mist.Common.Diagnostics;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PuritySiteTests
{
    private readonly PurityFragments fixture = new();

    [Fact]
    public void PureMethodWritesAStatic()
    {
        CheckSite(fixture.PureMethodWritesAStatic());
    }

    [Fact]
    public void PureMethodCallsAnUnmarkedMethod()
    {
        CheckSite(fixture.PureMethodCallsAnUnmarkedMethod());
    }

    [Fact]
    public void PureMethodStoresAFrozenReference()
    {
        CheckSite(fixture.PureMethodStoresAFrozenReference());
    }

    [Fact]
    public void PureLambdaWritesACapturedLocal()
    {
        CheckSite(fixture.PureLambdaWritesACapturedLocal());
    }

    [Fact]
    public void FrozenMethodGroupToPureFunc()
    {
        CheckSite(fixture.FrozenMethodGroupToPureFunc());
    }

    [Fact]
    public void PureMethodHoldsALinearWithAnImpureDrop()
    {
        CheckSite(fixture.PureMethodHoldsALinearWithAnImpureDrop());
    }

    [Fact]
    public void PureConstructorChainsToAnUnmarkedOne()
    {
        CheckSite(fixture.PureConstructorChainsToAnUnmarkedOne());
    }

    [Fact]
    public void GenericTypeTestInstantiatedWithAPureFunctionType()
    {
        CheckSite(fixture.GenericTypeTestInstantiatedWithAPureFunctionType());
    }

    [Fact]
    public void PureAbstractMemberImplementedImpurely()
    {
        CheckSite(fixture.PureAbstractMemberImplementedImpurely());
    }

    [Fact]
    public void OwnedSlotAnsweredByAnUnownedReturn()
    {
        CheckSite(fixture.OwnedSlotAnsweredByAnUnownedReturn());
    }

    [Fact]
    public void DefaultEntryNotConsistent()
    {
        CheckSite(fixture.DefaultEntryNotConsistent());
    }

    [Fact]
    public void ReadonlyMethodReadsAMutableGetterInAPropertyPattern()
    {
        CheckSite(fixture.ReadonlyMethodReadsAMutableGetterInAPropertyPattern());
    }

    [Fact]
    public void StaticInitializerLambdaConvertingToAPureFunctionType()
    {
        CheckSite(fixture.StaticInitializerLambdaConvertingToAPureFunctionType());
    }

    private static void CheckSite(IReadOnlyList<Diagnostic> findings)
    {
        var diagnostic = Assert.Single(findings);

        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }
}