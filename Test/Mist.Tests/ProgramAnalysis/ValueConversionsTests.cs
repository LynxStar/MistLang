using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ValueConversionsTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType number;
    private readonly ClassType wide;
    private readonly ClassType other = Class("Other");

    public ValueConversionsTests()
    {
        number = model.Type("Int32");
        wide = model.Type("Int64");
    }

    [Fact]
    public void NestedNumericCopiesVisitEachDeclaredSourceBeforeWidening()
    {
        var primitive = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        StructType copy(string name, StructType source)
        {
            var result = Struct(name);
            result.CloneSource = primitive;
            result.CloneSourceType = source;
            result.FieldsList.Add(new Field("Value", primitive, default, default) { DeclaringType = result });
            result.CastOperatorsList.Add(new CastOperator(source, new Parameter("value", result), true, default) { CopiesClone = true });
            return result;
        }

        var inner = copy("Inner", primitive);
        var outer = copy("Outer", inner);

        Assert.Collection(ValueConversions.Route(outer, wide)!,
            step => Assert.Equal((ValueConversion.Clone, inner), step),
            step => Assert.Equal((ValueConversion.Clone, primitive), step),
            step => Assert.Equal((ValueConversion.Widen, wide), step));
    }

    [Fact]
    public void ACompletePacketConvertsExplicitlyAndDecodingRequiresAnOptional()
    {
        var packet = Struct("Packet");
        var octet = new StructType("Byte", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var field = new Field("Value", octet, default, default) { DeclaringType = packet };
        packet.FieldsList.Add(field);
        var region = new PackedRegion(Node(), true, 1, null);
        packet.PackedRegions.Add(region);
        var optional = new UnionType([packet, model.Type("Void")]);

        Assert.Null(ValueConversions.Route(packet, number, explicitCast: true));
        region.Entries.Add(new PackedEntry(field, 0, Node()));

        Assert.Null(ValueConversions.Route(packet, number));
        Assert.Null(ValueConversions.Route(number, packet, explicitCast: true));
        Assert.Equal((ValueConversion.PackNumber, number), Assert.Single(ValueConversions.Route(packet, number, explicitCast: true)!));
        Assert.Equal((ValueConversion.UnpackNumber, optional), Assert.Single(ValueConversions.Route(number, optional, explicitCast: true)!));
    }

    [Fact]
    public void AnEstablishedRefinementAndAnArrayLengthNeedNoValueChange()
    {
        var array = model.Type("Array<,>");
        var sized = new ConstructedType(array, [number, new LiftedType(number, 2L)]);
        var unsized = new ConstructedType(array, [number, new UnknownValueType(number)]);
        var different = new ConstructedType(array, [wide, new UnknownValueType(number)]);

        Assert.Equal(ValueConversion.Retype, ValueConversions.Direct(Refined(number), number));
        Assert.Equal(ValueConversion.Retype, ValueConversions.Direct(sized, unsized));
        Assert.Null(ValueConversions.Direct(sized, different));
    }

    [Fact]
    public void AClosedBaseUsesTheReceiversArguments()
    {
        var parent = Class("Parent");
        var child = Class("Child");
        var parameter = new TypeParameter("T", 0, new(null), child);
        child.TypeParametersList.Add(parameter);
        child.BaseType = new ConstructedType(parent, [parameter]);
        var receiver = new ConstructedType(child, [number]);

        Assert.Equal(ValueConversion.Upcast, ValueConversions.Direct(receiver, new ConstructedType(parent, [number])));
        Assert.Null(ValueConversions.Direct(receiver, new ConstructedType(parent, [wide])));
    }

    [Fact]
    public void WideningANumberDoesNotPreserveItsTypeForATest()
    {
        Assert.Equal(ValueConversion.Widen, ValueConversions.Direct(number, wide));
        Assert.Null(ValueConversions.Direct(wide, number));
        Assert.False(ValueConversions.Preserves(number, wide));
        Assert.False(ValueConversions.KnownTest(number, wide, varies: true));
        Assert.Null(ValueConversions.KnownTest(number, wide, varies: false));
    }

    [Fact]
    public void TheUnitValueDoesNotEnterAUnionAsAnOrdinaryStruct()
    {
        var unit = new StructType("Void", "Standard", null, null, null);
        var union = new UnionType([other, number, unit]);

        Assert.Null(ValueConversions.Route(unit, union));
        Assert.Null(ValueConversions.KnownTest(unit, number, varies: true));
    }

    [Fact]
    public void AnUpcastSucceedsButTheReverseNeedsTheActualInstance()
    {
        var derived = Class("Derived", other);

        Assert.True(ValueConversions.KnownTest(derived, other, varies: false));
        Assert.True(ValueConversions.KnownTest(derived, UnknownType.Instance, varies: true));
        Assert.Null(ValueConversions.KnownTest(other, derived, varies: true));
        Assert.False(ValueConversions.KnownTest(Struct("A"), Struct("B"), varies: true));
    }

    [Fact]
    public void AnOptionalConvertsBeforeEnteringItsPayload()
    {
        var optional = new UnionType([wide, model.Type("Void")]);

        Assert.Collection(ValueConversions.Route(number, optional)!,
            step => Assert.Equal((ValueConversion.Widen, wide), step),
            step => Assert.Equal((ValueConversion.Present, optional), step));
        Assert.Null(ValueConversions.Route(other, optional));
    }

    [Fact]
    public void ExactMembershipWinsOverWideningAndTwoWideningsAreAmbiguous()
    {
        var exact = new UnionType([wide, number]);
        var ambiguous = new UnionType([wide, model.Type("Double")]);

        Assert.Same(number, ValueConversions.Entered(new UnionConversion(number, exact, [])));
        Assert.Equal((ValueConversion.Enter, exact), Assert.Single(ValueConversions.Route(number, exact)!));
        Assert.Null(ValueConversions.Route(number, ambiguous));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedEntrySettlesTwoTupleRoutesOnlyWithoutARefinement(bool refined)
    {
        var source = new TupleType([number, number]);
        var narrow = new TupleType([number, refined ? Refined(number) : wide]);
        var broad = new TupleType([wide, wide]);
        var target = new UnionType([broad, narrow]);
        var conversion = new UnionConversion(source, target,
            [new(broad, broad, EntryOutcome.RuledOut, []), new(narrow, narrow, EntryOutcome.Selected, [])]);

        Assert.Same(refined ? null : narrow, ValueConversions.Entered(conversion));
    }

    [Fact]
    public void EntryUsesTheOnlyAdmittingMember()
    {
        var union = new UnionType([other, wide]);

        Assert.Collection(ValueConversions.Route(number, union)!,
            step => Assert.Equal((ValueConversion.Widen, wide), step),
            step => Assert.Equal((ValueConversion.Enter, union), step));
    }

    [Fact]
    public void SpreadingReusesExactEntriesAndMapsOnlyThePresentPayload()
    {
        var unit = model.Type("Void");
        var source = new UnionType([number, unit]);
        var wider = new UnionType([other, number, unit]);
        var changed = new UnionType([other, wide, unit]);

        Assert.Equal((ValueConversion.Spread, wider), Assert.Single(ValueConversions.Route(source, wider)!));
        Assert.Equal((ValueConversion.MapPresent, changed), Assert.Single(ValueConversions.Route(source, changed)!));
        Assert.Null(ValueConversions.Route(source, new UnionType([other, unit])));
    }

    [Fact]
    public void AStructChangesStorageBeforeEnteringAnOptional()
    {
        var packet = Struct("Packet");
        var size = new TypeParameter("N", 0, new(null), packet) { IsDependent = true, Domain = number };
        packet.TypeParametersList.Add(size);
        var literal = new ConstructedType(packet, [new LiftedType(number, 5L)]);
        var variable = new ConstructedType(packet, [new UnknownValueType(number)]);
        var target = new UnionType([variable, model.Type("Void")]);

        Assert.Collection(ValueConversions.Route(literal, target)!,
            step => Assert.Equal((ValueConversion.Storage, variable), step),
            step => Assert.Equal((ValueConversion.Present, target), step));
    }

    [Fact]
    public void TupleConversionRequiresARouteAtEachPositionAndTheSameArity()
    {
        var source = new TupleType([number, other]);
        var target = new TupleType([wide, UnknownType.Instance]);

        Assert.Equal((ValueConversion.Tuple, target), Assert.Single(ValueConversions.Route(source, target)!));
        Assert.Null(ValueConversions.Route(source, new TupleType([wide, wide])));
        Assert.Null(ValueConversions.Route(source, new TupleType([wide])));
    }

    [Fact]
    public void OnlyAnExplicitCastCanNarrowANonconstantNumber()
    {
        Assert.Null(ValueConversions.Route(wide, number));
        Assert.Equal((ValueConversion.Number, number), Assert.Single(ValueConversions.Route(wide, number, explicitCast: true)!));
    }

    [Fact]
    public void AUnionRemapsOnlyIfEveryEntryCanReachTheDestination()
    {
        var source = new UnionType([number, other]);
        var target = new UnionType([wide, other]);

        Assert.Equal((ValueConversion.MapUnion, target), Assert.Single(ValueConversions.Route(source, target)!));
        Assert.Null(ValueConversions.Route(source, new UnionType([wide, Class("Unrelated")])));
    }

    [Fact]
    public void AnErasedClassClosingStillTestsItsLiteralValue()
    {
        var cell = Class("Cell");
        var slot = new TypeParameter("N", 0, new(null), cell) { IsDependent = true, Domain = number };
        cell.TypeParametersList.Add(slot);
        var subject = new ConstructedType(cell, [new UnknownValueType(number)]);
        var target = new ConstructedType(cell, [new LiftedType(number, 5L)]);

        var test = Assert.Single(RuntimeValues.Tests(subject, target, null)!);
        Assert.Same(slot, test.Slot);
        Assert.Equal(new SlotInterval(5, 5), Assert.Single(test.Intervals));
    }

    [Fact]
    public void AConvertedRegexYieldsItsPatternOnlyWhenEnteringOptionalText()
    {
        var regex = model.Type("Regex");
        var text = model.Type("String");
        var unit = model.Type("Void");
        var optionalText = new UnionType([text, unit]);
        var optionalRegex = new UnionType([regex, unit]);

        Assert.Equal([(ValueConversion.RegexText, text), (ValueConversion.Present, optionalText)], ValueConversions.Route(regex, optionalText));
        Assert.Equal((ValueConversion.Present, optionalRegex), Assert.Single(ValueConversions.Route(regex, optionalRegex)!));
    }
}