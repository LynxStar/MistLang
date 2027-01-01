using Mist.Common.Diagnostics;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DefaultInitializerPurityTests
{
    private readonly PurityFragments fragments = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DerivedDefaultStartsFromTheBaseDefaultNotItsConstructor(bool newed)
    {
        Assert.Empty(fragments.DerivedOverAnImpureBaseConstructor(newed));
    }

    [Fact]
    public void GenericDefinitionsFieldInitializerIsHeldToADefaultsConsistency()
    {
        var finding = Assert.Single(fragments.PureGenericTypesFieldInitializer(overIntrinsicBase: false));

        Assert.Equal("MIST0143", finding.Number.Value);
        Assert.Equal("The initializer of field 'Stamp' of 'PBox<>'", Assert.IsType<NameValue>(finding.Arguments[0]).Name);
        Assert.Equal("PBox<>", Assert.IsType<TypeValue>(finding.Arguments[1]).Spelling);
        Assert.True(finding.Cause is > 0 && finding.Cause < finding.Ordinal);
    }
}