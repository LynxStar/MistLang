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

        Assert.Equal(["between and grown", "grown and reordered", "reordered", "between again"], Drain(order));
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