using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What an array's size owes when its type is integral and the length's domain does not widen from it, decided by
/// <see cref="ArraySizes"/> over a hand-built Array whose length slot is a <c>ZeroOrPositiveInt</c>, and how
/// <see cref="RefinementAnalyzer.DomainFinding"/> leaves such a size to that proof while every other slot still
/// takes a value by its type.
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
    public void ASizeThatIsNotIntegralIsNotAnArraySize(string size)
    {
        Assert.False(ArraySizes.Fills(length, slots.Refinements.Built.Type(size)));
        Assert.Null(ArraySizes.Owed(length, slots.Refinements.Built.Type(size)));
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

    private ParameterValue Held(IMistType type)
    {
        return new ParameterValue(new Parameter("n", type), slots.Int, HandBuiltModel.Node());
    }

    private CapturedValue Captured(IMistType type)
    {
        return slots.Capture(new LocalVariable("m", type)).Value;
    }
}