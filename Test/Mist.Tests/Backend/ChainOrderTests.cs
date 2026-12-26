using Mist.Backends.CSharpTranspiler.Lowering;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ChainOrderTests
{
    private static readonly object Kind = new();
    private static readonly object Other = new();

    [Fact]
    public void AnItemThatOutgrowsItsChain_ComesBeforeTheSiblingsOfTheItemThatLedToIt()
    {
        var order = new ChainOrder<string>();
        order.Add("first", Kind, 1);
        order.Add("second", Kind, 1);

        Assert.Equal("second", order.Next());
        order.Add("second's larger", Kind, 2);
        order.Add("second's equal", Kind, 1);

        Assert.Equal(["second's larger", "first", "second's equal"], Drain(order));
    }

    [Fact]
    public void TheLargestOfTheItemsFoundTogether_ComesFirst()
    {
        var order = new ChainOrder<string>();
        order.Add("small", Kind, 1);
        order.Add("large", Kind, 3);
        order.Add("middle", Kind, 2);

        Assert.Equal(["large", "middle", "small"], Drain(order));
    }

    [Fact]
    public void OfEqualItems_TheOneFoundLastComesFirst()
    {
        var order = new ChainOrder<string>();
        order.Add("earlier", Kind, 1);
        order.Add("later", Kind, 1);

        Assert.Equal(["later", "earlier"], Drain(order));
    }

    // The reordered items are larger than the item of the other kind, and each leads only to more of them.
    [Fact]
    public void GrowthThroughASmallerItemOfAnotherKind_IsReachedBeforeWhatItsLargerSiblingsLeadTo()
    {
        var order = new ChainOrder<string>();
        order.Add("start", Kind, 5);
        Assert.Equal("start", order.Next());
        order.Add("reordered", Kind, 5);
        order.Add("between", Other, 2);

        Assert.Equal("between", order.Next());
        order.Add("grown", Kind, 6);
        Assert.Equal("grown", order.Next());
        order.Add("grown and reordered", Kind, 6);
        order.Add("between again", Other, 2);
        order.Add("between and grown", Other, 3);

        Assert.Equal(["between and grown", "grown and reordered", "between again", "reordered"], Drain(order));
    }

    [Fact]
    public void TheStepsThatGrewAChain_AreTriedAgainBeforeItsOtherSteps()
    {
        var (turn, grow, other) = (new object(), new object(), new object());
        var order = new ChainOrder<string>();
        order.Add("start", Kind, 1);
        Assert.Equal("start", order.Next());
        order.Add("turned", Kind, 1, turn);
        Assert.Equal("turned", order.Next());
        order.Add("grown", Kind, 2, grow);
        Assert.Equal("grown", order.Next());
        order.Add("grown and turned", Kind, 2, turn);
        order.Add("grown another way", Kind, 2, other);

        Assert.Equal("grown and turned", order.Next());
        order.Add("turned twice", Kind, 2, turn);
        order.Add("grown twice", Kind, 3, grow);

        Assert.Equal(["grown twice", "turned twice", "grown another way"], Drain(order));
    }

    [Fact]
    public void AnItemReachedByRepeatingTheWayItsChainGrew_IsAsNearAsTheItemThatGrew()
    {
        var (turn, grow, other) = (new object(), new object(), new object());
        var order = new ChainOrder<string>();
        order.Add("start", Kind, 1);
        Assert.Equal("start", order.Next());
        order.Add("turned", Kind, 1, turn);
        order.Add("another way", Kind, 1, other);
        Assert.Equal("another way", order.Next());
        Assert.Equal("turned", order.Next());
        order.Add("grown", Kind, 2, grow);
        Assert.Equal("grown", order.Next());
        order.Add("grown and turned", Kind, 2, turn);
        Assert.Equal("grown and turned", order.Next());
        order.Add("left the way", Kind, 2, turn);

        // One step from the start, and two from where the chain grew: one that repeated its way and one that left it.
        Assert.Equal("left the way", order.Next());
        order.Add("turned and grown", Kind, 3, grow);
        Assert.Equal("turned and grown", order.Next());
    }

    // Both steps grew the chain once. The first has only items that do not grow, and more of them than the second.
    [Fact]
    public void AStepWhoseChainsStoppedGrowing_DoesNotHoldUpAnotherStep()
    {
        var (once, grow, turn) = (new object(), new object(), new object());
        var order = new ChainOrder<string>();
        order.Add("start", Kind, 1);
        Assert.Equal("start", order.Next());
        order.Add("grown once", Kind, 2, once);
        order.Add("grown", Kind, 2, grow);

        Assert.Equal("grown once", order.Next());
        order.Add("first of the dead end", Kind, 2, turn);
        order.Add("second of the dead end", Kind, 2, turn);
        order.Add("third of the dead end", Kind, 2, turn);
        Assert.Equal("grown", order.Next());
        order.Add("grown and turned", Kind, 2, turn);

        Assert.Equal(["third of the dead end", "second of the dead end", "grown and turned", "first of the dead end"], Drain(order));
    }

    [Fact]
    public void ManyStepsThatAllGrow_FollowTheChainThatGrewMostOften()
    {
        var steps = Enumerable.Range(0, 4).Select(_ => new object()).ToList();
        var order = new ChainOrder<int>();
        order.Add(0, Kind, 0);

        for(var size = 0; size < 50; size++)
        {
            Assert.Equal(size, order.Next());
            foreach(var step in steps)
            {
                order.Add(size + 1, Kind, size + 1, step);
            }
        }
    }

    [Fact]
    public void SizesAreComparedOnlyWithinAKind()
    {
        var order = new ChainOrder<string>();
        order.Add("start", Kind, 50);
        Assert.Equal("start", order.Next());
        order.Add("small", Other, 2);
        Assert.Equal("small", order.Next());
        order.Add("a little larger", Other, 3);
        order.Add("as large as the start", Kind, 50);

        Assert.Equal(["a little larger", "as large as the start"], Drain(order));
    }

    [Fact]
    public void AnItemNoLargerThanARecordBeforeItOnItsChain_DoesNotCountAsGrowth()
    {
        var order = new ChainOrder<string>();
        order.Add("start", Kind, 5);
        Assert.Equal("start", order.Next());
        order.Add("sibling", Kind, 5);
        order.Add("smaller", Kind, 2);

        Assert.Equal("sibling", order.Next());
        Assert.Equal("smaller", order.Next());
        order.Add("regrown", Kind, 4);
        order.Add("sibling of regrown", Kind, 4);
        Assert.Equal("sibling of regrown", order.Next());
        order.Add("past the record", Kind, 6);

        Assert.Equal(["past the record", "regrown"], Drain(order));
    }

    private static List<string> Drain(ChainOrder<string> order)
    {
        var drained = new List<string>();
        while(order.Any)
        {
            drained.Add(order.Next());
        }

        return drained;
    }
}