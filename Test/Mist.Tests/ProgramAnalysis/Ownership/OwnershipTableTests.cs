using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipTableTests
{
    [Theory]
    [InlineData("Live", "Read Write LiveView Freeze Borrow SlotBorrow Move Replace Exchange End")]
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
    [InlineData("Owner", 0, "Read Write LiveView Freeze Borrow SlotBorrow Move Replace Exchange End")]
    [InlineData("Owner", 1, "Read Write LiveView Freeze Borrow SlotBorrow Replace Exchange")]
    [InlineData("BorrowedRef", 0, "Read Write LiveView Freeze Borrow SlotBorrow Replace Exchange")]
    [InlineData("BorrowedRef", 1, "Read Write LiveView Freeze Borrow SlotBorrow Replace Exchange")]
    [InlineData("Borrowed", 0, "Read Write LiveView Freeze Borrow")]
    [InlineData("Borrowed", 1, "Read Write LiveView Freeze Borrow SlotBorrow Replace Exchange")]
    [InlineData("Borrowed", 2, "Read Write LiveView Freeze Borrow SlotBorrow Replace Exchange")]
    [InlineData("Frozen", 0, "Read LiveView Freeze")]
    [InlineData("Frozen", 1, "Read LiveView Freeze")]
    [InlineData("ReadonlyRef", 0, "Read LiveView")]
    [InlineData("ReadonlyRef", 1, "Read LiveView")]
    [InlineData("Dropping", 0, "Read Write LiveView Freeze Borrow SlotBorrow Move Replace Exchange End")]
    [InlineData("Dropping", 1, "Read Write LiveView Freeze Borrow SlotBorrow Move Replace Exchange")]
    [InlineData("Dropping", 2, "Read Write LiveView Freeze Borrow SlotBorrow Replace Exchange")]
    public void HolderAllowsExactlyItsRow(string holder, int fieldsFollowed, string allowed)
    {
        var actual = Enum.GetValues<UseAction>().Where(action => OwnershipTable.HolderAllows(Enum.Parse<Holder>(holder), action, fieldsFollowed));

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
    [InlineData("Exchange", "")]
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
                Assert.True(OwnershipTable.HolderAllows(grant, action, fieldsFollowed: 0), $"{grant} cannot pass on {action}");
            }
        }
    }

    [Fact]
    public void ALeaseTierLendsByTheActionThatGrantsItAndAnOwnerLendsByNone()
    {
        foreach(var action in Enum.GetValues<UseAction>())
        {
            if(OwnershipTable.Granted(action) is { } grant)
            {
                Assert.Equal(action, OwnershipTable.Lends(grant));
            }
        }

        Assert.Null(OwnershipTable.Lends(Holder.Owner));
        Assert.Null(OwnershipTable.Lends(Holder.Dropping));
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