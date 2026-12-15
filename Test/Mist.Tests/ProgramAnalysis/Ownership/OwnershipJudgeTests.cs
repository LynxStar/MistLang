using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipJudgeTests
{
    private static readonly Place Parent = new("h");
    private static readonly Place Inner = Parent.Field("Inner");
    private static readonly Place Spare = Parent.Field("Spare");

    [Fact]
    public void AHolderCannotDoWhatItsLevelForbids()
    {
        var refusal = OwnershipWalk.Judge(OwnershipState.Empty, new Use(new Place("f"), Holder.Frozen, UseAction.Write, "f.V = 1"));

        Assert.Equal(Holder.Frozen, refusal?.Holder);
    }

    [Fact]
    public void AMovedPlaceRefusesAUseAndTakesANewValue()
    {
        var moved = Moved(Parent);

        var read = OwnershipWalk.Judge(moved, Owner(Parent, UseAction.Read));

        Assert.Equal(Parent, read?.Moved);
        Assert.Equal("moved here", read?.MovedAt);
        Assert.Null(OwnershipWalk.Judge(moved, Owner(Parent, UseAction.Replace)));
        Assert.Null(OwnershipWalk.Judge(moved, Owner(Parent, UseAction.End)));
    }

    [Theory]
    [InlineData("Read")]
    [InlineData("Write")]
    [InlineData("Replace")]
    [InlineData("SlotBorrow")]
    public void AFieldOfAMovedValueCannotBeUsedAtAll(string action)
    {
        var refusal = OwnershipWalk.Judge(Moved(Parent), Owner(Inner, Enum.Parse<UseAction>(action)));

        Assert.Equal(Parent, refusal?.Moved);
    }

    [Fact]
    public void AValueWithAMovedFieldCannotBeUsedAsAWholeUntilTheFieldIsAssigned()
    {
        var unassigned = Moved(Inner);

        Assert.Equal(Inner, OwnershipWalk.Judge(unassigned, new Use(Parent, Holder.Borrowed, UseAction.Borrow, "this.Helper()"))?.Moved);
        Assert.Null(OwnershipWalk.Judge(unassigned, new Use(Inner, Holder.Borrowed, UseAction.Replace, "this.Inner = v")));
        Assert.Null(OwnershipWalk.Judge(unassigned, new Use(Parent.Field("Count"), Holder.Borrowed, UseAction.Write, "this.Count = 0")));
    }

    [Fact]
    public void AFieldIsMovedOutOnlyInsideItsTypesOwnDrop()
    {
        var take = new Use(Inner, Holder.Dropping, UseAction.Move, "Release(this.Inner)");

        Assert.Null(OwnershipWalk.Judge(OwnershipState.Empty, take));
        Assert.Equal(Holder.Owner, OwnershipWalk.Judge(OwnershipState.Empty, Owner(Inner, UseAction.Move))?.Holder);
        Assert.Equal(Inner, OwnershipWalk.Judge(OwnershipState.Empty.After(take), new Use(Parent, Holder.Dropping, UseAction.Borrow, "this.Log()"))?.Moved);
    }

    [Fact]
    public void ADropMovesOutItsOwnFieldsAndNoFieldOfAValueTheyHold()
    {
        var deeper = new Use(Inner.Field("Motor"), Holder.Dropping, UseAction.Move, "Release(this.Inner.Motor)");

        Assert.Equal(Holder.Dropping, OwnershipWalk.Judge(OwnershipState.Empty, deeper)?.Holder);
    }

    [Fact]
    public void AnExchangeNeedsItsLocationLiveWhereAnAssignmentDoesNot()
    {
        Assert.Null(OwnershipWalk.Judge(OwnershipState.Empty, Owner(Parent, UseAction.Exchange)));
        Assert.Null(OwnershipWalk.Judge(OwnershipState.Empty, Owner(Inner, UseAction.Exchange)));
        Assert.Equal(Parent, OwnershipWalk.Judge(Moved(Parent), Owner(Parent, UseAction.Exchange))?.Moved);
        Assert.True(LentRefuses(Lent(Parent, Holder.ReadonlyRef), Owner(Parent, UseAction.Exchange)));
    }

    [Fact]
    public void TheOutermostMovedValueIsTheOneNamed()
    {
        var both = new OwnershipState(ImmutableDictionary<Place, object>.Empty.Add(Inner, "inner moved").Add(Parent, "parent moved"), []);

        var read = OwnershipWalk.Judge(both, Owner(Inner.Field("V"), UseAction.Read));

        Assert.Equal(Parent, read?.Moved);
        Assert.Equal("parent moved", read?.MovedAt);
    }

    [Fact]
    public void ALentFieldRestrictsAUseOfItsParentAsAWhole()
    {
        var lent = Lent(Inner, Holder.Frozen);

        Assert.True(LentRefuses(lent, Owner(Parent, UseAction.Borrow)));
        Assert.True(LentRefuses(lent, Owner(Parent, UseAction.Move)));
        Assert.True(LentRefuses(lent, Owner(Parent, UseAction.Replace)));
        Assert.True(LentRefuses(lent, Owner(Parent, UseAction.End)));
        Assert.Null(OwnershipWalk.Judge(lent, Owner(Parent, UseAction.LiveView)));
        Assert.Null(OwnershipWalk.Judge(lent, Owner(Parent, UseAction.Freeze)));
    }

    [Fact]
    public void ALentParentRestrictsItsFields()
    {
        var lent = Lent(Parent, Holder.Frozen);

        Assert.True(LentRefuses(lent, Owner(Inner.Field("V"), UseAction.Write)));
        Assert.True(LentRefuses(lent, Owner(Inner, UseAction.Replace)));
        Assert.Null(OwnershipWalk.Judge(lent, Owner(Inner.Field("V"), UseAction.Read)));
    }

    [Fact]
    public void AReplaceOfAFieldIsRefusedUnderALiveViewOfItsParent()
    {
        var viewed = Lent(Parent, Holder.ReadonlyRef);

        Assert.Null(OwnershipWalk.Judge(viewed, Owner(Parent.Field("Count"), UseAction.Write)));
        Assert.True(LentRefuses(viewed, Owner(Inner, UseAction.Replace)));
    }

    [Fact]
    public void SiblingFieldsDoNotRestrictEachOther()
    {
        var lent = Lent(Inner, Holder.Frozen);

        Assert.Null(OwnershipWalk.Judge(lent, Owner(Spare.Field("V"), UseAction.Write)));
        Assert.Null(OwnershipWalk.Judge(lent, Owner(Spare, UseAction.Borrow)));
        Assert.Null(OwnershipWalk.Judge(lent, Owner(Parent.Field("Count"), UseAction.Write)));
        Assert.True(LentRefuses(lent, Owner(Inner.Field("V"), UseAction.Write)));
    }

    [Fact]
    public void ALeaseOfAFieldAtAnyDepthRestrictsTheWholeValue()
    {
        var deep = new Place("o").Field("H").Field("Inner");

        Assert.True(LentRefuses(Lent(deep, Holder.Frozen), Owner(new Place("o"), UseAction.Borrow)));
    }

    [Fact]
    public void APlaceMovedOnOnePathAndLentOnAnotherMustPassBothRows()
    {
        var b = new Place("b");
        var both = new OwnershipState(
            ImmutableDictionary<Place, object>.Empty.Add(b, "Sink(b)"),
            [new Grant(b, Holder.Borrowed, "y", "y = b")]);

        Assert.True(LentRefuses(both, Owner(b, UseAction.Replace)));
    }

    [Fact]
    public void AMovedPlaceRefusesWhatTheGrantOnItWouldAllow()
    {
        var b = new Place("b");
        var both = new OwnershipState(
            ImmutableDictionary<Place, object>.Empty.Add(b, "Sink(b)"),
            [new Grant(b, Holder.Frozen, "y", "y = b")]);

        Assert.Equal(b, OwnershipWalk.Judge(both, Owner(b, UseAction.Freeze))?.Moved);
        Assert.Equal(b, OwnershipWalk.Judge(both, Owner(b.Field("V"), UseAction.Read))?.Moved);
    }

    [Fact]
    public void OfSeveralGrantsThatRefuseTheMostRestrictiveIsNamedThenTheEarliest()
    {
        var a = new Place("a");
        var viewed = new Grant(a, Holder.ReadonlyRef, "r", "view");
        var late = new Grant(a, Holder.Frozen, "g", "late");
        var early = new Grant(a, Holder.Frozen, "f", "early");
        var state = new OwnershipState(ImmutableDictionary<Place, object>.Empty, [viewed, late, early]);
        string[] source = ["view", "early", "late"];

        Assert.Equal(early, OwnershipWalk.Judge(state, Owner(a, UseAction.Replace), at => Array.IndexOf(source, (string)at))?.Lent);
        Assert.Equal(Holder.Frozen, OwnershipWalk.Judge(state, Owner(a.Field("V"), UseAction.Write))?.Lent?.Tier);
    }

    [Fact]
    public void ALeaseNameIsNotRestrictedByTheGrantThatMadeIt()
    {
        var lent = new OwnershipState(ImmutableDictionary<Place, object>.Empty, [new Grant(Inner, Holder.Frozen, "f", "frozen var f = h.Inner")]);

        Assert.Null(OwnershipWalk.Judge(lent, new Use(new Place("f"), Holder.Frozen, UseAction.Freeze, "Look(f)")));
    }

    [Fact]
    public void AGrantAContextReadMakesKeepsTheReadForItsReportAndOutOfItsEquality()
    {
        var read = new ReadThrough(new ReportFragments().Gauge, "Watch");
        var grant = Assert.Single(OwnershipState.Empty.After(new Use(Parent, Holder.Owner, UseAction.Borrow, "Watch()", "t", UseRole.Installed, read)).Grants);

        Assert.Equal(read, grant.Through);
        Assert.Equal(grant with { Through = null }, grant);
        Assert.Equal((grant with { Through = null }).GetHashCode(), grant.GetHashCode());
    }

    private static bool LentRefuses(OwnershipState state, Use use)
    {
        return OwnershipWalk.Judge(state, use)?.Lent is not null;
    }

    private static Use Owner(Place place, UseAction action)
    {
        return new Use(place, Holder.Owner, action, "use");
    }

    private static OwnershipState Moved(Place place)
    {
        return new OwnershipState(ImmutableDictionary<Place, object>.Empty.Add(place, "moved here"), []);
    }

    private static OwnershipState Lent(Place lender, Holder tier)
    {
        return new OwnershipState(ImmutableDictionary<Place, object>.Empty, [new Grant(lender, tier, "name", "lent here")]);
    }
}