using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SlotAnchorEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType cell;
    private readonly TypeParameter n;

    public SlotAnchorEmissionTests()
    {
        cell = Cell(slots, out n);
    }

    [Theory]
    [InlineData("literal", "Const_7", "7")]
    [InlineData("11 to 29", "Anchor_Integral_11_29", "11")]
    [InlineData("-9 to -3", "Anchor_Integral_Neg9_Neg3", "-3")]
    [InlineData("0 to 4", "Anchor_Integral_0_4", "0")]
    [InlineData("5 alone", "Const_5", "5")]
    [InlineData("1 to 3 or above 6", "Anchor_Integral_1_3_or_7_Max", "1")]
    [InlineData("unknown", "Anchor_Integral_Min_Max", "0")]
    public void EachRefinementIsItsOwnCarrierWhoseValueIsTheMemberNearestZero(string written, string carrier, string anchor)
    {
        var refinements = new SlotRefinements();
        var argument = Argument(written, refinements);
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);
        using var anchors = SlotAnchors.Enter([]);
        var writer = new CSharpWriter();

        Assert.Equal(carrier, SlotAnchors.Carrier(n, argument));
        Assert.Equal($"Probe.Cell<{carrier}>", TypeNameEmitter.Emit(slots.Closed(cell, argument)));
        Assert.True(SlotAnchors.Used);
        SlotAnchors.Emit(writer);

        Assert.Equal(
            $"public readonly struct {carrier} : IConstIntegral {{ public static System.Int128 Value => {anchor}; }}",
            writer.ToString().Trim());
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, " && (bool)(((dynamic)__e1).__M == 3)")]
    public void ATestHoldingAnUnknownArgumentAsksTheObjectWhateverItsAnchorIs(bool literal, string compared)
    {
        var grid = Grid(out var slot, "T");
        var asked = slots.Closed(grid, UnknownType.Instance, literal ? slots.Literal(3) : UnknownType.Instance);
        using var routes = SlotRoutes.Enter([slot]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal(
            $"(x is object __e1 && MistǀUnknownClosing.Is(__e1, typeof(Probe.Grid<object, MistǀUnknownClosing.AnyIntegral>)){compared})",
            Asked(asked));
    }

    [Theory]
    [InlineData(1, "", "ǀ")]
    [InlineData(2, ", Const_5", "ǀ2")]
    public void AVariadicStructIsNamedWithItsAnchorsAndTestedAtTheViewItsSpecializationDeclares(int count, string second, string view)
    {
        var family = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Row<,>"), "N", slots.Int);
        if(count == 2)
        {
            family.TypeParametersList.Add(new TypeParameter("M", 1, family.Scope, family) { IsDependent = true, Domain = (MistType)slots.Int });
        }

        var pack = new TypeParameter("TArgs", count, family.Scope, family) { PackKind = TypePackKind.Unbracketed };
        using var routes = SlotRoutes.Enter([.. family.TypeParametersList]);
        using var anchors = SlotAnchors.Enter([]);
        family.TypeParametersList.Add(pack);

        Assert.Equal($"Probe.Row_1<Const_7{second}, int>", TypeNameEmitter.Emit(closed(slots.Literal(7))));
        Assert.Equal($"Probe.Row_1<Anchor_Integral_Min_Max{second}, int>", TypeNameEmitter.Emit(closed(UnknownType.Instance)));
        Assert.StartsWith($"x is Probe.Row_1{view}<int>", Asked(closed(UnknownType.Instance)), StringComparison.Ordinal);

        using var specialization = Monomorph.For([pack], [1])!.Enter();
        Assert.True(SlotAnchors.DeclaresView(family));
        Assert.Equal($"Row_1{view}<T1>", SlotAnchors.ViewDeclared(family));

        ConstructedType closed(IMistType argument)
        {
            var elements = new LiftedType(HandBuiltModel.Class("Type"), new TypePackValue([slots.Int]));
            return slots.Closed(family, count == 2 ? [argument, slots.Literal(5), elements] : [argument, elements]);
        }
    }

    [Fact]
    public void ATestHoldingAnUnknownArgumentBesideASlotTheObjectCannotStateNamesTheView()
    {
        var grid = Grid(out var slot, "T");
        var sized = Grid(out var sizedSlot, "T", "U");
        using var routes = SlotRoutes.Enter([slot, sizedSlot]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.StartsWith(
            "(x is Probe.Gridǀ<dynamic> __e2 && ",
            Asked(slots.Closed(grid, slots.Closed(grid, UnknownType.Instance, slots.Literal(3)), UnknownType.Instance)));
        Assert.StartsWith(
            "(x is Probe.Gridǀ<object, int[]> __e2 && ",
            Asked(slots.Closed(sized, UnknownType.Instance, slots.ArrayOf(slots.Literal(4)), UnknownType.Instance)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATestHoldingAnUnknownArgumentBindsAReencodedCopyOfWhatItAsked(bool conjoined)
    {
        var grid = Grid(out var slot, "T");
        var asked = slots.Closed(grid, UnknownType.Instance, UnknownType.Instance);
        var bound = new LocalVariable("c", asked);
        Pattern pattern = conjoined
            ? new ConjunctionPattern(HandBuiltModel.Node(), asked,
                [new TypeTestPattern(HandBuiltModel.Node(), asked, null), new CatchAllPattern(HandBuiltModel.Node(), asked, bound)])
            : new TypeTestPattern(HandBuiltModel.Node(), asked, bound);
        using var routes = SlotRoutes.Enter([slot]);
        using var anchors = SlotAnchors.Enter([]);

        var emitted = Asked(pattern);

        Assert.Matches(@"^\(x is object (__e\d+)( and var (__e\d+))? && MistǀUnknownClosing\.Is\(\1, typeof\(Probe\.Grid<object, MistǀUnknownClosing\.AnyIntegral>\)\)"
            + @" && \(\(dynamic\)(__e\d+)\)\.ǀAs<Anchor_Integral_Min_Max>\(\) is var c\)$", emitted);
    }

    [Fact]
    public void ABindingTestedAgainstALiteralSlotOfAValueHeldAsUnknownFollowsOnlyBooleanTests()
    {
        var grid = Grid(out var slot, "T");
        var held = slots.Closed(grid, UnknownType.Instance, UnknownType.Instance);
        var asked = slots.Closed(grid, UnknownType.Instance, slots.Literal(3));
        using var routes = SlotRoutes.Enter([slot]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Matches(
            @"is object (__e\d+) && MistǀUnknownClosing\.Is\(\1, [^&]*\) && \(bool\)\(\(\(dynamic\)\1\)\.__M == 3\) && \(\(dynamic\)\1\)\.ǀAs<Const_3>\(\) is var d\)$",
            PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(held, "o"),
                new TypeTestPattern(HandBuiltModel.Node(), asked, new LocalVariable("d", asked)), slots.Refinements.Bool)));
    }

    [Fact]
    public void AnAsHoldingAnUnknownArgumentAsksTheObjectAndAnswersACopyOfIt()
    {
        var grid = Grid(out var slot, "T");
        var asked = slots.Closed(grid, UnknownType.Instance, UnknownType.Instance);
        using var routes = SlotRoutes.Enter([slot]);
        using var anchors = SlotAnchors.Enter([]);

        var emitted = PropertyPatternEmissionTests.Emit(new AsExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), asked, AsConversionKind.Narrowing, null, asked));

        Assert.StartsWith("(x is object __as0 && MistǀUnknownClosing.Is(__as0, ", emitted);
        Assert.Contains(" ? ((dynamic)System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue((object)__as0)) : ", emitted);
    }

    private string Asked(IMistType asked)
    {
        return Asked(new TypeTestPattern(HandBuiltModel.Node(), asked, null));
    }

    private string Asked(Pattern pattern)
    {
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"),
            pattern, slots.Refinements.Bool));
    }

    private StructType Grid(out TypeParameter slot, params string[] names)
    {
        var grid = HandBuiltModel.Struct($"Grid<{new string(',', names.Length)}>");
        grid.TypeParametersList.AddRange(names.Select((name, ordinal) => new TypeParameter(name, ordinal, grid.Scope, grid)));
        slot = new TypeParameter("M", names.Length, grid.Scope, grid) { IsDependent = true, Domain = (MistType)slots.Int };
        grid.TypeParametersList.Add(slot);
        return grid;
    }

    [Fact]
    public void ACarrierTheProgramAlreadyDeclaresIsNotDeclaredAgain()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var anchors = SlotAnchors.Enter(["Const_7"]);
        Assert.Equal("Const_7", SlotAnchors.Carrier(n, slots.Literal(7)));
        Assert.False(SlotAnchors.Used);
    }

    [Fact]
    public void TheSlotIsStoredRelativeToTheAnchorSoAZeroedStructReadsTheAnchor()
    {
        var flag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Flag<>"), "B", slots.Refinements.Bool);
        var letter = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Letter<>"), "C", slots.Refinements.Built.Type("Char"));
        var b = flag.TypeParametersList[0];
        var c = letter.TypeParametersList[0];

        Assert.Equal("unchecked((int)(stored + (int)TN.Value))", SlotAnchors.Decode(n, "stored"));
        Assert.Equal("unchecked((int)(value - (int)TNǀ.Value))", SlotAnchors.Encode(n, "value", "TNǀ"));
        Assert.Equal("(stored ^ TB.Value)", SlotAnchors.Decode(b, "stored"));
        Assert.Equal("(value ^ TB.Value)", SlotAnchors.Encode(b, "value", "TB"));
        Assert.Equal("unchecked((char)(stored + TC.Value))", SlotAnchors.Decode(c, "stored"));
        Assert.Equal("unchecked((char)(value - TC.Value))", SlotAnchors.Encode(c, "value", "TC"));
    }

    [Fact]
    public void TheStructDeclaresItsStoredSlotTheReadThroughTheAnchorAndTheReEncodingCopy()
    {
        using var routes = SlotRoutes.Enter([n]);

        var lines = TypeBody(cell);

        Assert.Contains("public struct Cell<TN> : Cellǀ", lines);
        Assert.Contains("where TN : IConstIntegral", lines);
        Assert.Contains("public readonly int __Nǀ;", lines);
        Assert.Contains("public readonly int __N => unchecked((int)(__Nǀ + (int)TN.Value));", lines);
        Assert.Contains("public readonly Cell<TNǀ> ǀAs<TNǀ>()", lines);
        Assert.Contains("where TNǀ : IConstIntegral", lines);
        Assert.Contains("var copy = this;", lines);
        Assert.Contains("ref var target = ref System.Runtime.CompilerServices.Unsafe.As<Cell<TN>, Cell<TNǀ>>(ref copy);", lines);
        Assert.Contains("System.Runtime.CompilerServices.Unsafe.AsRef(in target.__Nǀ) = unchecked((int)(this.__N - (int)TNǀ.Value));", lines);
        Assert.DoesNotContain(lines, line => line.Contains("GetType", StringComparison.Ordinal) || line.Contains("typeof", StringComparison.Ordinal));
    }

    [Fact]
    public void AValueEnteringAPlaceOfAnotherRefinementIsReEncodedAndOneOfTheSameRefinementIsNot()
    {
        var refinements = new SlotRefinements();
        var range = slots.Closed(cell, Argument("11 to 29", refinements));
        var fifteen = slots.Closed(cell, slots.Literal(15));
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);

        Assert.Equal(
            ["Probe.Cell<Anchor_Integral_11_29> r = c.ǀAs<Anchor_Integral_11_29>();"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("r", range), HandBuiltRefinements.Local(fifteen, "c"))));
        Assert.Equal(
            ["Probe.Cell<Const_15> d = c;"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("d", fifteen), HandBuiltRefinements.Local(fifteen, "c"))));
    }

    [Fact]
    public void ATupleLiteralsElementTypedByTheTupleItInitializesIsReEncodedAndOneOfItsOwnTypeIsNot()
    {
        var refinements = new SlotRefinements();
        var range = slots.Closed(cell, Argument("11 to 29", refinements));
        var fifteen = slots.Closed(cell, slots.Literal(15));
        var interner = slots.Refinements.Built.Interner;
        var retyped = interner.GetOrCreateTupleType([range, slots.Int]);
        var own = interner.GetOrCreateTupleType([fifteen, slots.Int]);
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);

        TupleLiteralExpression literal(IMistType type)
        {
            return new TupleLiteralExpression(HandBuiltModel.Node(), [HandBuiltRefinements.Local(fifteen, "c"), slots.Refinements.Literal(1L)], [null, null], type);
        }

        Assert.Equal(
            ["(Probe.Cell<Anchor_Integral_11_29>, int) t = (c.ǀAs<Anchor_Integral_11_29>(), 1);"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("t", retyped), literal(retyped))));
        Assert.Equal(
            ["(Probe.Cell<Const_15>, int) u = (c, 1);"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("u", own), literal(own))));
    }

    [Fact]
    public void AStructsStaticsAreOneTableWhicheverCarrierReachesThem()
    {
        var counter = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Counter<>"), "N", slots.Int);
        counter.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var k = counter.TypeParametersList[0];
        var hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = counter,
        };
        counter.FieldsList.Add(hits);
        var closing = slots.Closed(counter, slots.Literal(4));
        var through = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closing), "hits", slots.Int, member: new FieldResult(hits, closing, []));
        using var routes = SlotRoutes.Enter([k]);

        var lines = TypeBody(counter);

        Assert.Contains("public static Counter<Anchor_Integral_Min_Max>.__Statics __StaticsOf(int __N)", lines);
        Assert.Contains("return Counter<Anchor_Integral_Min_Max>.__statics.Of(__N);", lines);
        Assert.Equal("Probe.Counter<Const_4>.__StaticsOf(4).hits", Emit(through));
    }

    [Fact]
    public void NarrowingAClosingThatCameBackFromClrCodeChecksItsSlotAndNarrowingTheClosingItselfDoesNot()
    {
        var ring = Ring(slots, out var capacity);
        var capture = slots.Capture(new LocalVariable("k", slots.Int));
        var closing = slots.Closed(ring, capture.Value);
        var crossed = slots.Refinements.Built.Interner.GetOrCreateUnionType([closing, slots.Refinements.Built.Type("Void")]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var kept = Kept((capture, 1, 9));

        Assert.Equal(
            "(got is Probe.Ring r && r.__Capacity >= 1 && r.__Capacity <= 9)",
            Emit(Is(slots, HandBuiltRefinements.Local(crossed, "got"), Tested(closing, "r", capture))));
        Assert.Equal(
            "got is Probe.Ring r",
            Emit(Is(slots, HandBuiltRefinements.Local(closing, "got"), Tested(closing, "r", capture))));
    }

    [Fact]
    public void TheStructConvertsToAndFromTheWholeDomainCarrierThatAValueRoutedClassOrMethodSpellsItWith()
    {
        using var routes = SlotRoutes.Enter([n]);

        var lines = TypeBody(cell);

        Assert.Contains("public static implicit operator Cell<Anchor_Integral_Min_Max>(Cell<TN> value) => value.ǀAs<Anchor_Integral_Min_Max>();", lines);
        Assert.Contains("public static implicit operator Cell<TN>(Cell<Anchor_Integral_Min_Max> value) => value.ǀAs<TN>();", lines);
    }

    [Fact]
    public void ReEncodingAStructReEncodesEachFieldHoldingAClosingOverItsOwnSlotAndNoOther()
    {
        var outer = Outer(out var m);
        using var routes = SlotRoutes.Enter([n, m]);

        var lines = TypeBody(outer);

        Assert.Contains("System.Runtime.CompilerServices.Unsafe.AsRef(in target.__Mǀ) = unchecked((int)(this.__M - (int)TMǀ.Value));", lines);
        Assert.Contains("System.Runtime.CompilerServices.Unsafe.AsRef(in target.inner) = this.inner.ǀAs<TMǀ>();", lines);
        Assert.DoesNotContain(lines, line => line.Contains("target.seven", StringComparison.Ordinal));
    }

    [Fact]
    public void ReEncodingAStructReEncodesTheStorageOfEachAutoPropertyHoldingAClosingOverItsOwnSlotAndNoOther()
    {
        var outer = Outer(out var m);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        outer.PropertiesList.Add(new Property("Held", slots.Closed(cell, m), modifiers) { DeclaringType = outer, Getter = new PropertyAccessor { IsAuto = true } });
        outer.PropertiesList.Add(new Property("Fixed", slots.Closed(cell, slots.Literal(7)), modifiers) { DeclaringType = outer, Getter = new PropertyAccessor { IsAuto = true } });
        using var routes = SlotRoutes.Enter([n, m]);

        var lines = TypeBody(outer);

        Assert.Contains("Outer<TMǀ>.ǀBackingHeld(ref target) = ǀBackingHeld(ref copy).ǀAs<TMǀ>();", lines);
        Assert.Contains("[System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = \"<Held>k__BackingField\")]", lines);
        Assert.Contains(lines, line => line.StartsWith("private static extern ref ", StringComparison.Ordinal) && line.EndsWith(" ǀBackingHeld(ref Outer<TM> target);", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("Fixed>k__BackingField", StringComparison.Ordinal) || line.Contains("ǀBackingFixed", StringComparison.Ordinal));
    }

    [Fact]
    public void ReEncodingADerivedStructReEncodesTheStorageOfAnInheritedAutoPropertySpelledAtItsOwnSlot()
    {
        var root = Outer(out var m);
        root.PropertiesList.Add(new Property("Held", slots.Closed(cell, m), new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { IsAuto = true },
        });
        var leaf = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Leaf<>"), "K", slots.Int);
        TypeParameterDomainResolver.ProjectValues(leaf);
        var k = leaf.TypeParametersList[0];
        leaf.BaseType = slots.Closed(root, k);
        using var routes = SlotRoutes.Enter([n, m, k]);

        var lines = TypeBody(leaf);

        Assert.Contains("Leaf<TKǀ>.ǀBackingHeld(ref target) = ǀBackingHeld(ref copy).ǀAs<TKǀ>();", lines);
        Assert.Contains(lines, line => line.StartsWith("private static extern ref ", StringComparison.Ordinal) && line.EndsWith("Cell<TK> ǀBackingHeld(ref Leaf<TK> target);", StringComparison.Ordinal));
    }

    [Fact]
    public void ASlotReadThroughAValueIsSpelledAsThatValuesCSharpTypeSpellsTheField()
    {
        var refinements = new SlotRefinements();
        var outer = Outer(out var m);
        var ring = Ring(slots, out var capacity);
        var throughStruct = slots.Closed(outer, Argument("11 to 29", refinements));
        var throughClass = slots.Closed(ring, Argument("11 to 29", refinements));
        using var routes = SlotRoutes.Enter([n, m, capacity]);
        using var store = SlotPredicates.Enter(refinements);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("Anchor_Integral_11_29", SlotAnchors.Carrier(n, SlotRead(throughStruct, m, "o").Value));
        Assert.Equal("Anchor_Integral_Min_Max", SlotAnchors.Carrier(n, SlotRead(throughClass, capacity, "r").Value));
    }

    [Fact]
    public void AnAbstractsMemberThatMentionsAClosingOverItsOwnSlotIsImplementedAtTheCarrierTheInterfaceSpellsAndThePropertyIsBridged()
    {
        var getting = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IGet<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        getting.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        TypeParameterDomainResolver.ProjectValues(getting);
        var slot = getting.TypeParametersList[0];
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        getting.MethodsList.Add(new Method("Get", slots.Closed(cell, slot), [], modifiers) { DeclaringType = getting, Scope = getting.Scope });
        getting.PropertiesList.Add(new Property("C", slots.Closed(cell, slot), modifiers) { DeclaringType = getting, Getter = new PropertyAccessor() });
        var holder = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Holder<>"), "M", slots.Int);
        holder.Modifiers = modifiers;
        TypeParameterDomainResolver.ProjectValues(holder);
        var m = holder.TypeParametersList[0];
        holder.BaseAbstractTypes.Add(slots.Closed(getting, m));
        holder.MethodsList.Add(new Method("Get", slots.Closed(cell, m), [], modifiers)
        {
            DeclaringType = holder,
            Scope = holder.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(new DefaultExpression(HandBuiltModel.Node(), slots.Closed(cell, m)), slots.Closed(cell, m))),
        });
        holder.PropertiesList.Add(new Property("C", slots.Closed(cell, m), modifiers) { DeclaringType = holder, Getter = new PropertyAccessor { IsAuto = true } });
        using var routes = SlotRoutes.Enter([n, slot]);
        using var store = SlotPredicates.Enter(new SlotRefinements());

        var declared = TypeBody(getting);
        var lines = TypeBody(holder);

        Assert.Contains("Probe.Cell<Anchor_Integral_Min_Max> Get(int __N);", declared);
        Assert.Contains("Probe.Cell<Anchor_Integral_Min_Max> Probe.IGet.Get(int __N)", lines);
        Assert.Contains("Probe.Cell<Anchor_Integral_Min_Max> Probe.IGet.C { get => this.C; }", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("Probe.Cell<TM> Probe.IGet.", StringComparison.Ordinal));
    }

    [Fact]
    public void TheStructImplementsAnInterfaceEveryRefinementSharesThatReadsTheSlotAndReEncodes()
    {
        using var routes = SlotRoutes.Enter([n]);

        var lines = TypeBody(cell);

        Assert.Contains("public interface Cellǀ", lines);
        Assert.Contains("int __N { get; }", lines);
        Assert.Contains("Cell<TNǀ> ǀAs<TNǀ>()", lines);
        Assert.Contains("where TNǀ : IConstIntegral;", lines);
    }

    [Fact]
    public void ATestAgainstAClosingHeldAtAnotherRefinementChecksTheSlotAndBindsTheValueReEncoded()
    {
        var refinements = new SlotRefinements();
        var range = slots.Closed(cell, Argument("11 to 29", refinements));
        var fifteen = slots.Closed(cell, slots.Literal(15));
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);

        Assert.Equal(
            "(a is { __N: 15 } __e1 && (__e1.ǀAs<Const_15>() is var b))",
            Emit(Is(slots, HandBuiltRefinements.Local(range, "a"), Tested(fifteen, "b"))));
        Assert.Equal(
            "(o is Probe.Cellǀ { __N: 15 } __e1 && (__e1.ǀAs<Const_15>() is var b))",
            Emit(Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "o"), Tested(fifteen, "b"))));
        Assert.Equal("a is { __N: 15 }", Emit(Is(slots, HandBuiltRefinements.Local(range, "a"), Tested(fifteen, null))));
        Assert.Equal(
            "c is Probe.Cell<Const_15> { __N: 15 } b",
            Emit(Is(slots, HandBuiltRefinements.Local(fifteen, "c"), Tested(fifteen, "b"))));
    }

    [Fact]
    public void WhatIsConjoinedAfterATestOnABoxedValueReadsTheValueReEncoded()
    {
        var fifteen = slots.Closed(cell, slots.Literal(15));
        var tested = new ConjunctionPattern(HandBuiltModel.Node(), fifteen, [Tested(fifteen, "b"), new PropertyPattern(HandBuiltModel.Node(), fifteen, [])]);
        using var routes = SlotRoutes.Enter([n]);

        Assert.Equal(
            "(o is Probe.Cellǀ { __N: 15 } __e1 && (__e1.ǀAs<Const_15>() is var b) && (b is { }))",
            Emit(Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "o"), tested)));
    }

    [Fact]
    public void AValueEnteringAnOptionalOrTheRightOfACoalesceAtAnotherRefinementIsReEncoded()
    {
        var refinements = new SlotRefinements();
        var range = slots.Closed(cell, Argument("11 to 29", refinements));
        var fifteen = slots.Closed(cell, slots.Literal(15));
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([range, slots.Refinements.Built.Type("Void")]);
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);

        Assert.Equal(
            ["Probe.Cell<Anchor_Integral_11_29>? r = c.ǀAs<Anchor_Integral_11_29>();"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("r", optional), HandBuiltRefinements.Local(fifteen, "c"))));
        Assert.Equal(
            "a ?? c.ǀAs<Anchor_Integral_11_29>()",
            Emit(new CoalesceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(optional, "a"), HandBuiltRefinements.Local(fifteen, "c"), range)));
    }

    [Fact]
    public void AClosingWithOneSlotOverARoutedParameterSpellsEverySlotWithTheWholeDomainCarrier()
    {
        var pair = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Pair<>"), "A", slots.Int);
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        pair.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var (a, b) = (pair.TypeParametersList[0], pair.TypeParametersList[1]);
        var m = slots.Dependent("M");
        using var routes = SlotRoutes.Enter([a, b, m]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("Probe.Pair<Anchor_Integral_Min_Max, Anchor_Integral_Min_Max>", TypeNameEmitter.Emit(slots.Closed(pair, m, slots.Literal(3))));
        Assert.Equal("Probe.Pair<Const_4, Const_3>", TypeNameEmitter.Emit(slots.Closed(pair, slots.Literal(4), slots.Literal(3))));
    }

    [Theory]
    [InlineData("a generic argument of a method parameter", false)]
    [InlineData("a method parameter itself", true)]
    [InlineData("a generic argument of the struct's own field", false)]
    public void AStructWhoseClosingOverARoutedParameterSitsInsideASignaturesContainerKeepsItsPlainSlot(string position, bool anchored)
    {
        var model = slots.Refinements.Built.Model;
        var box = Generic("Box<>");
        var holder = HandBuiltModel.Class("K");
        var m = slots.Dependent("M");
        var routed = new List<TypeParameter> { n, m };

        if(position == "a generic argument of the struct's own field")
        {
            var outer = Outer(out var own);
            outer.FieldsList.Add(new Field("cells", slots.Closed(box, slots.Closed(cell, own)), OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = outer });
            _ = model.RegisterType(outer);
            routed.Add(own);
        }
        else
        {
            var taken = position == "a method parameter itself" ? slots.Closed(cell, m) : (IMistType)slots.Closed(box, slots.Closed(cell, m));
            holder.MethodsList.Add(Inferring("First", slots.Int, m, new Parameter("a", taken)));
        }

        _ = model.RegisterType(holder);
        using var routes = SlotRoutes.Enter(model, routed);

        Assert.Equal(anchored, SlotRoutes.IsAnchored(n));
    }

    [Fact]
    public void AUnionHoldsEveryRefinementOfAClosingAtTheWholeDomainCarrierAndAValueEnteringItIsReEncodedToIt()
    {
        var refinements = new SlotRefinements();
        var range = slots.Closed(cell, Argument("11 to 29", refinements));
        var fifteen = slots.Closed(cell, slots.Literal(15));
        var union = slots.Refinements.Built.Interner.GetOrCreateUnionType([range, slots.Refinements.String]);
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("Probe.Cell<Anchor_Integral_Min_Max>", TypeNameEmitter.EmitErased(range));
        Assert.Equal("Probe.Cell<Anchor_Integral_Min_Max>", TypeNameEmitter.EmitErased(fifteen));
        Assert.Equal(
            ["Union_Cell_1_Int32_String r = (c).ǀAs<Anchor_Integral_Min_Max>();"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("r", union), HandBuiltRefinements.Local(fifteen, "c"))));
    }

    [Fact]
    public void ATupleOrFunctionHoldingAClosingIsHeldAtTheWholeDomainCarrierWhereItIsBoxed()
    {
        var interner = slots.Refinements.Built.Interner;
        var fifteen = slots.Closed(cell, slots.Literal(15));
        var tuple = interner.GetOrCreateTupleType([fifteen, slots.Int]);
        var function = interner.GetOrCreateFunctionType([fifteen], fifteen);
        using var routes = SlotRoutes.Enter([n]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("(Probe.Cell<Const_15>, int)", TypeNameEmitter.Emit(tuple));
        Assert.Equal("(Probe.Cell<Anchor_Integral_Min_Max>, int)", TypeNameEmitter.EmitErased(tuple));
        Assert.Equal("System.Func<Probe.Cell<Anchor_Integral_Min_Max>, Probe.Cell<Anchor_Integral_Min_Max>>", TypeNameEmitter.EmitErased(function));
        Assert.Equal(
            ["object o = ((t) is var __e1 ? (__e1.Item1.ǀAs<Anchor_Integral_Min_Max>(), __e1.Item2) : default);"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("o", UnknownType.Instance), HandBuiltRefinements.Local(tuple, "t"))));
        Assert.Equal(
            ["object o = ((f) is var __e1 ? (System.Func<Probe.Cell<Anchor_Integral_Min_Max>, Probe.Cell<Anchor_Integral_Min_Max>>)((__e2) => __e1(__e2.ǀAs<Const_15>()).ǀAs<Anchor_Integral_Min_Max>()) : default);"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("o", UnknownType.Instance), HandBuiltRefinements.Local(function, "f"))));
    }

    [Fact]
    public void ATestOfABoxedTupleNamesTheWholeDomainCarrierAndBindsTheValueReEncoded()
    {
        var tuple = slots.Refinements.Built.Interner.GetOrCreateTupleType([slots.Closed(cell, slots.Literal(15)), slots.Int]);
        using var routes = SlotRoutes.Enter([n]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal(
            "(o is System.ValueTuple<Probe.Cell<Anchor_Integral_Min_Max>, int> { Item1: { __N: 15 } } __e1 && ((__e1 is var __e2 ? (__e2.Item1.ǀAs<Const_15>(), __e2.Item2) : default) is var p))",
            Emit(Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "o"), Tested(tuple, "p"))));
        Assert.Equal(
            "t is System.ValueTuple<Probe.Cell<Const_15>, int> { Item1: { __N: 15 } } p",
            Emit(Is(slots, HandBuiltRefinements.Local(tuple, "t"), Tested(tuple, "p"))));
    }

    [Fact]
    public void AStructPrintsAsItsSingleRepresentationDidAndItsOwnToStringIsRenamed()
    {
        var own = new Method("ToString", slots.Refinements.String, [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = cell, Scope = new Scope(null) };
        using var routes = SlotRoutes.Enter([n]);

        var lines = TypeBody(cell);

        Assert.Contains("public override string ToString() => \"Probe.Cell\";", lines);
        Assert.Equal("ToStringǀ", AbstractDispatch.DistinctName(own));
    }

    [Fact]
    public void AStructKeepingATypeParameterPrintsItsArityAndTheArgumentWithoutItsSlots()
    {
        var grid = Grid(out var slot, "T");
        using var routes = SlotRoutes.Enter([slot]);

        Assert.Contains("public override string ToString() => $\"Probe.Grid`1[{typeof(T)}]\";", TypeBody(grid));
    }

    [Fact]
    public void AStructsOwnToStringAnsweringAnAbstractIsReachedThroughItByAnExplicitImplementationNotTheOverride()
    {
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var showing = new AbstractType("IShow", "Probe", new Scope(null), null, null) { Modifiers = modifiers };
        showing.MethodsList.Add(new Method("ToString", slots.Refinements.String, [], modifiers) { DeclaringType = showing, Scope = showing.Scope });
        cell.BaseAbstractTypes.Add(showing);
        cell.MethodsList.Add(new Method("ToString", slots.Refinements.String, [], modifiers) { DeclaringType = cell, Scope = new Scope(null) });
        using var routes = SlotRoutes.Enter([n]);

        var lines = TypeBody(cell);

        Assert.Contains("public override string ToString() => \"Probe.Cell\";", lines);
        Assert.Contains("string IShow.ToString() => this.ToStringǀ();", lines);
        _ = Assert.Single(lines, line => line.Contains("IShow.ToString()", StringComparison.Ordinal));
    }

    [Fact]
    public void ACallToAnAbstractsToStringInsideAStructWhoseOwnToStringIsRenamedGoesToTheRenamedMethodNotTheOverride()
    {
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var showing = new AbstractType("IShow", "Probe", new Scope(null), null, null) { Modifiers = modifiers, Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        var slot = new Method("ToString", slots.Refinements.String, [], modifiers) { DeclaringType = showing, Scope = showing.Scope };
        showing.MethodsList.Add(slot);
        cell.BaseAbstractTypes.Add(showing);
        cell.MethodsList.Add(new Method("ToString", slots.Refinements.String, [], modifiers) { DeclaringType = cell, Scope = new Scope(null) });
        using var routes = SlotRoutes.Enter([n]);
        using var within = BodyEmitter.Within(cell);

        var bare = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), slot), [], slot.ReturnType, slot, []);
        var self = new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), slots.Closed(cell, n)), "ToString", slot.ReturnType);
        var through = new InvocationExpression(HandBuiltModel.Node(), self, [], slot.ReturnType, slot, []);

        Assert.EndsWith("ToStringǀ()", Emit(bare), StringComparison.Ordinal);
        Assert.Equal("this.ToStringǀ()", Emit(through));
    }

    [Theory]
    [InlineData("a tuple filling a Mist generic method's type argument", false)]
    [InlineData("a function filling a Mist generic type's type argument", false)]
    [InlineData("the closing itself filling a Mist generic method's type argument", true)]
    [InlineData("a tuple filling a CLR generic type's type argument", true)]
    public void AStructWhoseClosingSitsInATupleOrFunctionFillingAMistGenericsTypeArgumentKeepsItsPlainSlot(string position, bool anchored)
    {
        var model = slots.Refinements.Built.Model;
        var interner = slots.Refinements.Built.Interner;
        var fifteen = slots.Closed(cell, slots.Literal(15));
        var tuple = interner.GetOrCreateTupleType([fifteen, slots.Int]);
        var source = new MistAssembly("Probe", MistAssemblyKind.Self);

        if(position.Contains("method", StringComparison.Ordinal))
        {
            var g = HandBuiltModel.Class("G");
            g.Assembly = source;
            var show = new Method("Show", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = g, Scope = new Scope(null) };
            show.TypeParametersList.Add(new TypeParameter("T", 0, show.Scope, null) { DeclaringMethod = show });
            model.GenericCalls.Record(show, [position.StartsWith("a tuple", StringComparison.Ordinal) ? tuple : fifteen]);
        }
        else
        {
            var holder = Generic("Holder<>");
            holder.Assembly = position.Contains("Mist", StringComparison.Ordinal) ? source : MistAssembly.Synthetic;
            _ = interner.GetOrCreateConstructedType(holder, [position.StartsWith("a tuple", StringComparison.Ordinal) ? tuple : interner.GetOrCreateFunctionType([], fifteen)]);
        }

        using var routes = SlotRoutes.Enter(model, [n]);

        Assert.Equal(anchored, SlotRoutes.IsAnchored(n));
    }

    private StructType Outer(out TypeParameter m)
    {
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), "M", slots.Int);
        outer.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        TypeParameterDomainResolver.ProjectValues(outer);
        m = outer.TypeParametersList[0];
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        outer.FieldsList.Add(new Field("inner", slots.Closed(cell, m), OwnershipKind.Unrestricted, modifiers) { DeclaringType = outer });
        outer.FieldsList.Add(new Field("seven", slots.Closed(cell, slots.Literal(7)), OwnershipKind.Unrestricted, modifiers) { DeclaringType = outer });
        return outer;
    }

    private SlotCapture SlotRead(ConstructedType receiver, TypeParameter slot, string name)
    {
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(receiver, name), slot.Name, slots.Int, member: new TypeResult(slot));
        return Capture(slots, read, $"{name}.{slot.Name}");
    }

    private IMistType Argument(string written, SlotRefinements refinements)
    {
        switch(written)
        {
            case "literal":
                return slots.Literal(7);

            case "unknown":
                return slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);

            case "0 to 4":
            case "1 to 3 or above 6":
                var capture = slots.Capture(new LocalVariable("k", slots.Int));
                refinements.Keep(capture, written == "0 to 4"
                    ? new IntegralSet([new IntegralInterval(BigInteger.Zero, new BigInteger(4))])
                    : new IntegralSet([new IntegralInterval(BigInteger.One, new BigInteger(3)), new IntegralInterval(new BigInteger(7), null)]));
                return capture.Value;

            default:
                var (low, high) = written switch
                {
                    "11 to 29" => (11L, 29L),
                    "-9 to -3" => (-9L, -3L),
                    _ => (5L, 5L),
                };
                return new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, low, high, "Range"), null);
        }
    }

    private List<string> TypeBody(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(slots.Refinements.Built.Model, diagnostics), slots.Refinements.Built.Model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}