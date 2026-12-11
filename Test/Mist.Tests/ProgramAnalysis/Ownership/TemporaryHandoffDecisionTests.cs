using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;

namespace Mist.Tests.ProgramAnalysis.Ownership;

public sealed class TemporaryHandoffDecisionTests
{
    private static readonly Place Source = new("temporary");
    private static readonly Place Binding = new("binding");
    private static readonly object Choice = new();
    private static readonly ArmHandoff Handoff = new(Choice, Binding);

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void OnlyTheSameSelectionsPendingHandoffCanResume(bool tentative, bool sameChoice, bool moved)
    {
        var pending = tentative ? ImmutableDictionary<Place, ArmHandoff>.Empty.Add(Source, Handoff) : ImmutableDictionary<Place, ArmHandoff>.Empty;
        var state = new OwnershipState(ImmutableDictionary<Place, object>.Empty.Add(Source, "match"), [], handoffs: pending);

        var resumed = state.Continuing(sameChoice ? Choice : new object());

        Assert.Equal(moved, resumed.Moved.ContainsKey(Source));
        Assert.Equal(moved, resumed.HoldsNoValue(Source));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Move")]
    [InlineData("Replace")]
    [InlineData("Exchange")]
    public void ConsumingTheBindingMakesTheHandoffPermanent(string action)
    {
        var state = new OwnershipState(ImmutableDictionary<Place, object>.Empty.Add(Source, "match"), [],
            handoffs: ImmutableDictionary<Place, ArmHandoff>.Empty.Add(Source, Handoff));

        var consumed = state.After(new Use(Binding, Holder.Owner, Enum.Parse<UseAction>(action), "consume"));

        Assert.True(consumed.Continuing(Choice).Moved.ContainsKey(Source));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void JoiningWithAPermanentMoveCannotMakeItTentative(bool reversed)
    {
        var moves = ImmutableDictionary<Place, object>.Empty.Add(Source, "match");
        var pending = new OwnershipState(moves, [], handoffs: ImmutableDictionary<Place, ArmHandoff>.Empty.Add(Source, Handoff));
        var permanent = new OwnershipState(moves, []);

        var joined = reversed ? permanent.Join(pending) : pending.Join(permanent);

        Assert.True(joined.Continuing(Choice).Moved.ContainsKey(Source));
        Assert.False(pending.Same(permanent));
    }
}