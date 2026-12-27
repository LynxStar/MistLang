using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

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
    public void ATakerOfTheValueMakesNoUseOfACopyAndATakerOfTheLocationUsesWhereItIs()
    {
        var field = new Stands(StandsAs.Copy, [A.Field("v"), B.Field("v")], []);

        Assert.Empty(Takes.By(field, UseAction.Read, "Log(g.V)", View()));
        Assert.Equal([A.Field("v"), B.Field("v")], Takes.Location(field, UseAction.Write, "g.V = 1", View()).Select(use => use.Place));
        Assert.Equal([A], Takes.Location(Stands.Of(A, A), UseAction.Borrow, "Fill(ref a)", View()).Select(use => use.Place));
    }

    [Fact]
    public void ASignatureIsTheDeclarationsWhicheverCopyOfItIsNamed()
    {
        var rack = HandBuiltModel.Class("Rack");
        var declared = new Method("Tune", rack, [], default);
        var closed = new Method("Tune", rack, [], default) { SourceDeclaration = declared };
        var accessor = new PropertyAccessor();
        var items = new Property("Items", rack, default) { DeclaringType = rack, Getter = accessor };
        var projected = new Property("Items1", rack, default) { DeclaringType = rack, Getter = accessor };
        var other = new Property("Other", rack, default) { DeclaringType = rack, Getter = new PropertyAccessor() };
        var borrowed = new MemberSignature(ThisTier.Borrowed, [], false, []);
        var frozen = new MemberSignature(ThisTier.Frozen, [], false, []);
        rack.PropertiesList.Add(items);
        var signatures = new Signatures(
            new Dictionary<object, MemberSignature> { [declared] = borrowed },
            new Dictionary<object, MemberSignature> { [items] = frozen },
            new Dictionary<object, MemberSignature> { [items] = borrowed });

        Assert.Equal(borrowed, signatures.Of(closed));
        Assert.Equal(frozen, signatures.OfGetter(projected));
        Assert.Equal(borrowed, signatures.OfSetter(projected));
        Assert.Equal(MemberSignature.Nothing, signatures.OfGetter(other));
    }

    [Fact]
    public void TwoPropertiesThatOnlyHaveSettersAreEachAnsweredTheirOwn()
    {
        var rack = HandBuiltModel.Class("Rack");
        var first = new Property("First", rack, default) { DeclaringType = rack, Setter = new PropertyAccessor() };
        var second = new Property("Second", rack, default) { DeclaringType = rack, Setter = new PropertyAccessor() };
        var borrowed = new MemberSignature(ThisTier.Borrowed, [], false, []);
        var owned = new MemberSignature(ThisTier.Owned, [], false, []);
        rack.PropertiesList.AddRange([first, second]);
        var signatures = new Signatures(
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature> { [first] = borrowed, [second] = owned });

        Assert.Equal(borrowed, signatures.OfSetter(new Property("First1", rack, default) { DeclaringType = rack, Setter = first.Setter }));
        Assert.Equal(owned, signatures.OfSetter(new Property("Second1", rack, default) { DeclaringType = rack, Setter = second.Setter }));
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
        return new BodyView(new FlowGraphs(), _ => Holder.Owner, Holder.Frozen, _ => null, Signatures.Empty, null!);
    }
}