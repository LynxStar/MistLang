using static Mist.Backends.CSharpTranspiler.Emitter.BodyEmitter;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class OptionalLoanOrderTests
{
    [Fact]
    public void ACollectedSlotKeepsItsElementsTogetherBetweenFixedOperands()
    {
        var order = OptionalLoanOrder(5, 2, 3, 6, _ => false, i => i is 1 or 4);

        Assert.Equal(new OptionalCallArgument[]
        {
            new(0, 0, 1, false),
            new(2, 2, 2, true),
            new(3, 4, 1, true),
            new(4, 5, 1, true),
            new(1, 1, 1, true),
        }, order);
    }

    [Fact]
    public void AnEmptyCollectionStillOccupiesItsParameterSlot()
    {
        var order = OptionalLoanOrder(3, 2, 1, 2, _ => false, i => i == 0);

        Assert.Equal(new OptionalCallArgument[]
        {
            new(1, 1, 1, true),
            new(2, 2, 0, true),
            new(0, 0, 1, true),
        }, order);
    }

    [Fact]
    public void ALoanAfterSuspensionDoesNotNeedReordering()
    {
        Assert.Empty(OptionalLoanOrder(3, 2, 0, 4, _ => false, i => i == 1));
    }
}