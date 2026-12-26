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
        Assert.Equal(["wrap", "forward", "back"], cycles.Loop(2, 0, false, "back")?.Select(step => Assert.Single(step)));
        Assert.Equal(["forward", "back", "wrap"], cycles.Loop(0, 1, true, "wrap")?.Select(step => Assert.Single(step)));
    }

    [Fact]
    public void AStepKeepsEveryDistinctUseEvenWhenItClosesTheLoop()
    {
        Assert.Null(cycles.Loop(0, 1, true, "first"));
        Assert.Null(cycles.Loop(0, 1, true, "second"));
        _ = cycles.Loop(1, 0, false, "back");

        Assert.Collection(cycles.Loop(1, 0, false, "again")!,
            step => Assert.Equal(["first", "second"], step),
            step => Assert.Equal(["back", "again"], step));
    }

    [Fact]
    public void APreviousLoopDoesNotHideANewOne()
    {
        Assert.Equal(["first"], cycles.Loop(0, 0, true, "first")?.Select(step => Assert.Single(step)));
        Assert.Null(cycles.Loop(1, 2, false, "forward"));
        Assert.Equal(["forward", "second"], cycles.Loop(2, 1, true, "second")?.Select(step => Assert.Single(step)));
    }
}