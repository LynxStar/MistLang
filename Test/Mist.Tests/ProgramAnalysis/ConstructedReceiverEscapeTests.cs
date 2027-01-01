using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConstructedReceiverEscapeTests
{
    private const string LentReferenceEscapes = "MIST0508";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void AConstructorCannotPassThisByOwnership()
    {
        Refused(fragments.ConstructionHandingOutThis(leaks: true), LentReferenceEscapes, "to parameter 'l'");
    }

    [Fact]
    public void ConstructionWhoseConstructorKeepsThisToItself_IsFresh()
    {
        Assert.Empty(fragments.ConstructionHandingOutThis(leaks: false));
    }
}