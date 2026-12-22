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
        _ = readings.Trying(() =>
        {
            readings.Made(first, target, true);
            readings.Made(second, target, false);
            return 0;
        }, followed: true);

        var taken = readings.AsTried(() => (readings.Known(first, target), readings.Known(second, target), readings.Known(second, target)));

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
        _ = readings.Trying(() =>
        {
            readings.Made(first, target, true);
            readings.Made(second, target, true);
            return 0;
        }, followed: true);

        var taken = readings.AsTried(() => (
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
        _ = readings.Trying(() =>
        {
            readings.Made(outer, target, true);
            _ = readings.Trying(() =>
            {
                readings.Made(inner, target, false);
                return 0;
            }, followed: true);
            readings.Made(after, target, true);
            return 0;
        }, followed: true);

        var taken = readings.AsTried(() => (
            readings.Known(outer, target),
            readings.Trying(() => readings.Known(after, target), followed: false),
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
        _ = readings.Trying(() =>
        {
            readings.Made(followed, target, true);
            return 0;
        }, followed: true);
        _ = readings.Trying(() => readings.Trying(() =>
        {
            readings.Made(aside, target, false);
            return 0;
        }, followed: true), followed: false);

        Assert.True(readings.AsTried(() => readings.Known(followed, target)));
    }

    [Fact]
    public void NoAnswerOutlivesTheBindingThatTookThem()
    {
        var readings = new IndexReadings();
        var target = HandBuiltModel.Class("Target");
        var index = BindingFragments.Expression(BindingFragments.Identifier("index"));
        _ = readings.Trying(() =>
        {
            readings.Made(index, target, true);
            return 0;
        }, followed: true);
        _ = readings.AsTried(() => 0);

        Assert.Null(readings.Known(index, target));
    }
}