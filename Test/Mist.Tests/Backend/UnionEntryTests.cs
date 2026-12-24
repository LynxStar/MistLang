using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.SizedSequenceTypes;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnionEntryTests
{
    private static readonly ConstructedType Three = ArrayOf(IntegerType, 3);
    private static readonly ConstructedType Five = ArrayOf(IntegerType, 5);
    private static readonly ConstructedType Unsized = ArrayOf(IntegerType, null);
    private static readonly UnionType Sized = new([Three, Five]);

    [Fact]
    public void AnAbstractConstituentUsesANamedFactory()
    {
        var error = new AbstractType("Error", "Standard", null, null, null);
        var union = new UnionType([error, IntegerType]);
        Assert.True(UnionEntry.NeedsFactory(union, error));
        Assert.Equal("Union_Error_Int32.FromError", UnionEntry.Factory(error, union));
    }

    [Fact]
    public void AnUnknownConstituentUsesANamedFactoryAndYieldsToOneThatNamesTheValue()
    {
        var unknown = UnknownType.Instance;
        var error = new AbstractType("Error", "Standard", null, null, null);
        var failure = HandBuiltModel.Class("Failure");
        failure.BaseAbstractTypes.Add(error);
        var union = new UnionType([unknown, StringType, error]);

        Assert.True(UnionEntry.NeedsFactory(union, unknown));
        Assert.Equal("Union_Error_String_unknown.Fromunknown", UnionEntry.Factory(IntegerType, union));
        Assert.Equal("Union_Error_String_unknown.FromError", UnionEntry.Factory(failure, union));
        Assert.Null(UnionEntry.Factory(StringType, union));
    }

    [Fact]
    public void AClosingSpelledAsItsNominalBase_UsesANamedFactory()
    {
        var slots = new HandBuiltSlots();
        var tag = HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("R<>"), "N", slots.Int);
        var unknownTag = slots.Closed(tag, UnknownType.Instance);
        var unknownRing = slots.Closed(ring, UnknownType.Instance);
        var four = slots.Closed(tag, slots.Literal(4));

        using(SlotBases.Enter([tag, ring], []))
        {
            Assert.True(UnionEntry.NeedsFactory(new UnionType([unknownTag, StringType]), unknownTag));
            Assert.True(UnionEntry.NeedsFactory(new UnionType([unknownRing, StringType]), unknownRing));
            Assert.True(UnionEntry.NeedsFactory(new UnionType([unknownTag, StringType, IntegerType]), unknownTag));
            Assert.False(UnionEntry.NeedsFactory(new UnionType([unknownTag, StringType]), StringType));
            Assert.False(UnionEntry.NeedsFactory(new UnionType([four, StringType]), four));
        }

        using(SlotBases.Enter([], []))
        {
            Assert.False(UnionEntry.NeedsFactory(new UnionType([unknownTag, StringType]), unknownTag));
        }
    }

    [Fact]
    public void AUnionsDefault_EntersItsVoid()
    {
        Assert.Equal("((Union_Int32_String_Void)(Standard.Void.Instance))", DefaultSynthesis.Expression(new UnionType([IntegerType, StringType, VoidType])));
        Assert.Equal("null", DefaultSynthesis.Expression(OptionalOf(IntegerType)));
        Assert.Null(DefaultSynthesis.Expression(new UnionType([IntegerType, StringType])));
    }

    [Fact]
    public void OnlyConstituentsSharingACSharpSpelling_ShareIt()
    {
        var mixed = new UnionType([Three, Five, StringType]);

        Assert.True(UnionEntry.SharesSpelling(Sized, Three));
        Assert.True(UnionEntry.SharesSpelling(mixed, Five));
        Assert.False(UnionEntry.SharesSpelling(mixed, StringType));
        Assert.False(UnionEntry.SharesSpelling(new UnionType([IntegerType, StringType]), IntegerType));
    }

    [Fact]
    public void ANullableAnnotation_DoesNotMakeTwoSpellingsDistinct()
    {
        var list = new ClassType("List<>", "System.Collections.Generic", new Scope(null), null, null!);
        var annotated = new ConstructedType(list, [OptionalOf(StringType)]);
        var plain = new ConstructedType(list, [StringType]);

        Assert.True(UnionEntry.SharesSpelling(new UnionType([annotated, plain]), plain));
    }

    [Fact]
    public void ASizedValue_EntersThroughTheFactoryOfItsOwnLength()
    {
        Assert.Equal("Union_Int32Array3_Int32Array5.FromInt32Array3", UnionEntry.Factory(Three, Sized));
        Assert.Equal("Union_Int32Array3_Int32Array5.FromInt32Array5", UnionEntry.Factory(Five, Sized));
    }

    [Fact]
    public void AnAlias_IsSeenThroughOnEitherSide()
    {
        Assert.Equal("Union_Int32Array3_Int32Array5.FromInt32Array3", UnionEntry.Factory(AliasOf("Three", Three), Sized));
        Assert.Equal("Union_Int32Array3_Int32Array5.FromInt32Array5", UnionEntry.Factory(Five, AliasOf("Sized", Sized)));
    }

    [Fact]
    public void AConstituentWithASpellingOfItsOwn_KeepsTheImplicitOperator()
    {
        Assert.Null(UnionEntry.Factory(StringType, new UnionType([Three, Five, StringType])));
        Assert.Null(UnionEntry.Factory(IntegerType, new UnionType([IntegerType, StringType])));
    }

    [Fact]
    public void AnIdenticalConstituent_IsChosenOverOneThatContainsIt()
    {
        var either = new UnionType([Three, Unsized]);

        Assert.Equal("Union_Int32Array_Int32Array3.FromInt32Array3", UnionEntry.Factory(Three, either));
        Assert.Equal("Union_Int32Array_Int32Array3.FromInt32Array", UnionEntry.Factory(Unsized, either));
    }

    [Theory]
    [InlineData("Standard")]
    [InlineData("System.Text.RegularExpressions")]
    public void AValueWhoseTypeIsNamedInBothSpellings_EntersItRatherThanAnotherTypeItReaches(string spelling)
    {
        static FunctionType reading(string @namespace, bool isPure)
        {
            var regex = new ClassType("Regex", @namespace, new Scope(null), null, null)
            {
                ClrMetadataName = "System.Text.RegularExpressions.Regex",
                Assembly = new MistAssembly("System.Text.RegularExpressions", MistAssemblyKind.Ambient),
            };
            return new FunctionType([regex], IntegerType, isPure);
        }

        var impure = reading(spelling, isPure: false);
        var union = new UnionType([impure, reading("Standard", isPure: true), reading("System.Text.RegularExpressions", isPure: true)]);

        Assert.EndsWith(".FromPureFunc_2_Regex_Int32", UnionEntry.Factory(reading(spelling, isPure: true), union));
        Assert.EndsWith(".FromFunc_2_Regex_Int32", UnionEntry.Factory(impure, union));
    }

    [Fact]
    public void AValueNoSingleConstituentClaims_IsLeftUnlowered()
    {
        Assert.Null(UnionEntry.Factory(Unsized, Sized));
    }

    [Fact]
    public void AValueALeaseQualifiedBaseAlsoClaims_EntersThroughTheOnlyUnqualifiedOne()
    {
        var page = HandBuiltModel.OwnedClass("Page");
        var definition = new AbstractType("IHolder<>", "Probe", new Scope(null), null, null);
        definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        var borrowed = new ConstructedType(definition, [ArrayOf(new QualifiedType(page, OwnershipKind.Borrowed), 1)]);
        var frozen = new ConstructedType(definition, [ArrayOf(new QualifiedType(page, OwnershipKind.Frozen), 1)]);
        var named = new AbstractType("INamed", "Probe", new Scope(null), null, null);
        var tagged = new AbstractType("ITagged", "Probe", new Scope(null), null, null);
        var holder = HandBuiltModel.Class("Holder");
        holder.BaseAbstractTypes.AddRange([borrowed, frozen, named, tagged]);

        Assert.Same(named, UnionEntry.Entered(holder, new UnionType([borrowed, named])));
        Assert.Same(borrowed, UnionEntry.Entered(holder, new UnionType([borrowed, StringType])));
        Assert.Null(UnionEntry.Entered(holder, new UnionType([borrowed, frozen])));
        Assert.Null(UnionEntry.Entered(holder, new UnionType([borrowed, named, tagged])));
        Assert.Null(UnionEntry.Entered(holder, new UnionType([named, tagged])));
    }

    [Fact]
    public void AQualifiedValueWhoseLengthIsUnproven_IsGivenNoLengthItCouldEnter()
    {
        var slots = new HandBuiltSlots();
        var row = HandBuiltModel.Class("Row<,>");
        var length = new TypeParameter("N", 1, row.Scope, row) { IsDependent = true, Domain = (MistType)slots.Int };
        row.TypeParametersList.AddRange([new TypeParameter("T", 0, row.Scope, row), length]);
        var lent = new QualifiedType(HandBuiltModel.OwnedClass("Page"), OwnershipKind.Borrowed);
        var three = new ConstructedType(row, [lent, slots.Literal(3)]);
        var five = new ConstructedType(row, [lent, slots.Literal(5)]);
        var counted = new ConstructedType(row, [lent, slots.Dependent("n")]);

        Assert.Same(three, UnionEntry.Entered(counted, new UnionType([three, StringType])));
        Assert.Null(UnionEntry.Entered(counted, new UnionType([three, five])));
    }

    [Fact]
    public void ATupleValue_IsRebuiltOnlyAroundTheElementsThatEnterThroughAFactory()
    {
        Assert.Equal("(Union_Int32Array3_Int32Array5.FromInt32Array3(t.Item1), t.Item2)",
            UnionEntry.Decomposed(TupleOf(Three, StringType), TupleOf(Sized, StringType), "t"));
        Assert.Equal("((Union_Int32Array3_Int32Array5.FromInt32Array5(t.Item1.Item1), t.Item1.Item2), t.Item2)",
            UnionEntry.Decomposed(TupleOf(TupleOf(Five, IntegerType), StringType), TupleOf(TupleOf(Sized, IntegerType), StringType), "t"));
        Assert.Null(UnionEntry.Decomposed(TupleOf(IntegerType, StringType), TupleOf(new UnionType([IntegerType, StringType]), StringType), "t"));
        Assert.Null(UnionEntry.Decomposed(TupleOf(Three, StringType), TupleOf(Three, StringType), "t"));
    }

    [Fact]
    public void ARefinedValue_EntersThroughTheFactoryOfItsOwnRefinement()
    {
        var (small, big) = Refinements();
        var either = new UnionType([big, small]);
        const string carrier = "Union_Int32_Big_Gt100_Int32_Small_Lt10";

        Assert.Equal($"{carrier}.FromInt32_Small_Lt10", UnionEntry.Factory(small, either));
        Assert.Equal($"{carrier}.FromInt32_Big_Gt100", UnionEntry.Factory(big, new UnionType([small, big])));
        Assert.Equal($"{carrier}.FromInt32_Small_Lt10", UnionEntry.Factory(AliasOf("Tiny", small), AliasOf("Either", either)));
    }

    [Fact]
    public void ARefinementBesideItsOwnBase_IsChosenByIdentity()
    {
        var (small, _) = Refinements();
        var beside = new UnionType([IntegerType, small]);

        Assert.Equal("Union_Int32_Int32_Small_Lt10.FromInt32_Small_Lt10", UnionEntry.Factory(small, beside));
        Assert.Equal("Union_Int32_Int32_Small_Lt10.FromInt32", UnionEntry.Factory(IntegerType, beside));
    }

    [Fact]
    public void AnUnrefinedValue_IsGivenNoRefinementItCouldEnter()
    {
        var (small, big) = Refinements();

        Assert.Null(UnionEntry.Factory(IntegerType, new UnionType([small, big])));
    }

    [Theory]
    [InlineData(3L, "FromInt32_Small_Lt10")]
    [InlineData(300L, "FromInt32_Big_Gt100")]
    public void AConstant_SelectsTheRefinementItSatisfies(long constant, string factory)
    {
        var h = new HandBuiltRefinements();
        var (small, big) = Refinements();
        var value = h.Literal(constant, IntegerType);
        var selected = UnionEntry.Refinements(value, new UnionType([small, big])).Where(refinement => RefinementDecision.Satisfies(value, refinement.Constituent));

        Assert.Equal([$"Union_Int32_Big_Gt100_Int32_Small_Lt10.{factory}"], selected.Select(refinement => refinement.Entry));
    }

    [Fact]
    public void AValueOfNoKnownConstant_IsProvedToSatisfyNoneOfItsRefinements()
    {
        var h = new HandBuiltRefinements();
        var (small, big) = Refinements();
        var value = CloneFragments.Ref(new LocalVariable("n", IntegerType));
        var refinements = UnionEntry.Refinements(value, new UnionType([small, big]));

        Assert.Equal(2, refinements.Count);
        Assert.DoesNotContain(refinements, refinement => RefinementDecision.Satisfies(value, refinement.Constituent));
        Assert.True(RefinementDecision.Satisfies(CloneFragments.Ref(new LocalVariable("s", h.Refine(IntegerType, ComparisonKind.LessThan, 5L, "Less"))), small));
    }

    [Fact]
    public void ARefinementOfTheValuesOwnType_IsAskedBeforeOneItConvertsTo()
    {
        var h = new HandBuiltRefinements();
        var high = h.Refine(h.Built.Type("Int64"), ComparisonKind.GreaterThan, 1000L, "High");
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 10L, "Small");
        var refinements = UnionEntry.Refinements(h.Literal(3000L), new UnionType([high, small]));

        var tiny = h.Refine(h.Built.Type("Byte"), ComparisonKind.LessThan, 5L, "Tiny");
        var fitting = UnionEntry.Refinements(h.Literal(3L), new UnionType([tiny, high]));

        Assert.Equal([small, high], refinements.Select(refinement => refinement.Constituent));
        Assert.Equal([tiny, high], fitting.Select(refinement => refinement.Constituent));
    }

    [Fact]
    public void AValueCSharpPlacesInAnUnrefinedConstituent_StaysThere()
    {
        var h = new HandBuiltRefinements();
        var (small, big) = Refinements();
        var (wide, real, narrow) = (h.Built.Type("Int64"), h.Built.Type("Double"), h.Built.Type("Byte"));
        var three = h.Literal(3L, IntegerType);
        var number = CloneFragments.Ref(new LocalVariable("n", IntegerType));
        var color = CloneFragments.Ref(new LocalVariable("c", HandBuiltModel.Enum("Color", IntegerType)));
        var placing = new UnionType([wide, real, small, big]);

        Assert.Empty(UnionEntry.Refinements(three, placing));
        Assert.Empty(UnionEntry.Refinements(number, placing));
        Assert.Empty(UnionEntry.Refinements(color, placing));
        Assert.Empty(UnionEntry.Refinements(three, new UnionType([narrow, small, big])));
        Assert.Equal(2, UnionEntry.Refinements(number, new UnionType([narrow, small, big])).Count);
    }

    [Theory]
    [InlineData(1, 2, true)]
    [InlineData('d', 'a', true)]
    [InlineData(200, 100, false)]
    public void ASumCSharpFolds_IsPlacedAsTheConstantItComesTo(object left, object right, bool fitsAByte)
    {
        var h = new HandBuiltRefinements();
        var (small, big) = Refinements();
        var operand = left is char ? h.Built.Type("Char") : IntegerType;
        var sum = new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(operand, left), BinaryOperatorKind.Add, HandBuiltModel.Literal(operand, right), IntegerType);

        Assert.Equal(fitsAByte, UnionEntry.Refinements(sum, new UnionType([h.Built.Type("Byte"), small, big])).Count == 0);
    }

    [Fact]
    public void ARefinementCSharpWouldChoose_IsAskedBeforeOneOfTheValuesOwnType()
    {
        var h = new HandBuiltRefinements();
        var (small, big) = Refinements();
        var low = h.Refine(h.Built.Type("Int64"), ComparisonKind.LessThan, 100L, "Low");
        var refinements = UnionEntry.Refinements(h.Literal(3L, IntegerType), new UnionType([small, big, low]));

        Assert.Equal([low, small, big], refinements.Select(refinement => refinement.Constituent));
    }

    [Fact]
    public void UnrefinedConstituentsOutrankedByARefinementOfTheValuesType_DoNotHoldIt()
    {
        var h = new HandBuiltRefinements();
        var (small, _) = Refinements();
        var high = h.Refine(h.Built.Type("Int64"), ComparisonKind.GreaterThan, 1000L, "High");
        var union = new UnionType([h.Built.Type("Single"), h.Built.Type("Double"), small, high]);

        Assert.Equal([small, high], UnionEntry.Refinements(h.Literal(3L, IntegerType), union).Select(refinement => refinement.Constituent));
    }

    [Fact]
    public void AValueItsTypeAlreadyPlaces_SelectsAmongNoRefinements()
    {
        var h = new HandBuiltRefinements();
        var (small, big) = Refinements();
        var three = h.Literal(3L, IntegerType);

        Assert.Empty(UnionEntry.Refinements(three, new UnionType([small, StringType])));
        Assert.Empty(UnionEntry.Refinements(three, new UnionType([small, big, IntegerType])));
        Assert.Empty(UnionEntry.Refinements(CloneFragments.Ref(new LocalVariable("s", small)), new UnionType([small, big])));
        Assert.Empty(UnionEntry.Refinements(three, small));
        Assert.Empty(UnionEntry.Refinements(three, null));
    }

    [Theory]
    [InlineData("root", "root", null)]
    [InlineData("middle", "root", "((Union_Root_String)((Root)v))")]
    [InlineData("leaf", "root", "((Union_Root_String)((Root)v))")]
    [InlineData("leaf", "root middle", "((Union_Middle_Root_String)((Middle)v))")]
    [InlineData("leaf", "middle root", "((Union_Middle_Root_String)((Middle)v))")]
    [InlineData("leaf", "leaf root", null)]
    public void ADerivedStruct_EntersACarrierAsTheNearestBaseItHolds(string from, string held, string? expected)
    {
        var root = HandBuiltModel.Struct("Root");
        var middle = HandBuiltModel.Struct("Middle");
        var leaf = HandBuiltModel.Struct("Leaf");
        middle.BaseType = root;
        leaf.BaseType = middle;
        var types = new Dictionary<string, IMistType> { ["root"] = root, ["middle"] = middle, ["leaf"] = leaf };
        var union = new UnionType([.. held.Split(' ').Select(name => types[name]), StringType]);

        var entering = BodyEmitter.EnteringBase(types[from], union);

        Assert.Equal(expected, entering is var (opening, closing) ? $"({opening}v{closing})" : null);
        Assert.Equal(expected ?? $"(({UnionCarrierNames.CarrierName(union)})(v))", $"({UnionEntry.Entering(types[from], union, "v")})");
    }

    [Fact]
    public void ARefStruct_EntersACarrierAsItsBaseBesideAnAbstractThatWouldBoxIt()
    {
        var contract = new AbstractType("IThing", "Probe", null, null, null);
        var root = HandBuiltModel.Struct("Root");
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.Modifiers = new MemberModifiers { IsRef = true };
        leaf.BaseType = root;
        leaf.BaseAbstractTypes.Add(contract);

        Assert.Same(root, UnionEntry.Entered(leaf, new UnionType([root, contract])));
    }

    [Fact]
    public void AnEnum_EntersACarrierOtherThanItsOwnAsTheValueItWraps()
    {
        var pair = new UnionType([IntegerType, StringType]);
        var color = HandBuiltModel.Enum("Color", IntegerType);
        var mixed = HandBuiltModel.Enum("Mixed", pair);
        var wider = new UnionType([BooleanType, IntegerType, StringType]);

        Assert.Same(IntegerType, UnionEntry.Unwrapped(color, pair));
        Assert.Same(pair, UnionEntry.Unwrapped(mixed, wider));
        Assert.Same(pair, UnionEntry.Unwrapped(AliasOf("Shade", mixed), AliasOf("Wider", wider)));
        Assert.Null(UnionEntry.Unwrapped(mixed, pair));
        Assert.Null(UnionEntry.Unwrapped(color, new UnionType([color, IntegerType])));
        Assert.Null(UnionEntry.Unwrapped(color, new UnionType([color, StringType])));
        Assert.Null(UnionEntry.Unwrapped(color, OptionalOf(IntegerType)));
        Assert.Null(UnionEntry.Unwrapped(color, IntegerType));
        Assert.Null(UnionEntry.Unwrapped(IntegerType, pair));
        Assert.Null(UnionEntry.Unwrapped(color, null));
    }

    [Fact]
    public void NoCarrierEntry_LowersNothing()
    {
        Assert.Null(UnionEntry.Factory(Three, null));
        Assert.Null(UnionEntry.Factory(Three, Three));
        Assert.Null(UnionEntry.Factory(Three, OptionalOf(Three)));
        Assert.Null(UnionEntry.Factory(Sized, new UnionType([Three, Five, StringType])));
    }

    private static (RefinedType Small, RefinedType Big) Refinements()
    {
        var h = new HandBuiltRefinements();
        return (h.Refine(IntegerType, ComparisonKind.LessThan, 10L, "Small"), h.Refine(IntegerType, ComparisonKind.GreaterThan, 100L, "Big"));
    }
}