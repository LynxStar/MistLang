using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class OwnedReturnProvenanceTests
{
    private readonly PuritySpecFragments fixture = new();

    [Fact]
    public void OwnedReturnOfThis()
    {
        var diagnostic = Assert.Single(fixture.ReturningOwnedReceiver());

        Assert.Equal("MIST0508", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void OwnedReturnOfABorrowedParameter()
    {
        var diagnostic = Assert.Single(fixture.ReturningOwnedArgument(OwnershipKind.Borrowed));

        Assert.Equal("MIST0508", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void OwnedReturnOfAFreshAllocation()
    {
        Assert.Empty(fixture.ReturningFreshAllocation());
    }

    [Fact]
    public void OwnedReturnOfAnOwnedLocal()
    {
        Assert.Empty(fixture.ReturningOwnedLocal());
    }

    [Fact]
    public void OwnedReturnOfAnOwnedParameter()
    {
        Assert.Empty(fixture.ReturningOwnedArgument(OwnershipKind.Owned));
    }
}