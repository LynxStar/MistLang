using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class NestedStructClosingTestTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnknownSlotOfANestedStructAdmitsEveryRefinement(bool derives)
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        ring.BaseType = derives ? HandBuiltModel.Struct("Root") : null;
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("x is Probe.Outer.Ringǀ", Asked(ring, UnknownType.Instance, null));
        Assert.Matches(@"^\(x is Probe\.Outer\.Ringǀ (__e\d+) && \(\1\.ǀAs<Anchor_Integral_Min_Max>\(\) is var r\)\)$", Asked(ring, UnknownType.Instance, "r"));
        Assert.Equal("x is Probe.Outer.Ringǀ { __N: 3 }", Asked(ring, slots.Literal(3), null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheInterfaceIsDeclaredBesideAStruct(bool isNested)
    {
        var ring = Ring(new Scope(null), isNested ? HandBuiltModel.Class("Outer") : null);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var writer = new CSharpWriter();

        ValueRouteEmitter.EmitView(ring, "public ", writer);

        Assert.Contains("public interface Ringǀ", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("struct", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AUnionHoldsANestedStructAtItsOwnTypeAndIsTestedByIt()
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        var three = slots.Closed(ring, slots.Literal(3));
        var union = new UnionType([three, slots.Refinements.String]);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var carrier = new CSharpWriter();

        UnionCarrierEmitter.Emit(UnionCarrierNames.CarrierName(union), union, new Dictionary<string, UnionType>(), carrier);

        Assert.Contains("operator Union_Ring_1_Int32_String(Probe.Outer.Ring<Const_3> value)", carrier.ToString(), StringComparison.Ordinal);
        Assert.Contains("_value is Probe.Outer.Ring<Const_3> { __N: 3 } matched", carrier.ToString(), StringComparison.Ordinal);
        Assert.Contains("is Probe.Outer.Ring<Const_3> { __N: 3 } r", Asked(ring, slots.Literal(3), "r", union), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "_value is Probe.Ring<Anchor_Integral_Min_Max> { __N: 3 } matched")]
    [InlineData(true, "_value is System.ValueTuple<Probe.Ring<Anchor_Integral_Min_Max>, int> { Item1: { __N: 3 } } matched")]
    public void AUnionHoldsATopLevelStructAtItsWholeDomainAndIsTestedByIt(bool inTuple, string tested)
    {
        var ring = Ring(new Scope(null), null);
        IMistType three = slots.Closed(ring, slots.Literal(3));
        var union = new UnionType([inTuple ? new TupleType([three, slots.Int]) : three, slots.Refinements.String]);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var carrier = new CSharpWriter();

        UnionCarrierEmitter.Emit(UnionCarrierNames.CarrierName(union), union, new Dictionary<string, UnionType>(), carrier);

        Assert.Contains(tested, carrier.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownSlotTestedOnAUnionHoldingOneClosingNamesTheInterfaceOfItsEntry()
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        var union = new UnionType([slots.Closed(ring, slots.Literal(3)), slots.Refinements.String]);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("x.AsRing_1_Int32OrNull is Probe.Outer.Ringǀ", Asked(ring, UnknownType.Instance, null, union));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnUnknownSlotTestedOnAUnionHoldingTwoClosingsAsksTheObjectTheUnionHolds(bool isNested)
    {
        var ring = Ring(new Scope(null), isNested ? HandBuiltModel.Class("Outer") : null);
        var (three, open) = (slots.Closed(ring, slots.Literal(3)), slots.Closed(ring, UnknownType.Instance));
        var union = new UnionType([three, slots.Closed(ring, slots.Literal(4)), slots.Refinements.String]);
        using var anchors = SlotAnchors.Enter([]);
        using var routes = isNested ? SlotRoutes.Enter(ring.TypeParametersList) : null;

        Assert.True(UnionStorage.AsksObject(union, open));
        Assert.False(UnionStorage.AsksObject(union, three));
        Assert.False(UnionStorage.AsksObject(new UnionType([three, slots.Refinements.String]), open));
        Assert.StartsWith("x.Payload is ", Asked(ring, UnknownType.Instance, null, union), StringComparison.Ordinal);
        Assert.StartsWith("(x.Payload is ", PropertyPatternEmissionTests.Emit(new AsExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(union, "x"), open, AsConversionKind.UnionExtraction, three, open)), StringComparison.Ordinal);
    }

    [Fact]
    public void ATupleHoldingAStructWhoseSlotIsNotALiteralAsksTheObjectForItsOwnType()
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var open = new TupleType([slots.Closed(ring, UnknownType.Instance), slots.Int]);
        var asks = @"MistǀUnknownClosing\.Is\((__e\d+), typeof\(System\.ValueTuple<Probe\.Outer\.Ring<MistǀUnknownClosing\.AnyIntegral>, MistǀUnknownClosing\.Exactly<int>>\)\)"
            + @" \? \(\(Probe\.Outer\.Ring<Anchor_Integral_Min_Max>, int\)\?\)\(.*Ringǀ\).*\1\)\[0\]\)\.ǀAs<Anchor_Integral_Min_Max>\(\), .*\1\)\[1\]\)\) : null\) is ";

        Assert.Matches(asks + @"\(Probe\.Outer\.Ring<Anchor_Integral_Min_Max>, int\)", Emit(Elements(open), UnknownType.Instance));
        Assert.Matches(@"!\(.*" + asks, Emit(new NegatedPattern(HandBuiltModel.Node(), UnknownType.Instance, Elements(open)), UnknownType.Instance));
        Assert.Matches(asks + @"\{ \} t", Emit(new TypeTestPattern(HandBuiltModel.Node(), open, new LocalVariable("t", open)), UnknownType.Instance));
        Assert.Matches(asks + @"\{ \} __as\d+", PropertyPatternEmissionTests.Emit(new AsExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), open, AsConversionKind.Narrowing, null, open)));
        Assert.DoesNotContain("UnknownClosing", Emit(Elements(open), open), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATupleHoldingAStructClosedWithALiteralAsksTheObjectForItsOwnTypeAndComparesTheSlot(bool isNested)
    {
        var ring = Ring(new Scope(null), isNested ? HandBuiltModel.Class("Outer") : null);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var pair = new TupleType([slots.Closed(ring, slots.Literal(3)), slots.Int]);
        var asks = @"MistǀUnknownClosing\.Is\((__e\d+), typeof\(System\.ValueTuple<Probe\.(Outer\.)?Ring<MistǀUnknownClosing\.AnyIntegral>, .* : null\) is ";

        Assert.Matches(asks + @"\(.*\{ __N: 3 \}", Emit(Elements(pair), UnknownType.Instance));
        Assert.Matches((isNested ? asks + @"\{ \} t && t is " : @"^\(x is System\.ValueTuple<Probe\.Ring<Anchor_Integral_Min_Max>, int> ") + @"\{ Item1: \{ __N: 3 \} \}", Emit(new TypeTestPattern(HandBuiltModel.Node(), pair, new LocalVariable("t", pair)), UnknownType.Instance));
        Assert.DoesNotContain("UnknownClosing", Emit(Elements(pair), pair), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnElementHoldingOneClosingIsTestedThroughTheInterfaceOfItsStruct(bool isUnion)
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        var (three, open) = (slots.Closed(ring, slots.Literal(3)), slots.Closed(ring, UnknownType.Instance));
        var union = isUnion ? new UnionType([three, slots.Refinements.String]) : null;
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);

        string asked(IMistType tested)
        {
            return Emit(Elements(new TypeTestPattern(HandBuiltModel.Node(), tested, null, union is null ? null : three) { UnionInput = union }, tested), new TupleType([union ?? (IMistType)three, slots.Int]));
        }

        Assert.Equal(isUnion ? "x is ({ AsRing_1_Int32OrNull: Probe.Outer.Ringǀ }, int)" : "x is (Probe.Outer.Ringǀ, int)", asked(open));
        Assert.Contains("Probe.Outer.Ring<Const_3>", asked(three), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnObjectHeldInATupleOrAListIsAskedForItsOwnTupleType(bool isOptional)
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var open = new TupleType([slots.Closed(ring, UnknownType.Instance), slots.Int]);
        IMistType held = isOptional ? SizedSequenceTypes.OptionalOf(UnknownType.Instance) : UnknownType.Instance;
        var pair = new TupleType([held, slots.Int]);
        var asks = @"MistǀUnknownClosing\.Is\((__e\d+), typeof\(System\.ValueTuple<Probe\.Outer\.Ring<MistǀUnknownClosing\.AnyIntegral>";
        Pattern whole = new TypeTestPattern(HandBuiltModel.Node(), open, new LocalVariable("t", open));

        foreach(var tested in new[] { whole, Elements(open) })
        {
            Assert.Matches(@"^\(x is \(\{ \} (__e\d+), int\) && .*" + asks, Emit(Elements(tested, held), pair));
            Assert.Matches(@"^\(x is \[\{ \} (__e\d+)\] && .*" + asks,
                Emit(new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(tested, IsSlice: false, held)], slots.Array), slots.Array));
        }

        Assert.Matches("!.*" + asks, Emit(new NegatedPattern(HandBuiltModel.Node(), pair, Elements(Elements(open), held)), pair));
        Assert.Matches("!.*" + asks, Emit(Elements(new NegatedPattern(HandBuiltModel.Node(), held, Elements(open)), held), pair));
    }

    [Fact]
    public void ATupleHoldingAStructReadThroughItsNominalBaseAsksForAnElementThatImplementsTheBase()
    {
        var top = Ring(new Scope(null), outer: null);
        var open = new TupleType([slots.Closed(top, UnknownType.Instance), slots.Int]);
        using var bases = SlotBases.Enter([top], []);

        Assert.Matches(@"MistǀUnknownClosing\.Is\((__e\d+), typeof\(System\.ValueTuple<MistǀUnknownClosing\.Implementing<Probe\.Ringǀ1ǀAny>, MistǀUnknownClosing\.Exactly<int>>\)\)"
            + @" \? \(\(Probe\.Ringǀ1ǀAny, int\)\?\)\(\(\(Probe\.Ringǀ1ǀAny\).*\1\)\[0\]\), ", Emit(Elements(open), UnknownType.Instance));

        var runtime = new CSharpWriter();
        UnknownClosings.Emit(runtime);

        Assert.Contains("typeof(Implementing<>) ? asked.GetGenericArguments()[0].IsAssignableFrom(held)", runtime.ToString(), StringComparison.Ordinal);
        Assert.Contains("public readonly struct Implementing<T>;", runtime.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void WhatIsConjoinedAfterTheTestReadsTheStructUnderANegationAndBesideASiblingOfTheUnion()
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        var x = new Field("X", slots.Int, default, default);
        ring.FieldsList.Add(x);
        var shown = new DeclarationFragments().Abstract("IShow");
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Matches(@"!\(\((__e\d+) is Probe\.Outer\.Ringǀ \{ __N: 3 \} (__e\d+) && \(\2\.ǀAs<Const_3>\(\) is var (__e\d+)\) && \(\3 is \{ X: ",
            Emit(new NegatedPattern(HandBuiltModel.Node(), UnknownType.Instance, Conjoined(ring, x, constituent: null)), UnknownType.Instance));
        Assert.Matches(@"OrNull: Probe\.Outer\.Ringǀ \{ __N: 3 \} (__e\d+) \} && \(\1\.ǀAs<Const_3>\(\) is var (__e\d+)\) && \(\2 is \{ X: ",
            Emit(Conjoined(ring, x, shown), new UnionType([shown, slots.Refinements.String])));
    }

    [Theory]
    [InlineData(1, true, "Ringǀ")]
    [InlineData(2, true, "Ringǀ2")]
    [InlineData(1, false, "Ringǀ")]
    [InlineData(2, false, "Ringǀ2")]
    public void TheInterfaceIsNamedForTheNumberOfSlotsSoStructsOfOneNameDeclareTheirOwn(int count, bool isNested, string expected)
    {
        var ring = Ring(new Scope(null), isNested ? HandBuiltModel.Class("Outer") : null);
        if(count == 2)
        {
            ring.TypeParametersList.Add(new TypeParameter("M", 1, ring.Scope, ring) { IsDependent = true, Domain = (MistType)slots.Int });
        }

        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var closing = slots.Closed(ring, [.. ring.TypeParametersList.Select(_ => slots.Literal(3))]);

        Assert.Equal(expected, SlotAnchors.ViewDeclared(ring));
        Assert.Equal($"Probe.{(isNested ? "Outer." : "")}{expected}", TypeNameEmitter.EmitView(closing));
    }

    [Fact]
    public void AStructNestedInARoutedGenericIsTestedThroughAnInterfaceThatAlsoCarriesTheEnclosingSlot()
    {
        var outer = HandBuiltSlots.Generic(HandBuiltModel.Class("Outer<>"), "M", slots.Int);
        var ring = Ring(new Scope(null), outer);
        using var routes = SlotRoutes.Enter([.. outer.TypeParametersList, .. ring.TypeParametersList]);
        using var anchors = SlotAnchors.Enter([]);
        var view = new CSharpWriter();
        var members = new CSharpWriter();

        ValueRouteEmitter.EmitView(ring, "public ", view);
        _ = ValueRouteEmitter.EmitMembers(ring, [], [], members, new DiagnosticBag());

        Assert.Contains("int __M { get; }", view.ToString(), StringComparison.Ordinal);
        Assert.Contains("readonly int Ringǀ.__M => __M;", members.ToString(), StringComparison.Ordinal);
        Assert.Matches(@"^\(x is Probe\.Outer\.Ringǀ \{ __N: 3 \} (__e\d+) && \(\1\.ǀAs<Const_3>\(\) is var (__e\d+)\) && \2\.__M == __M\)$", Asked(ring, slots.Literal(3), null));
    }

    [Fact]
    public void AVariadicStructNestedInAClassIsTestedThroughTheInterfaceOfItsWidth()
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        using var routes = SlotRoutes.Enter([.. ring.TypeParametersList]);
        using var anchors = SlotAnchors.Enter([]);
        ring.TypeParametersList.Add(new TypeParameter("TArgs", 1, ring.Scope, ring) { PackKind = TypePackKind.Unbracketed });
        var closing = slots.Closed(ring, slots.Literal(3), new LiftedType(HandBuiltModel.Class("Type"), new TypePackValue([slots.Int, slots.Refinements.String])));

        Assert.Equal("x is Probe.Outer.Ring_2ǀ<int, string> { __N: 3 }", Emit(new TypeTestPattern(HandBuiltModel.Node(), closing, null), UnknownType.Instance));
    }

    [Fact]
    public void TheInterfaceIsNamedInTheClosingThatHoldsTheStruct()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        var ring = Ring(new Scope(null), outer);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("Probe.Outer<int>.Ringǀ", TypeNameEmitter.EmitView(new ConstructedType(ring, [slots.Literal(3)], slots.Closed(outer, slots.Int))));
    }

    [Fact]
    public void ACopyOfTheEnclosingGenericDeclaresTheInterfaceOfAStructNestedInIt()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        var ring = Ring(new Scope(null), outer);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);

        using(TypeEmitter.Specializing(slots.Closed(outer, slots.Int)))
        {
            Assert.True(SlotAnchors.DeclaresView(ring));
        }

        using var unrelated = TypeEmitter.Specializing(slots.Closed(Ring(new Scope(null), null), slots.Literal(3)));
        Assert.False(SlotAnchors.DeclaresView(ring));
    }

    private StructType Ring(Scope scope, MistType? outer)
    {
        return (StructType)HandBuiltSlots.Generic(new StructType("Ring<>", "Probe", scope, outer, null), "N", slots.Int);
    }

    private static TuplePattern Elements(TupleType tested)
    {
        return new TuplePattern(HandBuiltModel.Node(), [.. tested.ElementTypes.Select(element => new TypeTestPattern(HandBuiltModel.Node(), element, null))], tested, tested, binding: null);
    }

    private TuplePattern Elements(Pattern first, IMistType held)
    {
        var pair = new TupleType([held, slots.Int]);
        return new TuplePattern(HandBuiltModel.Node(), [first, new TypeTestPattern(HandBuiltModel.Node(), slots.Int, null)], pair, testedType: null, binding: null);
    }

    private ConjunctionPattern Conjoined(StructType ring, Field read, IMistType? constituent)
    {
        var three = slots.Closed(ring, slots.Literal(3));
        var member = new PropertySubpattern(HandBuiltModel.Node(), read.Name, new CatchAllPattern(HandBuiltModel.Node(), read.Type, null), read.Type, new FieldResult(read, three, []));
        return new ConjunctionPattern(HandBuiltModel.Node(), three,
            [new TypeTestPattern(HandBuiltModel.Node(), three, null, constituent), new PropertyPattern(HandBuiltModel.Node(), three, [member])]);
    }

    private string Emit(Pattern pattern, IMistType subject)
    {
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "x"), pattern, slots.Refinements.Bool));
    }

    private string Asked(StructType ring, IMistType argument, string? bound, IMistType? subject = null)
    {
        var asked = slots.Closed(ring, argument);
        var binding = bound is null ? null : new LocalVariable(bound, asked);
        return Emit(new TypeTestPattern(HandBuiltModel.Node(), asked, binding, subject is null ? null : asked) { UnionInput = subject as UnionType }, subject ?? UnknownType.Instance);
    }
}