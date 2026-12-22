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

    private static IMistType Borrowed(IMistType type)
    {
        return QualifiedType.Create(type, OwnershipKind.Borrowed);
    }

    private static ClassType Declared(string name, string @namespace)
    {
        return new ClassType(name, @namespace, new Scope(null), null, null);
    }
}