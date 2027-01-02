using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TrialCapturesTests
{
    private static readonly ClassType Number = new("Int32", "Standard", new Scope(null), null, null);
    private static readonly ClassType Box = new("Box<>", "Demo", new Scope(null), null, null);

    private readonly CaptureVisibility visibility = new(TypeWalkAdapter.Search);

    [Fact]
    public void ACaptureMadeOutsideATrialNeverWaits()
    {
        var capture = Capture();

        visibility.Root().Made(capture);

        Assert.True(visibility.IsListed(Over(capture)));
        Assert.Null(visibility.ConditionFor(Over(capture)));
    }

    [Fact]
    public void OnlyTypesNamingAPendingCaptureCarryACondition()
    {
        var pending = Capture();
        var sink = new List<SlotCapture>();

        visibility.Root().Fork(sink).Made(pending);

        Assert.Same(pending, Assert.Single(sink));
        Assert.Null(visibility.ConditionFor(Over(Capture())));
        Assert.Null(visibility.ConditionFor(Number));
        var condition = visibility.ConditionFor(Over(pending));
        Assert.NotNull(condition);
        Assert.False(condition(Over(pending)));
    }

    [Fact]
    public void KeptCapturesPassThroughEachTrialInOrderAndAreListedAtTheRoot()
    {
        var root = visibility.Root();
        List<SlotCapture> outerSink = [];
        List<SlotCapture> innerSink = [];
        var outer = root.Fork(outerSink);
        var inner = outer.Fork(innerSink);
        SlotCapture[] made = [Capture(), Capture(), Capture()];
        outer.Made(made[0]);
        inner.Made(made[1]);
        inner.Made(made[2]);

        outer.Retain(innerSink);

        Assert.Equal(made, outerSink);
        Assert.Equal([made[1], made[2]], innerSink);
        Assert.All(made, capture => Assert.False(visibility.IsListed(Over(capture))));
        root.Retain(outerSink);
        Assert.All(made, capture => Assert.True(visibility.IsListed(Over(capture))));
    }

    [Fact]
    public void ATypeWaitsForEveryCaptureItNames()
    {
        var root = visibility.Root();
        List<SlotCapture> kept = [];
        List<SlotCapture> dropped = [];
        root.Fork(kept).Made(Capture());
        root.Fork(dropped).Made(Capture());
        var both = Over(kept[0], dropped[0]);
        var condition = visibility.ConditionFor(both);
        Assert.NotNull(condition);

        root.Retain(kept);

        Assert.False(condition(both));
        Assert.True(condition(Over(kept[0])));
        root.Retain(dropped);
        Assert.True(condition(both));
    }

    [Fact]
    public void AnIsolatedInternerSharesNoPendingCaptureAndAForkSharesThemAll()
    {
        var original = new TypeInterner();
        var isolated = original.Isolated();
        List<SlotCapture> sink = [];
        var fork = original.Fork(sink);
        var capture = Capture();
        fork.Made(capture);

        var closing = fork.GetOrCreateConstructedType(Box, [capture.Value]);
        var separate = isolated.GetOrCreateConstructedType(Box, [capture.Value]);

        Assert.Same(closing, original.GetOrCreateConstructedType(Box, [capture.Value]));
        Assert.NotSame(closing, separate);
        Assert.Empty(original.ConstructedTypes);
        Assert.Same(separate, Assert.Single(isolated.ConstructedTypes));
        original.Retain(sink);
        Assert.Same(closing, Assert.Single(original.ConstructedTypes));
        Assert.Same(closing, Assert.Single(fork.ConstructedTypes));
    }

    private static SlotCapture Capture()
    {
        return new SlotCapture("n", Number, Number, HandBuiltRefinements.Local(Number), position: 0);
    }

    private static ConstructedType Over(params SlotCapture[] captures)
    {
        return new ConstructedType(Box, [.. captures.Select(IMistType (capture) => capture.Value)]);
    }
}