using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipTableTests
{
    [Theory]
    [InlineData("Live", "Read Write LiveView Freeze Borrow SlotBorrow Move Replace End")]
    [InlineData("LentReadonly", "Read Write LiveView Freeze")]
    [InlineData("LentFrozen", "Read LiveView Freeze")]
    [InlineData("LentRef", "")]
    [InlineData("Moved", "Replace End")]
    public void StateAllowsExactlyItsRow(string state, string allowed)
    {
        var actual = Enum.GetValues<UseAction>().Where(action => OwnershipTable.StateAllows(Enum.Parse<PlaceState>(state), action));

        Assert.Equal(Row(allowed), actual);
    }

    [Theory]
    [InlineData("Owner", false, "Read Write LiveView Freeze Borrow SlotBorrow Move Replace End")]
    [InlineData("Owner", true, "Read Write LiveView Freeze Borrow SlotBorrow Replace")]
    [InlineData("BorrowedRef", false, "Read Write LiveView Freeze Borrow SlotBorrow Replace")]
    [InlineData("BorrowedRef", true, "Read Write LiveView Freeze Borrow SlotBorrow Replace")]
    [InlineData("Borrowed", false, "Read Write LiveView Freeze Borrow")]
    [InlineData("Borrowed", true, "Read Write LiveView Freeze Borrow SlotBorrow Replace")]
    [InlineData("Frozen", false, "Read LiveView Freeze")]
    [InlineData("Frozen", true, "Read LiveView Freeze")]
    [InlineData("ReadonlyRef", false, "Read LiveView")]
    [InlineData("ReadonlyRef", true, "Read LiveView")]
    [InlineData("Dropping", false, "Read Write LiveView Freeze Borrow SlotBorrow Move Replace End")]
    [InlineData("Dropping", true, "Read Write LiveView Freeze Borrow SlotBorrow Move Replace")]
    public void HolderAllowsExactlyItsRow(string holder, bool field, string allowed)
    {
        var actual = Enum.GetValues<UseAction>().Where(action => OwnershipTable.HolderAllows(Enum.Parse<Holder>(holder), action, field));

        Assert.Equal(Row(allowed), actual);
    }

    [Fact]
    public void EachLentStateAllowsNoMoreThanTheOneBeforeIt()
    {
        PlaceState[] order = [PlaceState.Live, PlaceState.LentReadonly, PlaceState.LentFrozen, PlaceState.LentRef];

        foreach(var action in Enum.GetValues<UseAction>())
        {
            for(var i = 1; i < order.Length; i++)
            {
                Assert.True(
                    !OwnershipTable.StateAllows(order[i], action) || OwnershipTable.StateAllows(order[i - 1], action),
                    $"{order[i]} allows {action} and {order[i - 1]} does not");
            }
        }
    }

    [Theory]
    [InlineData("ReadonlyRef", "LentReadonly")]
    [InlineData("Frozen", "LentFrozen")]
    [InlineData("Borrowed", "LentRef")]
    [InlineData("BorrowedRef", "LentRef")]
    public void AGrantPutsItsLenderInTheStateOfItsTier(string grant, string state)
    {
        Assert.Equal(Enum.Parse<PlaceState>(state), OwnershipTable.Lent(Enum.Parse<Holder>(grant)));
    }

    [Fact]
    public void AnOwnerIsNotAGrant()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => OwnershipTable.Lent(Holder.Owner));
    }

    [Theory]
    [InlineData("LiveView", "ReadonlyRef")]
    [InlineData("Freeze", "Frozen")]
    [InlineData("Borrow", "Borrowed")]
    [InlineData("SlotBorrow", "BorrowedRef")]
    [InlineData("Read", "")]
    [InlineData("Write", "")]
    [InlineData("Move", "")]
    [InlineData("Replace", "")]
    [InlineData("End", "")]
    public void OnlyTheFourLendingActionsGrant(string action, string grant)
    {
        var expected = grant.Length == 0 ? (Holder?)null : Enum.Parse<Holder>(grant);

        Assert.Equal(expected, OwnershipTable.Granted(Enum.Parse<UseAction>(action)));
    }

    [Fact]
    public void AGrantAllowsItsHolderNoMoreThanTheActionThatMadeIt()
    {
        foreach(var action in Enum.GetValues<UseAction>())
        {
            if(OwnershipTable.Granted(action) is { } grant)
            {
                Assert.True(OwnershipTable.HolderAllows(grant, action, field: false), $"{grant} cannot pass on {action}");
            }
        }
    }

    [Theory]
    [InlineData(ThisTier.ReadonlyRef, "LiveView")]
    [InlineData(ThisTier.Frozen, "Freeze")]
    [InlineData(ThisTier.Borrowed, "Borrow")]
    [InlineData(ThisTier.Owned, "Move")]
    public void AReceiverIsUsedAtTheMembersLevel(ThisTier level, string action)
    {
        Assert.Equal(Enum.Parse<UseAction>(action), OwnershipTable.Receiver(level));
    }

    [Fact]
    public void AMemberOfAnOwnedTypeHasALevel()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => OwnershipTable.Receiver(ThisTier.None));
    }

    private static UseAction[] Row(string allowed)
    {
        return [.. allowed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<UseAction>)];
    }
}