using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What an array's or a span's size owes when its type is integral and the length's domain does not widen from it,
/// decided by <see cref="ArraySizes"/> over a hand-built Array, Span and ReadOnlySpan whose length slot is a
/// <c>ZeroOrPositiveInt</c>, and how <see cref="RefinementAnalyzer.DomainFinding"/> leaves such a size to that proof
/// while every other slot still takes a value by its type.
/// </summary>
[Trait("Tier", "1")]
public sealed class ArraySizeDecisionTests
{
    private const string NotAssignable = "MIST0280";

    private readonly HandBuiltSlots slots = new();
    private readonly TypeParameter length;

    public ArraySizeDecisionTests()
    {
        length = slots.Array.TypeParametersList[1];
        length.Domain = slots.ZeroOrPositive;
    }

    [Theory]
    [InlineData("UInt32")]
    [InlineData("Int64")]
    [InlineData("UInt64")]
    public void ASizeTheDomainDoesNotWidenFromOwesTheContractInsideTheDomainsRange(string size)
    {
        var owed = ArraySizes.Owed(length, slots.Refinements.Built.Type(size));

        Assert.NotNull(owed);
        Assert.Equal(Admitted.Between(0, int.MaxValue), owed.Values);
        Assert.Empty(owed.Bounds);
    }

    [Theory]
    [InlineData("SByte")]
    [InlineData("Byte")]
    [InlineData("Int16")]
    [InlineData("UInt16")]
    [InlineData("Int32")]
    public void ASizeTheDomainWidensFromOwesNothingHereAndKeepsTheContractsOwnRoute(string size)
    {
        Assert.Null(ArraySizes.Owed(length, slots.Refinements.Built.Type(size)));
    }

    [Theory]
    [InlineData("Char")]
    [InlineData("Boolean")]
    [InlineData("String")]
    public void ANonIntegralSizeDoesNotFillByValue(string size)
    {
        Assert.False(ArraySizes.Fills(length, slots.Refinements.Built.Type(size)));
        Assert.Null(ArraySizes.Owed(length, slots.Refinements.Built.Type(size)));
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("Int64")]
    [InlineData("UInt32")]
    [InlineData("Int16")]
    [InlineData("UInt16")]
    [InlineData("SByte")]
    [InlineData("Byte")]
    [InlineData("UInt64")]
    public void ANullableIntegralIsRefusedAsAnAllocationSizeAndAWrittenLength(string size)
    {
        var type = new UnionType([slots.Refinements.Built.Type(size), slots.Refinements.Built.Type("Void")]);

        Assert.True(ArraySizes.Refuses(length, type));
        Assert.True(ArraySizes.Refuses(SpanLength("Span"), type));
        Assert.True(ArraySizes.Refuses(SpanLength("ReadOnlySpan"), type));
        Assert.Equal(NotAssignable, RefinementAnalyzer.DomainFinding(length, Held(type))?.Number.Value);
        Assert.Equal(NotAssignable, RefinementAnalyzer.DomainFinding(length, Captured(type))?.Number.Value);
    }

    [Theory]
    [InlineData("String")]
    [InlineData("Boolean")]
    [InlineData("Double")]
    public void TheNullableCheckLeavesOtherNonOptionalTypesAlone(string size)
    {
        Assert.False(ArraySizes.Refuses(length, slots.Refinements.Built.Type(size)));
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("Int16")]
    [InlineData("Char")]
    [InlineData("UInt32")]
    [InlineData("Int64")]
    [InlineData("UInt64")]
    public void TheNullableCheckAdmitsANonOptionalIntegralOrCharacter(string size)
    {
        Assert.False(ArraySizes.Refuses(length, slots.Refinements.Built.Type(size)));
    }

    [Theory]
    [InlineData("IntPtr")]
    [InlineData("UIntPtr")]
    public void TheNullableCheckAdmitsANonOptionalNativeInteger(string size)
    {
        var type = new StructType(size, "System", null, null, null)
        {
            Assembly = MistAssembly.Ambient,
            ClrMetadataName = $"System.{size}",
        };
        var nullable = new UnionType([type, slots.Refinements.Built.Type("Void")]);

        Assert.False(ArraySizes.Refuses(length, type));
        Assert.True(ArraySizes.Refuses(length, nullable));
    }

    [Fact]
    public void AClrNullableIsRefusedAsAnAllocationSize()
    {
        var definition = new StructType("Nullable<>", "System", null, null, null)
        {
            Assembly = MistAssembly.Ambient,
            ClrMetadataName = "System.Nullable`1",
        };
        var type = new ConstructedType(definition, [slots.Int]);

        Assert.True(ArraySizes.Refuses(length, type));
        Assert.True(ArraySizes.Refuses(SpanLength("Span"), type));
        Assert.True(ArraySizes.Refuses(SpanLength("ReadOnlySpan"), type));
    }

    [Fact]
    public void TheNullableCheckAdmitsAnEnumBackedByLong()
    {
        var type = HandBuiltModel.Enum("Wide", slots.Refinements.Built.Type("Int64"));

        Assert.False(ArraySizes.Refuses(length, type));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheNullableCheckAdmitsATypesImplicitConversionToLong(bool referenceType)
    {
        ConcreteType type = referenceType ? HandBuiltModel.Class("Wide") : HandBuiltModel.Struct("Wide");
        _ = HandBuiltModel.Conversion(type, type, slots.Refinements.Built.Type("Int64"));

        Assert.False(ArraySizes.Refuses(length, type));
    }

    [Fact]
    public void ARefinedLongOwesTheSameAsItsBase()
    {
        var small = slots.Refinements.Between(slots.Refinements.Built.Type("Int64"), 0L, 100L, "SmallLong");

        Assert.Equal(Admitted.Between(0, int.MaxValue), ArraySizes.Owed(length, small)?.Values);
    }

    [Fact]
    public void ALongFillsNoOtherSlotByValue()
    {
        var other = HandBuiltSlots.Generic(HandBuiltModel.Class("Cell<>"), "N", slots.ZeroOrPositive).TypeParametersList[0];
        var wide = slots.Refinements.Built.Type("Int64");

        Assert.Null(ArraySizes.Owed(other, wide));
        Assert.Equal(NotAssignable, RefinementAnalyzer.DomainFinding(other, Held(wide))?.Number.Value);
        Assert.Equal(NotAssignable, RefinementAnalyzer.DomainFinding(other, Captured(wide))?.Number.Value);
    }

    [Theory]
    [InlineData("UInt32")]
    [InlineData("Int64")]
    [InlineData("UInt64")]
    public void AnIntegralParameterOrCaptureFillsTheArraysLengthWhateverItsType(string size)
    {
        var type = slots.Refinements.Built.Type(size);

        Assert.Null(RefinementAnalyzer.DomainFinding(length, Held(type)));
        Assert.Null(RefinementAnalyzer.DomainFinding(length, Captured(type)));
    }

    [Theory]
    [InlineData("String")]
    [InlineData("Boolean")]
    [InlineData("Char")]
    public void AValueOfAnotherKindIsStillRefusedAsTheArraysLength(string size)
    {
        var type = slots.Refinements.Built.Type(size);

        Assert.Equal(NotAssignable, RefinementAnalyzer.DomainFinding(length, Held(type))?.Number.Value);
        Assert.Equal(NotAssignable, RefinementAnalyzer.DomainFinding(length, Captured(type))?.Number.Value);
    }

    [Theory]
    [InlineData("Span", "UInt32")]
    [InlineData("Span", "Int64")]
    [InlineData("Span", "UInt64")]
    [InlineData("ReadOnlySpan", "UInt32")]
    [InlineData("ReadOnlySpan", "Int64")]
    [InlineData("ReadOnlySpan", "UInt64")]
    public void ASpansSizeOwesWhatAnArraysSizeOwes(string sequence, string size)
    {
        var span = SpanLength(sequence);
        var type = slots.Refinements.Built.Type(size);

        Assert.Equal(Admitted.Between(0, int.MaxValue), ArraySizes.Owed(span, type)?.Values);
        Assert.Null(RefinementAnalyzer.DomainFinding(span, Held(type)));
        Assert.Null(RefinementAnalyzer.DomainFinding(span, Captured(type)));
    }

    [Theory]
    [InlineData("Span", "Int16")]
    [InlineData("Span", "Int32")]
    [InlineData("ReadOnlySpan", "Byte")]
    [InlineData("ReadOnlySpan", "Int32")]
    public void ASpanSizeTheDomainWidensFromKeepsTheContractsOwnRoute(string sequence, string size)
    {
        Assert.Null(ArraySizes.Owed(SpanLength(sequence), slots.Refinements.Built.Type(size)));
    }

    [Theory]
    [InlineData("Span")]
    [InlineData("ReadOnlySpan")]
    public void AValueOfAnotherKindIsStillRefusedAsASpansLength(string sequence)
    {
        var span = SpanLength(sequence);
        var text = slots.Refinements.Built.Type("String");

        Assert.False(ArraySizes.Fills(span, text));
        Assert.Equal(NotAssignable, RefinementAnalyzer.DomainFinding(span, Captured(text))?.Number.Value);
    }

    private TypeParameter SpanLength(string sequence)
    {
        var slot = ((ClassType)((ConstructedType)slots.Refinements.Sequence(sequence)).Definition).TypeParametersList[1];
        slot.Domain = slots.ZeroOrPositive;
        return slot;
    }

    private ParameterValue Held(IMistType type)
    {
        return new ParameterValue(new Parameter("n", type), slots.Int, HandBuiltModel.Node());
    }

    private CapturedValue Captured(IMistType type)
    {
        return slots.Capture(new LocalVariable("m", type)).Value;
    }
}