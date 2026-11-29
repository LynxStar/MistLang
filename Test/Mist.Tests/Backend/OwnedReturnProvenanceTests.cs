// Tier 2 (Functional): an `owned` return type is a promise of provenance -- the caller receives the only
// reference -- so a body may return only what it owns: a fresh allocation, an owned parameter or binding,
// or a value that cannot change. Returning this or a borrowed parameter would hand out an
// alias of something another holder still reaches, and is refused by the ownership rule over a
// hand-built body.

using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class OwnedReturnProvenanceTests
{
    private const string NotOwned = "MIST0263";

    [Theory]
    [InlineData("owned-return-of-this", new string[0])]
    [InlineData("owned-return-of-a-borrowed-parameter", new[] { "MIST0508" })]
    public void AnOwnedReturnOfWhatTheBodyDoesNotOwn_IsRefused(string member, string[] alsoReported)
    {
        var found = new PuritySpecFragments().Analyze(member).ToList();

        _ = Assert.Single(found, diagnostic => diagnostic.Number.Value == NotOwned);
        Assert.Equal(alsoReported, found.Where(diagnostic => diagnostic.Number.Value != NotOwned).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("owned-return-of-a-fresh-allocation")]
    [InlineData("owned-return-of-an-owned-local")]
    [InlineData("owned-return-of-an-owned-parameter")]
    [InlineData("owned-return-of-a-string-literal")]
    [InlineData("owned-return-of-an-integer-literal")]
    public void AnOwnedReturnOfWhatTheBodyOwnsOrCannotChange_IsAdmitted(string member)
    {
        Assert.Empty(new PuritySpecFragments().Analyze(member));
    }
}