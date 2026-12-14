using Mist.ProgramAnalysis.Ownership;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class RetainedProvenanceTests
{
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