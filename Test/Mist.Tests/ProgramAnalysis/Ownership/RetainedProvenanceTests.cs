using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class RetainedProvenanceTests
{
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