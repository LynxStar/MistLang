using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class OwnedReturnProvenanceTests
{
    [Theory]
    [InlineData("owned-return-of-this")]
    [InlineData("owned-return-of-a-borrowed-parameter")]
    public void ReturningALeaseByOwnershipIsRefusedAtTheOperand(string member)
    {
        var diagnostic = Assert.Single(new PuritySpecFragments().Analyze(member));

        Assert.Equal("MIST0508", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("owned-return-of-a-fresh-allocation")]
    [InlineData("owned-return-of-an-owned-local")]
    [InlineData("owned-return-of-an-owned-parameter")]
    public void AnOwnedReturnOfWhatTheBodyOwns_IsAdmitted(string member)
    {
        Assert.Empty(new PuritySpecFragments().Analyze(member));
    }
}