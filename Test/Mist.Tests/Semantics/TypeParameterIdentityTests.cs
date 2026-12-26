// Tier 1 (Unit): the one containment an indeterminate type has.

using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TypeParameterIdentityTests
{
    [Fact]
    public void OnlyThePacksFirstElementConvertsToAndFromItsSpread()
    {
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var other = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var spread = new SpreadType(pack);

        Assert.True(ConversionRelation.IsWithin(pack.ElementAt(0), spread));
        Assert.True(ConversionRelation.IsWithin(spread, pack.ElementAt(0)));
        Assert.False(ConversionRelation.IsWithin(pack.ElementAt(1), spread));
        Assert.False(ConversionRelation.IsWithin(other.ElementAt(0), spread));
    }

    [Fact]
    public void ATypeParameterIsWithinItselfAndNothingElseIndeterminate()
    {
        var built = new HandBuiltModel();
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null);
        var other = new ClassType("Other<>", "Probe", new Scope(null), null, null);
        var t = new TypeParameter("T", 0, box.Scope, box);
        var u = new TypeParameter("T", 0, other.Scope, other);

        Assert.True(ConversionRelation.IsWithin(t, t));
        Assert.False(ConversionRelation.IsWithin(t, u));
        Assert.False(ConversionRelation.IsWithin(t, built.Type("Int32")));
        Assert.False(ConversionRelation.IsWithin(built.Type("Int32"), t));
        Assert.True(ConversionRelation.IsWithin(t, UnknownType.Instance));
        Assert.False(ConversionRelation.IsIdentity(t, t));
    }

    [Fact]
    public void AParameterAMemberConditionsIsTheParameterItConditions()
    {
        var built = new HandBuiltModel();
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null);
        var t = new TypeParameter("T", 0, box.Scope, box);
        var u = new TypeParameter("T", 0, new Scope(null), null);
        var conditioned = new TypeParameter("T", 0, new Scope(box.Scope), box) { EnclosingParameter = t };
        var elsewhere = new TypeParameter("T", 0, new Scope(box.Scope), box) { EnclosingParameter = t };
        var contract = new AbstractType("IHas", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Item", 0, contract.Scope, contract);

        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(conditioned, t, built.Interner));
        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(t, conditioned, built.Interner));
        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(conditioned, elsewhere, built.Interner));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(conditioned, u, built.Interner));
        Assert.True(TypeIdentity.Same(conditioned, t));
        Assert.True(ConversionRelation.IsIdentity(new AssociatedType(conditioned, slot, contract, []), new AssociatedType(t, slot, contract, [])));
        Assert.False(ConversionRelation.IsIdentity(new AssociatedType(conditioned, slot, contract, []), new AssociatedType(u, slot, contract, [])));
    }

    [Fact]
    public void AFixedPackAcceptsExactlyItsOrderedElements()
    {
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed, PackLength = 2 };
        var target = new TupleType([new SpreadType(pack)]);
        var first = pack.ElementAt(0);
        var second = pack.ElementAt(1);

        Assert.True(ConversionRelation.IsWithin(new TupleType([first, second]), target));
        Assert.False(ConversionRelation.IsWithin(new TupleType([second, first]), target));
        Assert.False(ConversionRelation.IsWithin(new TupleType([first]), target));
        Assert.False(ConversionRelation.IsWithin(new TupleType([first, second, second]), target));
    }
}