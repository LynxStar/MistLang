using Mist.Backends.CSharpTranspiler.Lowering;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SpecializationCyclesTests
{
    private readonly SpecializationCycles<int, string> cycles = new();

    [Fact]
    public void ReorderingAloneIsNotGrowth()
    {
        Assert.Null(cycles.Loop(0, 1, false, "forward"));
        Assert.Null(cycles.Loop(1, 0, false, "back"));
    }

    [Fact]
    public void ThePathFromTheNewClosingIncludesEveryUseAndCanBeTriedAgain()
    {
        Assert.Null(cycles.Loop(0, 1, true, "wrap"));
        Assert.Null(cycles.Loop(1, 2, false, "forward"));
        Assert.Equal(["wrap", "forward", "back"], cycles.Loop(2, 0, false, "back"));
        Assert.Equal(["wrap", "forward", "again"], cycles.Loop(2, 0, false, "again"));
    }

    [Fact]
    public void APreviousLoopDoesNotHideANewOne()
    {
        Assert.Equal(["first"], cycles.Loop(0, 0, true, "first"));
        Assert.Null(cycles.Loop(1, 2, false, "forward"));
        Assert.Equal(["forward", "second"], cycles.Loop(2, 1, true, "second"));
    }
}