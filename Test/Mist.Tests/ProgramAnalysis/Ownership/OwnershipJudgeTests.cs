using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;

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

        Assert.Equal(Parent, OwnershipWalk.Judge(moved, Owner(Parent, UseAction.Read))?.Moved);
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
    public void ALeaseNameIsNotRestrictedByTheGrantThatMadeIt()
    {
        var lent = Lent(Inner, Holder.Frozen);

        Assert.Null(OwnershipWalk.Judge(lent, new Use(new Place("f"), Holder.Frozen, UseAction.Freeze, "Look(f)")));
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