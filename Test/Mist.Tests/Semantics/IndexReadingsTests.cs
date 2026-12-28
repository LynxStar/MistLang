using Mist.ProgramModel.Construction.Binding;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class IndexReadingsTests
{
    [Fact]
    public void TheBindingThatFollowsATrialTakesItsAnswersInTheOrderTheyWereMade()
    {
        var readings = new IndexReadings();
        var target = HandBuiltModel.Class("Target");
        var first = BindingFragments.Expression(BindingFragments.Identifier("first"));
        var second = BindingFragments.Expression(BindingFragments.Identifier("second"));
        var trial = readings.Fork(replay: false);
        trial.Made(first, target, true);
        trial.Made(second, target, false);

        var replay = readings.Replaying(trial);
        var taken = (replay.Known(first, target), replay.Known(second, target), replay.Known(second, target));

        Assert.Equal((true, false, null), taken);
    }

    [Theory]
    [InlineData("another index")]
    [InlineData("another target")]
    public void AnAnswerMadeForAnotherIndexOrTargetIsNotTakenAndEndsTheTaking(string asked)
    {
        var readings = new IndexReadings();
        var target = HandBuiltModel.Class("Target");
        var first = BindingFragments.Expression(BindingFragments.Identifier("first"));
        var second = BindingFragments.Expression(BindingFragments.Identifier("second"));
        var trial = readings.Fork(replay: false);
        trial.Made(first, target, true);
        trial.Made(second, target, true);

        var replay = readings.Replaying(trial);
        var taken = (
            asked == "another index"
                ? replay.Known(BindingFragments.Expression(BindingFragments.Identifier("first")), target)
                : replay.Known(first, HandBuiltModel.Class("Target")),
            replay.Known(second, target));

        Assert.Equal((null, null), taken);
    }

    [Fact]
    public void ATrialKeepsItsAnswersApartFromTheBindingAroundIt()
    {
        var readings = new IndexReadings();
        var target = HandBuiltModel.Class("Target");
        var outer = BindingFragments.Expression(BindingFragments.Identifier("outer"));
        var inner = BindingFragments.Expression(BindingFragments.Identifier("inner"));
        var after = BindingFragments.Expression(BindingFragments.Identifier("after"));
        var trial = readings.Fork(replay: false);
        trial.Made(outer, target, true);
        trial.Fork(replay: false).Made(inner, target, false);
        trial.Made(after, target, true);

        var replay = readings.Replaying(trial);
        var taken = (
            replay.Known(outer, target),
            replay.Fork(replay: false).Known(after, target),
            replay.Known(after, target));

        Assert.Equal((true, null, true), taken);
    }

    [Fact]
    public void ATrialNoBindingFollowsLeavesTheAnswersOfTheTrialBeforeIt()
    {
        var readings = new IndexReadings();
        var target = HandBuiltModel.Class("Target");
        var followed = BindingFragments.Expression(BindingFragments.Identifier("followed"));
        var aside = BindingFragments.Expression(BindingFragments.Identifier("aside"));
        var trial = readings.Fork(replay: false);
        trial.Made(followed, target, true);
        readings.Fork(replay: false).Fork(replay: false).Made(aside, target, false);

        Assert.True(readings.Replaying(trial).Known(followed, target));
    }

    [Fact]
    public void NoAnswerOutlivesTheBindingThatTookThem()
    {
        var readings = new IndexReadings();
        var target = HandBuiltModel.Class("Target");
        var index = BindingFragments.Expression(BindingFragments.Identifier("index"));
        var trial = readings.Fork(replay: false);
        trial.Made(index, target, true);
        var replay = readings.Replaying(trial);

        Assert.Null(readings.Known(index, target));
        Assert.True(replay.Known(index, target));
    }
}