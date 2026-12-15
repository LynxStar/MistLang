using System.Collections.Immutable;
using Mist.Driver;

namespace Mist.Tests.Driver;

public sealed class BuildChainTests
{
    private static readonly string Root = Path.Combine("/work", "App", "mist.toml");
    private static readonly string Library = Path.Combine("/work", "App.Data", "mist.toml");

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(null)]
    [InlineData("")]
    public void AnAbsentVariable_IsAnEmptyChain(string? value)
    {
        Assert.Empty(BuildChain.Parse(value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOrderedChain_RoundTripsThroughTheVariable(bool pathContainsSeparator)
    {
        var manifest = pathContainsSeparator
            ? Path.Combine("/work", $"team{Path.PathSeparator}bridge", "mist.toml")
            : Library;
        ImmutableArray<string> chain = [Root, manifest];

        Assert.Equal<string>(chain, BuildChain.Parse(BuildChain.Format(chain)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AManifestNotInTheChain_IsNoCycle()
    {
        ImmutableArray<string> chain = [Root];

        Assert.False(BuildChain.Contains(chain, Library));
        Assert.Null(BuildChain.CycleThrough(chain, Library));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AManifestAlreadyInTheChain_IsACycle_NamingTheWholeChain()
    {
        ImmutableArray<string> chain = [Root, Library];

        Assert.Equal($"{Root} -> {Library} -> {Root}", BuildChain.CycleThrough(chain, Root));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AManifestDifferingOnlyInCase_IsTheSameManifest()
    {
        Assert.True(BuildChain.Contains([Root.ToUpperInvariant()], Root));
    }
}