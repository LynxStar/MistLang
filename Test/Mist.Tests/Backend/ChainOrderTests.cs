using Mist.Backends.CSharpTranspiler.Lowering;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ChainOrderTests
{
    [Fact]
    public void WhatAnItemLeadsTo_ComesBeforeItsSiblings()
    {
        var order = new ChainOrder<string>();
        order.Add("first", 1);
        order.Add("second", 1);

        Assert.Equal("first", order.Next());
        order.Add("first's own", 1);

        Assert.Equal(["first's own", "second"], Drain(order));
    }

    [Fact]
    public void TheLargestOfTheItemsFoundTogether_ComesFirst()
    {
        var order = new ChainOrder<string>();
        order.Add("small", 1);
        order.Add("large", 3);
        order.Add("middle", 2);

        Assert.Equal(["large", "middle", "small"], Drain(order));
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