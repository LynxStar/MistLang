using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class RetainedProvenanceTests
{
    [Fact]
    public void AbsenceAlsoProvesOverwriteButAnUntrackedValueDoesNotProveAbsence()
    {
        var absent = new SlotProof(new Place("items"), null, 1, SlotProofKind.Absent);
        var writable = absent with { Kind = SlotProofKind.Overwritable };
        var empty = OwnershipState.Empty.Prove(absent);
        var untracked = OwnershipState.Empty.Prove(writable);

        Assert.Contains(absent, empty.SlotFacts);
        Assert.Contains(writable, empty.SlotFacts);
        Assert.Equal(writable, Assert.Single(untracked.SlotFacts));
    }

    [Fact]
    public void DisplacingALoanTransfersItsLifetimeFromTheArrayToTheBinding()
    {
        var input = new Place("first");
        var array = new Place("array");
        var old = new Place("old");
        var slot = new RetainedBy(array.Field(new ArraySlot(0)), Holder.Borrowed);
        var captured = OwnershipState.Empty.After(new Use(input, Holder.Owner, UseAction.Borrow, "add", slot));

        Assert.True(captured.CarriesLoan(array, input));
        Assert.True(captured.TryChangeSlots(new ReplaceSlot(new SlotProof(array, null, 0, SlotProofKind.Lender), "exchange", old), out var changed));
        Assert.False(changed.CarriesLoan(array, input));
        var remaining = changed.Ending([array.Root]);
        Assert.True(remaining.OriginatesAt(old, input));
        Assert.Empty(remaining.Ending([old.Root]).Grants);
    }

    [Fact]
    public void AGrantOnOnlyOnePathCannotProveTheIdentityOfTheDisplacedLoan()
    {
        var input = new Place("first");
        var array = new Place("array");
        var slot = new RetainedBy(array.Field(new ArraySlot(0)), Holder.Borrowed);
        var captured = OwnershipState.Empty.After(new Use(input, Holder.Owner, UseAction.Borrow, "add", slot));
        var joined = captured.Join(OwnershipState.Empty);
        var exchange = new ReplaceSlot(new SlotProof(array, null, 0, SlotProofKind.Lender), "exchange", new Place("old"));

        Assert.False(joined.TryChangeSlots(exchange, out var refused));
        Assert.Same(joined, refused);
        Assert.True(joined.TryChangeSlots(exchange with { Binding = null }, out var overwritten));
        Assert.Equal(input, Assert.Single(overwritten.Grants).Lender);
        Assert.Empty(overwritten.Carried);
        Assert.Empty(overwritten.Ending([array.Root]).Grants);
    }

    [Fact]
    public void SwappingAfterAJoinKeepsBothPossibleLocationsOfTheSameLoan()
    {
        var input = new Place("first");
        var array = new Place("array");
        var slot = new RetainedBy(array.Field(new ArraySlot(0)), Holder.Borrowed);
        var captured = OwnershipState.Empty.After(new Use(input, Holder.Owner, UseAction.Borrow, "add", slot));
        var swap = new SwapSlots(new SlotProof(array, null, 0, SlotProofKind.Lender), new SlotProof(array, null, 1, SlotProofKind.Lender), "swap");
        Assert.True(captured.TryChangeSlots(swap, out var swapped));
        var joined = captured.Join(swapped);

        Assert.True(joined.TryChangeSlots(swap, out var again));
        Assert.True(again.Grants.SetEquals(joined.Grants));
        Assert.Empty(again.Carried);
        var unknown = again.ForgetSlots(array);
        Assert.Equal(input, Assert.Single(unknown.Grants).Lender);
        Assert.False(unknown.TryChangeSlots(new ReplaceSlot(new SlotProof(array, null, 0, SlotProofKind.Lender), "replace", new Place("old")), out _));
    }

    [Fact]
    public void BothReturnsRequireEveryLinkOnEveryPathAndAnActiveAlias()
    {
        var type = HandBuiltModel.OwnedClass("Engine");
        var input = new Place(new LocalVariable("first", type));
        var alias = new Place(new LocalVariable("old", type));
        var holder = new Place("list");
        var bind = new Use(input, Holder.Borrowed, UseAction.Borrow, "bind", alias.Root, UseRole.Reborrow);
        var capture = new Use(alias, Holder.Borrowed, UseAction.Borrow, "add", new RetainedBy(holder, Holder.Borrowed));
        var bound = OwnershipState.Empty.After(bind);
        var retained = bound.After(capture);

        Assert.True(retained.OriginatesAt(alias, input));
        Assert.True(retained.CarriesLoan(holder, input));
        Assert.False(retained.OriginatesAt(holder, input));
        Assert.False(bound.Join(retained).CarriesLoan(holder, input));
        Assert.False(retained.Ending([alias.Root]).CarriesLoan(holder, input));
        var joined = retained.Join(OwnershipState.Empty.After(capture));
        Assert.False(joined.OriginatesAt(alias, input));
        Assert.False(joined.CarriesLoan(holder, input));
    }

    [Fact]
    public void ALoanHeldUntilAnotherLocalEndsDoesNotIdentifyThatLocalAsTheBorrower()
    {
        var type = HandBuiltModel.OwnedClass("Engine");
        var input = new Place(new LocalVariable("first", type));
        var pending = new Place(new LocalVariable("pending", type));
        var use = new Use(input, Holder.Borrowed, UseAction.Borrow, "call", pending.Root);
        var state = OwnershipState.Empty.After(use);

        Assert.False(state.OriginatesAt(pending, input));
        var part = OwnershipState.Empty.After(use with { Place = input.Field("part") });
        Assert.False(part.OriginatesAt(pending, input));
    }

    [Fact]
    public void ForwardingTransfersTheProvenAncestryToTheNewBinding()
    {
        var type = HandBuiltModel.OwnedClass("Engine");
        var input = new Place(new LocalVariable("first", type));
        var old = new Place(new LocalVariable("old", type));
        var next = new Place(new LocalVariable("next", type));
        var held = OwnershipState.Empty.ForwardLoan(input, old, "first call");
        var forwarded = held.ForwardLoan(old, next, "second call");

        Assert.True(forwarded.OriginatesAt(next, input));
        Assert.False(forwarded.OriginatesAt(old, input));
        Assert.True(forwarded.HoldsNoValue(old));
        Assert.Empty(forwarded.Ending([next.Root]).Grants);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHolderAndAnExtractedOwnerBothBoundTheLoanWithoutProvingItsIdentity(bool originalEndsFirst)
    {
        var holder = new Place("outer");
        var result = new Place("removed");
        var lender = new Place("page");
        var captured = OwnershipState.Empty.After(new Use(lender, Holder.Owner, UseAction.Borrow, "capture", new RetainedBy(holder, Holder.Borrowed)));
        var bounded = captured.BoundResult([holder], result);
        Assert.DoesNotContain((result, lender), bounded.Carried);
        Assert.False(bounded.CarriesLoan(result, lender));
        var remaining = bounded.Ending([originalEndsFirst ? holder.Root : result.Root]);
        Assert.Equal(lender, Assert.Single(remaining.Grants).Lender);
        Assert.Empty(remaining.Ending([holder.Root, result.Root]).Grants);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyALoanCarriedOnEveryPathCanBePromisedToTheCaller(bool both)
    {
        var lender = new Place("input");
        var holder = new Place("box");
        var moved = new Place("result");
        var borrow = new Use(lender, Holder.Owner, UseAction.Borrow, "capture", new RetainedBy(holder, Holder.Borrowed));
        var captured = OwnershipState.Empty.After(borrow);
        var joined = captured.Join(both ? captured : OwnershipState.Empty);
        var move = new Use(holder, Holder.Owner, UseAction.Move, "return");

        Assert.True(joined.TryTransferRetained(move, new RetainedDestination(moved.Root, _ => true), out var transferred));
        Assert.Equal(both, transferred.Carried.Contains((moved, lender)));
        Assert.DoesNotContain((holder, lender), transferred.Carried);
        _ = Assert.Single(transferred.Ending([holder.Root]).Grants);
        Assert.Empty(transferred.Ending([moved.Root]).Grants);
    }
}