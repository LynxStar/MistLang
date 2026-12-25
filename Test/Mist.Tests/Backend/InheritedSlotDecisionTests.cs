using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The members <see cref="InheritedSlots"/> gives a flattened struct for its ancestors' value-routed slots, and where an
/// absorbed member reads them.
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
    public void AnExtraDerivedSlotDoesNotDuplicateTheSlotPassedToTheBase()
    {
        var baseType = Struct("Base<>", "N");
        var outer = Struct("Outer<,>", "M", "N");
        var baseN = baseType.TypeParametersList[0];
        var outerN = outer.TypeParametersList[1];
        outer.BaseType = slots.Closed(baseType, outerN);
        using var routes = SlotRoutes.Enter([baseN, .. outer.TypeParametersList]);

        var inherited = InheritedSlots.Of(outer, new DiagnosticBag());

        Assert.Equal([new InheritedSlot(baseN, "__N", "__N", Written: false)], inherited);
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

    [Theory]
    [InlineData(false, "__M", "@this.Value.__M")]
    [InlineData(true, "__Mǀ0", "@this.Value.__Mǀ0")]
    public void AnAbsorbedMemberHoldingItsStructInACellReadsTheBaseSlotThroughTheCell(bool renamed, string bare, string carried)
    {
        var baseType = Struct("Base<>", "M");
        var outer = Struct("Outer<>", renamed ? "M" : "N");
        outer.BaseType = slots.Closed(baseType, renamed ? slots.Literal(5) : outer.TypeParametersList[0]);
        var baseM = baseType.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([baseM, outer.TypeParametersList[0]]);
        using var inherited = SlotReach.OfInherited(InheritedSlots.Of(outer, new DiagnosticBag()));

        Assert.Equal(bare, SlotReach.Read(baseM));

        using(ReceiverSpelling.Enter(RespelledGroups.OpenOwner(outer), qualifiesEveryMember: true, hasCell: true))
        {
            Assert.Equal(carried, SlotReach.Read(baseM));
            Assert.Equal($"@this.Value.__{outer.TypeParametersList[0].Name}", SlotReach.Read(outer.TypeParametersList[0]));
        }
    }

    [Fact]
    public void AStructAnswersAnAncestorsWitnessWithTheClosingItAbsorbsItAt()
    {
        var baseType = Struct("Base<>");
        var baseT = Ordinary(baseType);
        var plain = Struct("Lone");
        plain.BaseType = slots.Closed(baseType, slots.Int);
        var outer = Struct("Outer<>");
        var outerT = Ordinary(outer);
        outer.BaseType = slots.Closed(baseType, slots.Closed(slots.Array, outerT, slots.Literal(3)));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([baseT, outerT], sizedParameters: [baseT, outerT], plainParameters: [baseT, outerT]);

        Assert.Equal([new InheritedSlot(baseT, "__closing_T", "MistClosing<int>.Plain", Written: true) { Witnessed = slots.Int }], InheritedSlots.Of(plain, new DiagnosticBag()));

        var renamed = Assert.Single(InheritedSlots.Of(outer, new DiagnosticBag()));

        Assert.Equal(("__closing_T\u01C00", true), (renamed.Name, renamed.Written));
        Assert.Contains("[..__closing_T.Lengths, (int)(3)]", renamed.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructDeclaresAWitnessOfItsBasesEnclosingTypeOnlyWhereItCarriesNoneOfItsOwn(bool shared)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var y = Ordinary(holder);
        var other = HandBuiltModel.Class("Other<>");
        var z = Ordinary(other);
        var basis = new StructType("Basis", "Probe", holder.Scope, holder, null);
        var sub = new StructType("Sub", "Probe", new Scope(null), shared ? holder : other, null)
        {
            BaseType = new ConstructedType(basis, [], new ConstructedType(holder, [new TupleType([shared ? y : z, slots.Int])])),
        };
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([y, z]);
        var writer = new CSharpWriter();
        var inherited = InheritedSlots.Of(sub, new DiagnosticBag());

        _ = ValueRouteEmitter.EmitMembers(sub, inherited, [], writer, new DiagnosticBag());

        Assert.Equal(shared ? 0 : 1, inherited.Count);
        Assert.Equal(!shared, writer.ToString().Contains("internal readonly MistClosing<(T, int)> __closing_Tǀ0 => ", StringComparison.Ordinal));
    }

    [Fact]
    public void AStructNestedBesideItsBaseCarriesTheEnclosingSlotOnceAndTheBasesOwnSlotApart()
    {
        var (holder, basis, derived) = Nested();
        var m = Dependent(basis, "M");
        var q = Dependent(derived, "Q");
        derived.BaseType = slots.Closed(basis, q);
        var n = holder.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([n, m, q]);

        var inherited = InheritedSlots.Of(derived, new DiagnosticBag());

        Assert.Equal([new InheritedSlot(n, "__N", "__N", Written: false), new InheritedSlot(m, "__M", "__Q", Written: true)], inherited);
        Assert.Null(SlotReach.OfInherited(inherited));
    }

    [Fact]
    public void OneParameterCarriedWithTwoValuesIsReadByEachBodyAsItsOwnClosingGivesIt()
    {
        var (holder, basis, derived) = Nested();
        var n = holder.TypeParametersList[0];
        var m = Dependent(basis, "M");
        var closing = new ConstructedType(basis, [n], slots.Closed(holder, slots.Literal(7)));
        derived.BaseType = closing;
        using var routes = SlotRoutes.Enter([n, m]);

        var inherited = InheritedSlots.Of(derived, new DiagnosticBag());

        Assert.Equal([new InheritedSlot(n, "__N\u01C00", "7", Written: true) { Contested = true }, new InheritedSlot(m, "__M", "__N", Written: true)], inherited);

        using var reach = SlotReach.OfInherited(inherited);
        Assert.Equal("__N", SlotReach.Read(n));

        using(TypeEmitter.Substituting([closing]))
        {
            Assert.Equal("((int)(7))", SlotReach.Read(n));
            Assert.Equal("__N", SlotReach.Read(n.Settled));
        }

        using(SlotReach.OfInheritedStatics(inherited))
        {
            Assert.Equal("__N", SlotReach.Read(n));

            using(TypeEmitter.Substituting([closing]))
            {
                Assert.Equal("((int)(7))", SlotReach.Read(n));
            }
        }
    }

    [Fact]
    public void AnAbsorbedStaticCannotReadTheStructsOwnValueOfAParameterBothCarry()
    {
        var (holder, basis, derived) = Nested();
        var n = holder.TypeParametersList[0];
        derived.BaseType = new ConstructedType(basis, [], slots.Closed(holder, slots.Literal(7)));
        using var routes = SlotRoutes.Enter([n]);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics, new BodyTypeTypeDeclarationNode());
        using var inherited = SlotReach.OfInherited(InheritedSlots.Of(derived, diagnostics));
        using var absorbed = SlotReach.OfAbsorbedStatic(Static("S", basis), derived);

        Assert.Equal("__N", SlotReach.Read(n));
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal("default", SlotReach.Read(n.Settled));
        Assert.Equal("MIST0499", Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AnAbsorbedStaticReadsTheParameterItIsGivenRatherThanTheRenamedMember()
    {
        var baseType = Struct("Base<>", "N");
        var outer = Struct("Outer<>", "N");
        outer.BaseType = slots.Closed(baseType, slots.Literal(5));
        var baseN = baseType.TypeParametersList[0];
        var outerN = outer.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([baseN, outerN]);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics, new BodyTypeTypeDeclarationNode());

        var inherited = InheritedSlots.Of(outer, diagnostics);

        using(SlotReach.OfInherited(inherited))
        {
            using(SlotReach.OfAbsorbedStatic(Static("S", baseType), outer))
            {
                Assert.Equal("__N", SlotReach.Read(baseN));
                Assert.Equal("default", SlotReach.Read(outerN));
            }

            Assert.Null(SlotReach.OfAbsorbedStatic(Static("Mine", outer), outer));
            Assert.Null(SlotReach.OfAbsorbedStatic(new Method("Size", slots.Int, [], default) { DeclaringType = baseType }, outer));
            Assert.Equal("__Nǀ0", SlotReach.Read(baseN));
        }

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0499", refusal.Number.Value);
        Assert.Contains("'N' of 'Outer' cannot be read in the static 'S' absorbed from 'Base'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedStaticReadsTheStructsSlotsItsBaseIsClosedWithFromTheParametersHoldingThem()
    {
        var baseType = Struct("Base<,>", "N", "M");
        var outer = Struct("Outer<,>", "N", "M");
        outer.BaseType = slots.Closed(baseType, outer.TypeParametersList[1], outer.TypeParametersList[0]);
        using var routes = SlotRoutes.Enter([.. baseType.TypeParametersList, .. outer.TypeParametersList]);

        using(SlotReach.OfInherited(InheritedSlots.Of(outer, new DiagnosticBag())))
        using(SlotReach.OfAbsorbedStatic(Static("S", baseType), outer))
        {
            Assert.Equal("__N", SlotReach.Read(baseType.TypeParametersList[0]));
            Assert.Equal("__M", SlotReach.Read(baseType.TypeParametersList[1]));
            Assert.Equal("__M", SlotReach.Read(outer.TypeParametersList[0]));
            Assert.Equal("__N", SlotReach.Read(outer.TypeParametersList[1]));
        }
    }

    [Fact]
    public void TheStaticStorageOfAStructReadsEachInheritedSlotsValue()
    {
        var a = Struct("A<>", "N");
        var b = Struct("B<>", "M");
        var outer = Struct("Outer<>", "N");
        b.BaseType = slots.Closed(a, slots.Literal(5));
        outer.BaseType = slots.Closed(b, outer.TypeParametersList[0]);
        using var routes = SlotRoutes.Enter([a.TypeParametersList[0], b.TypeParametersList[0], outer.TypeParametersList[0]]);

        var inherited = InheritedSlots.Of(outer, new DiagnosticBag());

        using(SlotReach.OfInherited(inherited))
        using(SlotReach.OfInheritedStatics(inherited))
        {
            Assert.Equal("5", SlotReach.Read(a.TypeParametersList[0]));
            Assert.Equal("__N", SlotReach.Read(b.TypeParametersList[0]));
            Assert.Equal("__N", SlotReach.Read(outer.TypeParametersList[0]));
        }

        Assert.Null(SlotReach.OfInheritedStatics([]));
    }

    private Method Static(string name, MemberType declaring)
    {
        return new Method(name, slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = declaring };
    }

    private (ClassType Holder, StructType Basis, StructType Derived) Nested()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        _ = Dependent(holder, "N");
        return (holder, new StructType("Basis", "Probe", new Scope(holder.Scope), holder, null), new StructType("Derived", "Probe", new Scope(holder.Scope), holder, null));
    }

    private TypeParameter Dependent(MemberType type, string name)
    {
        var parameter = new TypeParameter(name, type.TypeParametersList.Count, type.Scope, type) { IsDependent = true, Domain = (MistType)slots.Int };
        type.TypeParametersList.Add(parameter);
        return parameter;
    }

    private static TypeParameter Ordinary(MemberType type)
    {
        var parameter = new TypeParameter("T", 0, type.Scope, type);
        type.TypeParametersList.Add(parameter);
        return parameter;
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