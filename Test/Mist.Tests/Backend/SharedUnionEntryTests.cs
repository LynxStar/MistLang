using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SharedUnionEntryTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly ConstructedType five;
    private readonly ConstructedType seven;
    private readonly UnionType union;

    public SharedUnionEntryTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        five = slots.Closed(ring, slots.Literal(5));
        seven = slots.Closed(ring, slots.Literal(7));
        union = new UnionType([five, seven]);
    }

    [Fact]
    public void OneConversionEntersTheCarrierAndWideningReadsOneEntry()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var wider = new UnionType([five, seven, slots.Refinements.String]);
        var name = UnionCarrierNames.CarrierName(union);
        var target = UnionCarrierNames.CarrierName(wider);
        var carriers = new Dictionary<string, UnionType> { [name] = union, [target] = wider };

        var shared = Carrier(name, union, carriers);
        Assert.Contains($"implicit operator {name}(Probe.Ring value)", shared, StringComparison.Ordinal);
        Assert.Equal(2, shared.Split("implicit operator", StringSplitOptions.None).Length);
        var widened = Carrier(target, wider, carriers);
        Assert.Contains($"implicit operator {target}({name} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"=> new {target}(1, value.AsRing_1_Int32);", widened, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WideningMapsTheWholeSharedEntryToACoveringClosing(bool includesBool)
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var whole = slots.Closed(ring, new UnknownValueType(slots.Int));
        var wider = new UnionType(includesBool ? [whole, slots.Refinements.String, slots.Refinements.Bool] : [whole, slots.Refinements.String]);
        var name = UnionCarrierNames.CarrierName(union);
        var target = UnionCarrierNames.CarrierName(wider);
        var carriers = new Dictionary<string, UnionType> { [name] = union, [target] = wider };

        var widened = Carrier(target, wider, carriers);

        Assert.Contains($"implicit operator {target}({name} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"=> new {target}(1, value.AsRing_1_Int32);", widened, StringComparison.Ordinal);
        Assert.DoesNotContain($"implicit operator {name}({target} value)", Carrier(name, union, carriers), StringComparison.Ordinal);
    }

    [Fact]
    public void WideningConvertsAnInheritedPayloadBesideTheSharedEntry()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog");
        dog.BaseType = animal;
        var source = new UnionType([five, seven, dog]);
        var wider = new UnionType([five, seven, animal]);
        var name = UnionCarrierNames.CarrierName(source);
        var target = UnionCarrierNames.CarrierName(wider);
        var carriers = new Dictionary<string, UnionType> { [name] = source, [target] = wider };

        var widened = Carrier(target, wider, carriers);

        Assert.Contains($"implicit operator {target}({name} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"value.IsRing_1_Int32 ? new {target}(1, value.AsRing_1_Int32) : new {target}(2, (Animal)value.AsDog)", widened, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningEntersTheUnqualifiedBaseWhereALeaseQualifiedOneAlsoClaimsThePayload()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var box = HandBuiltModel.Class("IBox<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var borrowed = new ConstructedType(box, [new QualifiedType(HandBuiltModel.OwnedClass("Page"), OwnershipKind.Borrowed)]);
        dog.BaseAbstractTypes.Add(borrowed);
        var source = new UnionType([five, seven, dog]);
        var wider = new UnionType([five, seven, animal, borrowed]);
        var name = UnionCarrierNames.CarrierName(source);
        var target = UnionCarrierNames.CarrierName(wider);

        var widened = Carrier(target, wider, new Dictionary<string, UnionType> { [name] = source, [target] = wider });

        Assert.Contains($"implicit operator {target}({name} value)", widened, StringComparison.Ordinal);
        Assert.Contains($": new {target}(2, (Animal)value.AsDog)", widened, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningUsesTheStoredSlotWhenOnlyOneClosingKeepsItsEntry()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var animal = HandBuiltModel.Class("Animal");
        ring.BaseType = animal;
        var wider = new UnionType([five, animal]);
        var name = UnionCarrierNames.CarrierName(union);
        var target = UnionCarrierNames.CarrierName(wider);
        var carriers = new Dictionary<string, UnionType> { [name] = union, [target] = wider };

        var widened = Carrier(target, wider, carriers);

        Assert.Contains($"implicit operator {target}({name} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"(value.AsRing_1_Int32 is {{ __N: 5 }}) ? new {target}(1, value.AsRing_1_Int32) : new {target}(2, (Animal)value.AsRing_1_Int32)", widened, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningCanForgetPurityBesideTheSharedEntry()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var source = new UnionType([five, seven, new FunctionType([], slots.Int, isPure: true)]);
        var wider = new UnionType([five, seven, new FunctionType([], slots.Int)]);
        var name = UnionCarrierNames.CarrierName(source);
        var target = UnionCarrierNames.CarrierName(wider);
        var carriers = new Dictionary<string, UnionType> { [name] = source, [target] = wider };

        var widened = Carrier(target, wider, carriers);

        Assert.Contains($"implicit operator {target}({name} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"new {target}(2, value.AsFunc_1_Int32)", widened, StringComparison.Ordinal);
        Assert.DoesNotContain($"implicit operator {name}({target} value)", Carrier(name, source, carriers), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(7, false)]
    [InlineData(5, true)]
    [InlineData(7, true)]
    public void ExplicitEntryReencodesAValueAtTheCarriersAnchor(long slot, bool useAs)
    {
        var cell = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        using var routes = SlotRoutes.Enter(cell.TypeParametersList);
        var cells = new UnionType([slots.Closed(cell, slots.Literal(5)), slots.Closed(cell, slots.Literal(7))]);
        var value = HandBuiltRefinements.Local(slots.Closed(cell, slots.Literal(slot)), "cell");
        var node = HandBuiltModel.Node();
        Expression entry = useAs
            ? new AsExpression(node, value, cells, AsConversionKind.Widening, null, cells)
            : new CastExpression(node, value, cells, [], cells);

        Assert.Equal($"(({UnionCarrierNames.CarrierName(cells)})((cell).{SlotAnchors.Reencode}<Anchor_Integral_Min_Max>()))", Emit(entry));
    }

    [Fact]
    public void TheNarrowingAccessorReadsEveryClosingInASharedEntry()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);

        Assert.Equal("_value is Probe.Ring matched ? matched : null", UnionCarrierEmitter.NarrowingValue(union, five, 1));
    }

    [Theory]
    [InlineData(false, false, "_value is Probe.Ring matched")]
    [InlineData(false, true, "_value is Probe.Ring { __N: 5 } matched")]
    [InlineData(true, false, "_value is System.ValueTuple<Probe.Ring, int[]> { Item2: { Length: 2 } } matched")]
    [InlineData(true, true, "_value is System.ValueTuple<Probe.Ring, int[]> { Item1: { __N: 5 }, Item2: { Length: 2 } } matched")]
    public void ACarrierOfSeveralUnionsChecksOnlyTheSlotsTheyAgreeOn(bool inTuple, bool agree, string tested)
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var others = agree ? five : slots.Closed(ring, UnknownType.Instance);
        var pair = slots.ArrayOf(slots.Literal(2));
        UnionType held(IMistType closing)
        {
            return new UnionType([inTuple ? new TupleType([closing, pair]) : closing, slots.Refinements.String]);
        }

        using var carriers = UnionCarriers.Enter([held(others), held(five)]);
        var writer = new CSharpWriter();
        UnionCarriers.EmitGlobal(writer);

        Assert.Contains(tested, writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void IsAndItsBindingReadTheEntryAndCompareTheTestedSlot()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Read(), SevenPattern(), slots.Refinements.Bool);

        Assert.Equal("u.AsRing_1_Int32OrNull is Probe.Ring { __N: 7 } r", Emit(test));
    }

    [Fact]
    public void IsNotNegatesTheEntryAndSlotTestTogether()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var inner = new TypeTestPattern(HandBuiltModel.Node(), seven, null, seven);
        var negated = new NegatedPattern(HandBuiltModel.Node(), union, inner);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Read(), negated, slots.Refinements.Bool);

        var emitted = Emit(test);
        Assert.Contains("&& !(", emitted, StringComparison.Ordinal);
        Assert.Contains(".AsRing_1_Int32OrNull is Probe.Ring { __N: 7 }", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AsChecksTheSlotBeforeReturningAnOptional()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var conversion = new AsExpression(HandBuiltModel.Node(7), Read(), seven, AsConversionKind.Narrowing, seven,
            new UnionType([seven, slots.Refinements.Built.Type("Void")]));

        Assert.Equal("(u.AsRing_1_Int32OrNull is Probe.Ring { __N: 7 } __as7 ? __as7 : default(Probe.Ring?))", Emit(conversion));
    }

    [Fact]
    public void AGuardedArmReadsTheSharedEntryBeforeTestingTheSlot()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var predicates = SlotPredicates.Enter(new SlotRefinements());
        var nearSeven = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 6L, 8L, "NearSeven"), null);
        var tested = slots.Closed(ring, nearSeven);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable("r", tested), seven);
        var switched = new SwitchExpression(HandBuiltModel.Node(), Read(),
        [
            new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(slots.Int, 7L)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), union, null), null, HandBuiltModel.Literal(slots.Int, 0L)),
        ], slots.Int);

        Assert.Equal("u switch { { AsRing_1_Int32OrNull: Probe.Ring r } when r.__N >= 6 && r.__N <= 8 => 7, var _ => 0 }", Emit(switched));
    }

    [Fact]
    public void AUnionNestedInATupleKeepsItsCarrier()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var carrier = UnionCarrierNames.CarrierName(union);
        Assert.Equal($"({carrier}, int)", TypeNameEmitter.Emit(new TupleType([union, slots.Int])));
    }

    [Theory]
    [InlineData(0, 9, 11, 19)]
    [InlineData(11, 19, 0, 9)]
    public void TupleNarrowingChecksTheTestedRefinementOnTheCarriedElement(long low, long high, long otherLow, long otherHigh)
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var predicates = SlotPredicates.Enter(new SlotRefinements());
        var refinement = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, low, high, "Tested"), null);
        var otherRefinement = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, otherLow, otherHigh, "Other"), null);
        var tested = new TupleType([slots.Closed(ring, refinement), slots.Int]);
        var other = new TupleType([slots.Closed(ring, otherRefinement), slots.Int]);
        var tupleUnion = new UnionType([tested, other]);
        var read = HandBuiltRefinements.Local(tupleUnion, "u");
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable("r", tested), tested);
        var test = new IsPatternExpression(HandBuiltModel.Node(), read, pattern, slots.Refinements.Bool);

        Assert.Equal($"(u.AsTuple_2_Ring_1_Int32_Int32OrNull is System.ValueTuple<Probe.Ring, int> r && r.Item1 is not null && r.Item1.__N >= {low} && r.Item1.__N <= {high})", Emit(test));
    }

    [Fact]
    public void TupleAlternativesTestEachSharedAccessorOnce()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var first = new TupleType([five, slots.Int]);
        var second = new TupleType([seven, slots.Int]);
        var tested = new TupleType([slots.Closed(ring, new UnknownValueType(slots.Int)), slots.Int]);
        var tuples = new UnionType([first, second]);
        var node = HandBuiltModel.Node();
        var pattern = new TypeTestPattern(node, tested, new LocalVariable("r", tested), first) { TupleSlotConstituents = [first, second] };
        var read = HandBuiltRefinements.Local(tuples, "u");

        var emitted = Emit(new IsPatternExpression(node, read, pattern, slots.Refinements.Bool));

        Assert.Equal(2, emitted.Split(UnionCarrierNames.NarrowingAccessor(first, tuples), StringSplitOptions.None).Length);
        Assert.Contains(" is { } r)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInvariantGenericHasAConversionForEachAnchoredArgument()
    {
        var cell = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        using var routes = SlotRoutes.Enter(cell.TypeParametersList);
        var left = slots.Closed(box, slots.Closed(cell, slots.Literal(5)));
        var right = slots.Closed(box, slots.Closed(cell, slots.Literal(7)));
        var boxes = new UnionType([left, right]);
        var name = UnionCarrierNames.CarrierName(boxes);

        var carrier = Carrier(name, boxes, new Dictionary<string, UnionType> { [name] = boxes });

        Assert.Contains($"implicit operator {name}(Probe.Box<Probe.Cell<Const_5>> value)", carrier, StringComparison.Ordinal);
        Assert.Contains($"implicit operator {name}(Probe.Box<Probe.Cell<Const_7>> value)", carrier, StringComparison.Ordinal);
    }

    [Fact]
    public void DisambiguatedPurityLayoutsKeepTheirPrintedName()
    {
        var pure = new UnionType([new FunctionType([], slots.Int, isPure: true), slots.Refinements.String]);
        var impure = new UnionType([new FunctionType([], slots.Int), slots.Refinements.String]);
        const string displayName = "Union_Func_1_Int32_String";
        Assert.Equal(displayName, UnionCarrierNames.CarrierName(pure));

        using var names = UnionCarrierNames.Disambiguating([pure, impure]);
        var pureName = UnionCarrierNames.CarrierName(pure);
        var impureName = UnionCarrierNames.CarrierName(impure);
        var carriers = new Dictionary<string, UnionType> { [pureName] = pure, [impureName] = impure };

        Assert.NotEqual(pureName, impureName);
        Assert.Contains($"public override string ToString() => \"{displayName}\";", Carrier(pureName, pure, carriers), StringComparison.Ordinal);
        Assert.Contains($"public override string ToString() => \"{displayName}\";", Carrier(impureName, impure, carriers), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WideningCanForgetPurityWithoutAddingAConstituent(bool nested)
    {
        var pure = new FunctionType([], slots.Int, isPure: true);
        var impure = new FunctionType([], slots.Int);
        var text = slots.Refinements.String;
        var source = new UnionType([nested ? new TupleType([pure, slots.Int]) : pure, text]);
        var target = new UnionType([nested ? new TupleType([impure, slots.Int]) : impure, text]);
        using var names = UnionCarrierNames.Disambiguating([source, target]);
        var sourceName = UnionCarrierNames.CarrierName(source);
        var targetName = UnionCarrierNames.CarrierName(target);
        var entry = UnionCarrierNames.ConstituentName(source.Constituents[0], source);
        var carriers = new Dictionary<string, UnionType> { [sourceName] = source, [targetName] = target };

        var widened = Carrier(targetName, target, carriers);

        Assert.Contains($"implicit operator {targetName}({sourceName} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"value.Is{entry} ? new {targetName}(1, value.As{entry}) : new {targetName}(2, value.AsString)", widened, StringComparison.Ordinal);
        Assert.DoesNotContain($"implicit operator {sourceName}({targetName} value)", Carrier(sourceName, source, carriers), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ErasedDelegateSignaturesEnterAndNarrowThroughTheirOwnTags(bool nested)
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var returnsFive = new FunctionType([], five);
        var returnsSeven = new FunctionType([], seven);
        var functions = nested
            ? new UnionType([new TupleType([returnsFive, slots.Int]), new TupleType([returnsSeven, slots.Int])])
            : new UnionType([returnsFive, returnsSeven]);
        var name = UnionCarrierNames.CarrierName(functions);
        var carrier = Carrier(name, functions, new Dictionary<string, UnionType> { [name] = functions });
        var read = HandBuiltRefinements.Local(functions, "u");
        var accessors = functions.Constituents.Select(member => UnionCarrierNames.NarrowingAccessor(member, functions)).ToArray();
        Assert.NotEqual(accessors[0], accessors[1]);

        for(var i = 0; i < functions.Constituents.Count; i++)
        {
            var member = functions.Constituents[i];
            var factory = UnionCarrierNames.EntryFactory(member, functions);
            var value = HandBuiltRefinements.Local(member, "f");
            var node = HandBuiltModel.Node();
            var test = new TypeTestPattern(node, member, new LocalVariable("matched", member), member);

            Assert.Equal($"{name}.{factory}(f)", Emit(new CastExpression(node, value, functions, [], functions)));
            Assert.Contains($"=> new {name}({i + 1}, value);", carrier, StringComparison.Ordinal);
            Assert.Contains($"{accessors[i]} => _tag == {i + 1} ?", carrier, StringComparison.Ordinal);
            Assert.StartsWith($"u.{accessors[i]} is ", Emit(new IsPatternExpression(node, read, test, slots.Refinements.Bool)), StringComparison.Ordinal);
        }

        var first = functions.Constituents[0];
        var bare = new TypeTestPattern(HandBuiltModel.Node(), first, null, first);
        var negated = new NegatedPattern(HandBuiltModel.Node(), functions, bare);
        var negation = Emit(new IsPatternExpression(HandBuiltModel.Node(), read, negated, slots.Refinements.Bool));

        Assert.Contains("&& !(", negation, StringComparison.Ordinal);
        Assert.Contains($".{accessors[0]} is ", negation, StringComparison.Ordinal);
        Assert.DoesNotContain(accessors[1], negation, StringComparison.Ordinal);
    }

    [Fact]
    public void NarrowingAsReencodesTheDelegateFromItsStorageAnchor()
    {
        var cell = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        using var routes = SlotRoutes.Enter(cell.TypeParametersList);
        var fiveResult = new FunctionType([], slots.Closed(cell, slots.Literal(5)));
        var sevenResult = new FunctionType([], slots.Closed(cell, slots.Literal(7)));
        var functions = new UnionType([fiveResult, sevenResult]);
        var optional = new UnionType([fiveResult, slots.Refinements.Built.Type("Void")]);
        var value = HandBuiltRefinements.Local(functions, "u");
        var conversion = new AsExpression(HandBuiltModel.Node(7), value, fiveResult, AsConversionKind.UnionExtraction, fiveResult, optional);
        var accessor = UnionCarrierNames.NarrowingAccessor(fiveResult, functions);

        var emitted = Emit(conversion);

        Assert.StartsWith($"(u.{accessor} is System.Func<Probe.Cell<Anchor_Integral_Min_Max>> __as7 ?", emitted, StringComparison.Ordinal);
        Assert.Contains($".{SlotAnchors.Reencode}<Const_5>()", emitted, StringComparison.Ordinal);
        Assert.EndsWith(": default(System.Func<Probe.Cell<Const_5>>?))", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningKeepsTheSourceDelegateSignatureWithARefinementSlot()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var small = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 0L, 9L, "Small"), null);
        var large = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 10L, 19L, "Large"), null);
        var returnsSmall = new FunctionType([], slots.Closed(ring, small));
        var returnsLarge = new FunctionType([], slots.Closed(ring, large));
        var text = slots.Refinements.String;
        var first = new UnionType([returnsSmall, text]);
        var second = new UnionType([returnsLarge, text]);
        var target = new UnionType([returnsSmall, returnsLarge, text]);
        using var names = UnionCarrierNames.Disambiguating([first, second, target]);
        var firstName = UnionCarrierNames.CarrierName(first);
        var secondName = UnionCarrierNames.CarrierName(second);
        var targetName = UnionCarrierNames.CarrierName(target);
        var carriers = new Dictionary<string, UnionType> { [firstName] = first, [secondName] = second, [targetName] = target };

        var widened = Carrier(targetName, target, carriers);

        Assert.NotEqual(firstName, secondName);
        Assert.Contains($"implicit operator {targetName}({firstName} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"new {targetName}(1, value.AsFunc_1_Ring_1_Int32)", widened, StringComparison.Ordinal);
        Assert.Contains($"implicit operator {targetName}({secondName} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"new {targetName}(2, value.AsFunc_1_Ring_1_Int32)", widened, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningToMixedPurityKeepsTheSourceDelegateReturnRefinement()
    {
        var small = slots.Refinements.Between(slots.Int, 0L, 9L, "Small");
        var large = slots.Refinements.Between(slots.Int, 10L, 19L, "Large");
        var returnsSmall = new FunctionType([], small);
        var returnsLarge = new FunctionType([], large);
        var pureReturnsSmall = new FunctionType([], small, isPure: true);
        var text = slots.Refinements.String;
        var first = new UnionType([returnsSmall, text]);
        var second = new UnionType([returnsLarge, text]);
        var target = new UnionType([returnsSmall, returnsLarge, pureReturnsSmall, text]);
        using var names = UnionCarrierNames.Disambiguating([first, second, target]);
        var firstName = UnionCarrierNames.CarrierName(first);
        var secondName = UnionCarrierNames.CarrierName(second);
        var targetName = UnionCarrierNames.CarrierName(target);
        Assert.NotEqual(firstName, secondName);
        var carriers = new Dictionary<string, UnionType> { [firstName] = first, [secondName] = second, [targetName] = target };

        var widened = Carrier(targetName, target, carriers);

        Assert.Contains(
            $"implicit operator {targetName}({firstName} value){Environment.NewLine}"
            + $"        => value.IsFunc_1_Int32 ? new {targetName}(1, value.AsFunc_1_Int32)",
            widened, StringComparison.Ordinal);
        Assert.Contains(
            $"implicit operator {targetName}({secondName} value){Environment.NewLine}"
            + $"        => value.IsFunc_1_Int32 ? new {targetName}(2, value.AsFunc_1_Int32)",
            widened, StringComparison.Ordinal);
    }

    [Fact]
    public void IsNotNegatesThePureAdmissionTag()
    {
        var pure = new FunctionType([], slots.Int, isPure: true);
        var functions = new UnionType([new FunctionType([], slots.Int), pure]);
        var inner = new TypeTestPattern(HandBuiltModel.Node(), pure, null, pure);
        var pattern = new NegatedPattern(HandBuiltModel.Node(), functions, inner);
        var read = HandBuiltRefinements.Local(functions, "u");

        var emitted = Emit(new IsPatternExpression(HandBuiltModel.Node(), read, pattern, slots.Refinements.Bool));

        Assert.Contains("&& !((", emitted, StringComparison.Ordinal);
        Assert.Contains(".AsPureFunc_1_Int32OrNull is System.Func<int>", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningCanDeclareAnOperatorForEachNamespaceSpecificCarrier()
    {
        var first = new ClassType("Foo", "A_B", new Scope(null), null, null);
        var second = new ClassType("Foo", "A.B", new Scope(null), null, null);
        var text = slots.Refinements.String;
        var left = new UnionType([first, text]);
        var right = new UnionType([second, text]);
        var wide = new UnionType([first, second, text]);
        using var scope = UnionCarrierNames.Disambiguating([left, right, wide]);
        var leftName = UnionCarrierNames.CarrierName(left);
        var rightName = UnionCarrierNames.CarrierName(right);
        var wideName = UnionCarrierNames.CarrierName(wide);
        var carriers = new Dictionary<string, UnionType> { [leftName] = left, [rightName] = right, [wideName] = wide };

        Assert.NotEqual(leftName, rightName);
        var widened = Carrier(wideName, wide, carriers);
        Assert.Contains($"implicit operator {wideName}({leftName} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"implicit operator {wideName}({rightName} value)", widened, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningFindsTheEntryWhenTheSourceCarrierRepresentsAnotherClosing()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var text = slots.Refinements.String;
        var nine = slots.Closed(ring, slots.Literal(9));
        var representative = new UnionType([nine, text]);
        var source = new UnionType([five, text]);
        var target = new UnionType([five, seven, text]);
        var sourceName = UnionCarrierNames.CarrierName(source);
        var targetName = UnionCarrierNames.CarrierName(target);
        var carriers = new Dictionary<string, UnionType> { [sourceName] = representative, [targetName] = target };

        Assert.Equal(sourceName, UnionCarrierNames.CarrierName(representative));
        var widened = Carrier(targetName, target, carriers);
        Assert.Contains($"implicit operator {targetName}({sourceName} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"value.IsRing_1_Int32 ? new {targetName}(1, value.AsRing_1_Int32)", widened, StringComparison.Ordinal);
    }

    private LocalReferenceExpression Read()
    {
        return HandBuiltRefinements.Local(union, "u");
    }

    private TypeTestPattern SevenPattern()
    {
        return new TypeTestPattern(HandBuiltModel.Node(), seven, new LocalVariable("r", seven), seven);
    }

    private static string Carrier(string name, UnionType carried, Dictionary<string, UnionType> carriers)
    {
        var writer = new CSharpWriter();
        UnionCarrierEmitter.Emit(name, carried, carriers, writer);
        return writer.ToString();
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var result = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return result;
    }
}