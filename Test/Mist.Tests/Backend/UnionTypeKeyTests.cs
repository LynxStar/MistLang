using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnionTypeKeyTests
{
    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void LoansOfClosingsOverSameNamedTypes_HaveSeparateKeys()
    {
        var crate = HandBuiltModel.Class("Crate<>");
        crate.TypeParametersList.Add(new TypeParameter("T", 0, crate.Scope, crate));
        var first = slots.Closed(crate, Declared("Foo", "Q.Alpha"));
        var second = slots.Closed(crate, Declared("Foo", "Q.Beta"));

        Assert.NotEqual(UnionTypeKey.Of(Borrowed(first)), UnionTypeKey.Of(Borrowed(second)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoansOfClosingsThatDifferInASlot_ShareAKeyWhereTheSlotIsValueRouted(bool routed)
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var five = Borrowed(slots.Closed(ring, slots.Literal(5)));
        var seven = Borrowed(slots.Closed(ring, slots.Literal(7)));
        using var routes = SlotRoutes.Enter(routed ? ring.TypeParametersList : []);

        Assert.Equal(routed, UnionTypeKey.Of(five) == UnionTypeKey.Of(seven));
        Assert.NotEqual(UnionTypeKey.Of(five, keepsRoutedSlots: true), UnionTypeKey.Of(seven, keepsRoutedSlots: true));
    }

    [Fact]
    public void ALoanItsReferentAndAnotherQualification_HaveSeparateKeys()
    {
        var page = HandBuiltModel.Class("Page");
        IMistType[] types = [page, Borrowed(page), QualifiedType.Create(page, OwnershipKind.Frozen)];

        Assert.Equal(types.Length, types.Select(type => UnionTypeKey.Of(type)).Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("Type", "Standard", "System", "System.Type")]
    [InlineData("Regex", "Standard", "System.Text.RegularExpressions", "System.Text.RegularExpressions.Regex")]
    [InlineData("List<>", "Standard", "System.Collections.Generic", "System.Collections.Generic.List`1")]
    public void AStandardTypeAndItsRuntimeType_ShareAKeyAtEveryDepth(string name, string standard, string system, string runtimeType)
    {
        var intrinsic = Declared(name, standard, runtimeType);
        var projected = Declared(name, system, runtimeType);

        Assert.Equal(UnionTypeKey.Of(intrinsic), UnionTypeKey.Of(projected));
        Assert.Equal(UnionTypeKey.Of(Borrowed(intrinsic)), UnionTypeKey.Of(Borrowed(projected)));
        Assert.Equal(UnionTypeKey.Of(slots.Closed(intrinsic, slots.Int)), UnionTypeKey.Of(slots.Closed(projected, slots.Int)));
        Assert.Equal(UnionTypeKey.Of(new TupleType([slots.Int, intrinsic])), UnionTypeKey.Of(new TupleType([slots.Int, projected])));
    }

    [Fact]
    public void AnInnerUnionWhoseSpellingReordersItsMembers_HasOneKeyNameAndTagOrder()
    {
        var gauge = Declared("Gauge", "Store");
        var intrinsic = Union(gauge, Declared("Regex", "Standard", "System.Text.RegularExpressions.Regex"));
        var projected = Union(gauge, Declared("Regex", "System.Text.RegularExpressions", "System.Text.RegularExpressions.Regex"));

        Assert.NotEqual(intrinsic.Constituents.ToList().IndexOf(gauge), projected.Constituents.ToList().IndexOf(gauge));
        Assert.Equal(UnionTypeKey.Of(new TupleType([intrinsic, slots.Int])), UnionTypeKey.Of(new TupleType([projected, slots.Int])));
        Assert.Equal("Union_Tuple_2_Choice_Regex_Gauge_Int32_Void", CarrierNameBesideVoid(intrinsic));
        Assert.Equal("Union_Tuple_2_Choice_Regex_Gauge_Int32_Void", CarrierNameBesideVoid(projected));
        Assert.Equal(TagOf(gauge, intrinsic), TagOf(gauge, projected));
    }

    [Fact]
    public void ADeclarationThatOnlySharesARuntimeTypesName_KeepsItsOwnKey()
    {
        var intrinsic = Declared("Type", "Standard", "System.Type");
        var written = Declared("Type", "System");
        var uri = Declared("Uri", "System", "System.Uri");

        Assert.NotEqual(UnionTypeKey.Of(intrinsic), UnionTypeKey.Of(written));
        Assert.Equal("System.Uri", UnionTypeKey.Of(uri));
    }

    [Fact]
    public void BothSpellingsOfARuntimeType_NameOneCarrierBesideASameNamedType()
    {
        var own = Declared("Type", "Probe");
        var intrinsic = new UnionType([own, Declared("Type", "Standard", "System.Type")]);
        var projected = new UnionType([own, Declared("Type", "System", "System.Type")]);

        Assert.Equal("Union_Probe_Type_Standard_Type", UnionCarrierNames.CarrierName(intrinsic));
        Assert.Equal("Union_Probe_Type_Standard_Type", UnionCarrierNames.CarrierName(projected));
    }

    [Fact]
    public void AUnionNamingBothSpellings_TestsEachThroughItsOwnAccessor()
    {
        var intrinsic = Declared("Regex", "Standard", "System.Text.RegularExpressions.Regex");
        var projected = Declared("Regex", "System.Text.RegularExpressions", "System.Text.RegularExpressions.Regex");
        var both = Union(slots.Int, intrinsic, projected);

        Assert.Equal("AsRegexOrNull", UnionCarrierNames.TestAccessor(intrinsic, both));
        Assert.NotEqual("AsRegexOrNull", UnionCarrierNames.TestAccessor(projected, both));
        Assert.Equal("AsRegexOrNull", UnionCarrierNames.TestAccessor(projected, Union(slots.Int, projected)));
        Assert.Equal(UnionCarrierNames.TagTest(intrinsic, both), UnionCarrierNames.TagTest(projected, both));
    }

    [Theory]
    [InlineData("closing")]
    [InlineData("tuple")]
    public void ATypeHoldingBothSpellings_HasOneAccessorForEachAndNoneThatForwardsToItself(string shape)
    {
        var box = HandBuiltModel.Class("Box");
        IMistType holding(string @namespace, string? runtimeType)
        {
            var held = Declared("Regex", @namespace, runtimeType);
            return shape == "closing" ? slots.Closed(box, held) : new TupleType([held, slots.Int]);
        }

        var intrinsic = holding("Standard", "System.Text.RegularExpressions.Regex");
        var projected = holding("System.Text.RegularExpressions", "System.Text.RegularExpressions.Regex");
        var own = holding("Probe", null);
        var both = Union(slots.Int, intrinsic, projected, own);
        var reversed = Union(slots.Int, projected, own, intrinsic);

        string[] accessors = [.. both.Constituents.Select(member => UnionCarrierNames.TestAccessor(member, both))];
        Assert.Equal(4, accessors.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(accessors.Order(StringComparer.Ordinal), reversed.Constituents.Select(member => UnionCarrierNames.TestAccessor(member, reversed)).Order(StringComparer.Ordinal));
        Assert.Equal(UnionCarrierNames.NarrowingAccessor(own, both), UnionCarrierNames.TestAccessor(own, both));
        Assert.All(UnionStorage.Members(both), entry => Assert.Equal(0, UnionStorage.SpellingIndex(both, entry.Member)));
        Assert.Equal([0, 1], new[] { intrinsic, projected }.Select(member => UnionStorage.SpellingIndex(both, member)).Order());
        Assert.Equal(UnionCarrierNames.TagTest(intrinsic, both), UnionCarrierNames.TagTest(projected, both));
    }

    private string CarrierNameBesideVoid(UnionType inner)
    {
        return UnionCarrierNames.CarrierName(Union(new TupleType([inner, slots.Int]), Declared("Void", "Standard")));
    }

    private static int TagOf(IMistType member, UnionType union)
    {
        return UnionStorage.Members(union).Single(entry => ReferenceEquals(entry.Member, member)).Tag;
    }

    private static UnionType Union(params IMistType[] constituents)
    {
        return new UnionType(UnionType.NormalizeConstituents(constituents));
    }

    private static IMistType Borrowed(IMistType type)
    {
        return QualifiedType.Create(type, OwnershipKind.Borrowed);
    }

    private static ClassType Declared(string name, string @namespace, string? runtimeType = null)
    {
        return new ClassType(name, @namespace, new Scope(null), null, null) { ClrMetadataName = runtimeType };
    }
}