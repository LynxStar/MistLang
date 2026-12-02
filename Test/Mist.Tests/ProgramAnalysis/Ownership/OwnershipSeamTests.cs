using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipSeamTests
{
    private static readonly Place A = new("a");
    private static readonly Place B = new("b");

    [Fact]
    public void AnOperandThatMayBeOnePlaceOnTwoPathsIsOneUseOfIt()
    {
        var uses = Takes.By(Stands.Of(A, B, A), UseAction.Move, "k switch { 0 => a, 1 => b, _ => a }", View());

        Assert.Equal([A, B], uses.Select(use => use.Place));
    }

    [Fact]
    public void ATakingUseCarriesWhatItsCallerSaidOfItAndThePlacesOwnHolder()
    {
        var scope = new Place(new Installed("with (h)", Holder.Borrowed));
        var uses = Takes.By(Stands.Of(scope, BodyView.ThisPlace, A), UseAction.Freeze, "Look(h)", View(), until: "t", role: UseRole.Receiver);

        Assert.Equal([Holder.Borrowed, Holder.Frozen, Holder.Owner], uses.Select(use => use.Holder));
        Assert.All(uses, use => Assert.Equal(("Look(h)", "t", UseRole.Receiver), (use.At, use.Until, use.Role)));
    }

    [Fact]
    public void TheCallsAnOperandLeavesRunBeforeTheCallThatTakesIt()
    {
        var clone = Call.Of(new Use(A, Holder.Frozen, UseAction.LiveView, "a.Clone()"));
        var keep = Call.Of(new Use(new Place("copy"), Holder.Owner, UseAction.Move, "Keep(a)"));
        var cloned = Stands.Temporary("copy") with { First = [clone] };

        Assert.Equal<Call>([clone, keep], Takes.After([cloned], keep));
    }

    [Fact]
    public void AStandsNeverWrittenTakesNothing()
    {
        Assert.Empty(Takes.By(default, UseAction.Move, "x", View()));
        Assert.Empty(Takes.After([default]));
    }

    [Fact]
    public void TwoSignaturesThatSayTheSameAreEqualWhateverArraysHoldIt()
    {
        var read = new ContextRead(null!, Holder.Frozen);
        var need = new Need("a", Holder.Borrowed, AsLeaseArgument: true);
        var one = new MemberSignature(ThisTier.Borrowed, [read], true, [need]) { Readonly = true };
        var other = new MemberSignature(ThisTier.Borrowed, [read], true, [need]) { Readonly = true };

        Assert.Equal(one, other);
        Assert.Equal(one.GetHashCode(), other.GetHashCode());
        Assert.NotEqual(one, other with { Readonly = false });
        Assert.NotEqual(one, other with { Reads = [] });
        Assert.NotEqual(one, other with { Level = ThisTier.Owned });
    }

    private static BodyView View()
    {
        return new BodyView(_ => Holder.Owner, Holder.Frozen, _ => null, Signatures.Empty, null!);
    }
}