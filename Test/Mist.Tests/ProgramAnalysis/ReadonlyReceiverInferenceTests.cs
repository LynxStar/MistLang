using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyReceiverInferenceTests
{
    [Fact]
    public void StructMethodAssigningThisIsInferredMutable()
    {
        Assert.False(new PurityFragments().UnmarkedStructMemberAssigningThisIsInferredReadonly());
    }
}