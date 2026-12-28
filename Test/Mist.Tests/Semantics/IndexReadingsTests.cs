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

        var taken = readings.AsTried(trial, () => (readings.Known(first, target), readings.Known(second, target), readings.Known(second, target)));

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

        var taken = readings.AsTried(trial, () => (
            asked == "another index"
                ? readings.Known(BindingFragments.Expression(BindingFragments.Identifier("first")), target)
                : readings.Known(first, HandBuiltModel.Class("Target")),
            readings.Known(second, target)));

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

        var taken = readings.AsTried(trial, () => (
            readings.Known(outer, target),
            readings.Fork(replay: false).Known(after, target),
            readings.Known(after, target)));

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

        Assert.True(readings.AsTried(trial, () => readings.Known(followed, target)));
    }

    [Fact]
    public void NoAnswerOutlivesTheBindingThatTookThem()
    {
        var readings = new IndexReadings();
        var target = HandBuiltModel.Class("Target");
        var index = BindingFragments.Expression(BindingFragments.Identifier("index"));
        var trial = readings.Fork(replay: false);
        trial.Made(index, target, true);
        _ = readings.AsTried(trial, () => 0);

        Assert.Null(readings.Known(index, target));
    }
}