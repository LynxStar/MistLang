using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The members <see cref="InheritedSlots"/> gives a flattened struct for its ancestors' value-routed slots, and
/// where <see cref="SlotReach.OfInherited"/> sends an absorbed member's read of one.
/// </summary>
[Trait("Tier", "1")]
public sealed class InheritedSlotDecisionTests
{
    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void AStructPassingItsSlotToItsBaseCarriesItOnceAndTheBaseMembersReadIt()
    {
        var baseType = Struct("Base<>", "N");
        var outer = Struct("Outer<>", "N");
        outer.BaseType = slots.Closed(baseType, outer.TypeParametersList[0]);
        using var routes = SlotRoutes.Enter([baseType.TypeParametersList[0], outer.TypeParametersList[0]]);

        var inherited = InheritedSlots.Of(outer, new DiagnosticBag());

        Assert.Equal([new InheritedSlot(baseType.TypeParametersList[0], "__N", "__N", Written: false)], inherited);
        Assert.Null(SlotReach.OfInherited(inherited));
        Assert.Equal("__N", SlotReach.Read(baseType.TypeParametersList[0]));
    }

    [Fact]
    public void AChainOfThreePassingOneSlotDownCarriesItOnce()
    {
        var a = Struct("A<>", "N");
        var b = Struct("B<>", "N");
        var c = Struct("C<>", "N");
        b.BaseType = slots.Closed(a, b.TypeParametersList[0]);
        c.BaseType = slots.Closed(b, c.TypeParametersList[0]);
        using var routes = SlotRoutes.Enter([a.TypeParametersList[0], b.TypeParametersList[0], c.TypeParametersList[0]]);

        var inherited = InheritedSlots.Of(c, new DiagnosticBag());

        Assert.Equal(
            [
                new InheritedSlot(a.TypeParametersList[0], "__N", "__N", Written: false),
                new InheritedSlot(b.TypeParametersList[0], "__N", "__N", Written: false),
            ],
            inherited);
    }

    [Fact]
    public void ABaseSlotOfAnotherNameIsAnsweredUnderItsOwnName()
    {
        var baseType = Struct("Base<>", "M");
        var outer = Struct("Outer<>", "N");
        outer.BaseType = slots.Closed(baseType, outer.TypeParametersList[0]);
        using var routes = SlotRoutes.Enter([baseType.TypeParametersList[0], outer.TypeParametersList[0]]);

        var inherited = InheritedSlots.Of(outer, new DiagnosticBag());

        Assert.Equal([new InheritedSlot(baseType.TypeParametersList[0], "__M", "__N", Written: true)], inherited);
        Assert.Null(SlotReach.OfInherited(inherited));
    }

    [Fact]
    public void ABaseSlotWhoseNameHoldsAnotherValueTakesAFreshNameThatOnlyTheBaseReadsFind()
    {
        var baseType = Struct("Base<>", "N");
        var outer = Struct("Outer<>", "N");
        outer.BaseType = slots.Closed(baseType, slots.Literal(5));
        var baseN = baseType.TypeParametersList[0];
        var outerN = outer.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([baseN, outerN]);

        var inherited = InheritedSlots.Of(outer, new DiagnosticBag());

        Assert.Equal([new InheritedSlot(baseN, "__Nǀ0", "5", Written: true)], inherited);

        using(SlotReach.OfInherited(inherited))
        {
            Assert.Equal("__Nǀ0", SlotReach.Read(baseN));
            Assert.Equal("__N", SlotReach.Read(outerN));
        }

        Assert.Equal("__N", SlotReach.Read(baseN));
    }

    [Fact]
    public void SlotsPassedToTheBaseInSwappedOrderEachReadTheOther()
    {
        var baseType = Struct("Base<,>", "N", "M");
        var outer = Struct("Outer<,>", "N", "M");
        outer.BaseType = slots.Closed(baseType, outer.TypeParametersList[1], outer.TypeParametersList[0]);
        using var routes = SlotRoutes.Enter([.. baseType.TypeParametersList, .. outer.TypeParametersList]);

        var inherited = InheritedSlots.Of(outer, new DiagnosticBag());

        Assert.Equal(
            [
                new InheritedSlot(baseType.TypeParametersList[0], "__Nǀ0", "__M", Written: true),
                new InheritedSlot(baseType.TypeParametersList[1], "__Mǀ0", "__N", Written: true),
            ],
            inherited);
    }

    [Fact]
    public void AncestorsAgreeingOnAValueShareOneMemberAndDisagreeingOnesTakeTheNextFreeName()
    {
        var first = slots.Dependent("N");
        var second = slots.Dependent("N");
        var third = slots.Dependent("N");

        var inherited = InheritedSlots.Plan(["__N"], [(first, "5"), (second, "5"), (third, "6")]);

        Assert.Equal(
            [
                new InheritedSlot(first, "__Nǀ0", "5", Written: true),
                new InheritedSlot(second, "__Nǀ0", "5", Written: false),
                new InheritedSlot(third, "__Nǀ1", "6", Written: true),
            ],
            inherited);
    }

    private StructType Struct(string name, params string[] parameters)
    {
        var type = HandBuiltModel.Struct(name);

        for(var ordinal = 0; ordinal < parameters.Length; ordinal++)
        {
            type.TypeParametersList.Add(new TypeParameter(parameters[ordinal], ordinal, type.Scope, type) { IsDependent = true, Domain = (MistType)slots.Int });
        }

        return type;
    }
}