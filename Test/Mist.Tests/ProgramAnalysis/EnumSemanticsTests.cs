using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class EnumSemanticsTests
{
    private readonly StructType number = new("Int32", "Standard", null, null, null);

    [Fact]
    public void ThePayloadUsesTheArgumentsOfTheEnclosingType()
    {
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("T", 0, new(null), box);
        box.TypeParametersList.Add(parameter);
        var code = new EnumType("Code", "Probe", null, box, null)
        {
            UnderlyingType = parameter,
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
        };
        var type = new ConstructedType(code, [], new ConstructedType(box, [number]));

        Assert.Same(number, EnumSemantics.Payload(type));
    }

    [Fact]
    public void PackedFlagsStillExposeTheirNumericPayloadWithoutANativeBacking()
    {
        var type = HandBuiltModel.Enum("Channels", number);
        type.IsFlags = true;
        type.Packing = new PackedRegion(HandBuiltModel.Node(), true, 3, null);

        Assert.Same(number, EnumSemantics.Payload(type));
    }

    [Fact]
    public void EqualityKeepsTheMemberButOrderingAndMixedNumbersReadThePayload()
    {
        var type = HandBuiltModel.Enum("Code", number);
        var boxed = new ClassType("Object", "System", null, null, null);

        Assert.Equal(EnumComparison.MemberOrPayload, EnumSemantics.Compare(type, type, BinaryOperatorKind.Equal));
        Assert.Equal(EnumComparison.Values, EnumSemantics.Compare(boxed, type, BinaryOperatorKind.Equal));
        Assert.Equal(EnumComparison.Values, EnumSemantics.Compare(boxed, boxed, BinaryOperatorKind.NotEqual));
        Assert.Equal(EnumComparison.Numbers, EnumSemantics.Compare(type, type, BinaryOperatorKind.LessThan));
        Assert.Equal(EnumComparison.Numbers, EnumSemantics.Compare(number, type, BinaryOperatorKind.Equal));
        Assert.Equal(EnumComparison.Numbers, EnumSemantics.Compare(type, number, BinaryOperatorKind.NotEqual));
        Assert.Null(EnumSemantics.Compare(number, number, BinaryOperatorKind.Equal));
    }

    [Fact]
    public void BoxedMemberTestsKeepTheNominalType()
    {
        var type = HandBuiltModel.Enum("Code", number);
        var boxed = new ClassType("Object", "System", null, null, null);

        Assert.True(EnumSemantics.TestsBox(boxed, type));
        Assert.False(EnumSemantics.TestsBox(boxed, number));
        Assert.False(EnumSemantics.TestsBox(number, type));
    }

    [Fact]
    public void LookupDoesNotMoveTheDefaultAheadOfAnEarlierEqualMember()
    {
        var type = HandBuiltModel.Enum("Code", number);
        var first = new EnumMember("First", false, HandBuiltModel.Literal(number, 5));
        var second = new EnumMember("Second", true, HandBuiltModel.Literal(number, 5));
        type.MembersList.AddRange([first, second]);

        Assert.Same(second, EnumSemantics.Default(type));
        Assert.Collection(EnumSemantics.Lookup(type, number).Candidates,
            member => Assert.Same(first, member), member => Assert.Same(second, member));
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, true)]
    [InlineData(3, false, true)]
    [InlineData(3, true, false)]
    public void OnlyAnInexactNonemptyFlagPatternTestsContainment(int bits, bool exact, bool contains)
    {
        var type = HandBuiltModel.Enum("Rights", number);
        type.IsFlags = true;
        var member = new EnumMember("Set", false, HandBuiltModel.Literal(number, bits));
        var bound = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(type), member.Name, type,
            member: new EnumMemberResult(member, type));
        var pattern = new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal, bound) { IsExactEquality = exact };

        Assert.Equal(contains ? EnumComparison.Contains : EnumComparison.Values,
            EnumSemantics.Compare(type, type, BinaryOperatorKind.Equal, pattern));
        Assert.Equal(EnumComparison.Values, EnumSemantics.Compare(type, type, BinaryOperatorKind.Equal));
    }

    [Fact]
    public void SkippedBitsAreAcceptedButNeverRetainedAndTheSignedTopBitIsAFlag()
    {
        var type = HandBuiltModel.Enum("Sign", new StructType("SByte", "Standard", null, null, null));
        type.IsFlags = true;
        type.Packing = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        type.FlagWidth = 8;
        type.OwnedFlags = 129;
        type.SkippedFlags = 2;

        var lookup = EnumSemantics.Lookup(type, type.UnderlyingType!);

        Assert.Equal((sbyte)-125, lookup.AllowedBits);
        Assert.Equal((sbyte)-127, lookup.RetainedBits);
    }

    [Fact]
    public void AProjectedSetKeepsUnnamedBitsButOnlyIteratesDistinctNamedSingleBits()
    {
        var type = HandBuiltModel.Enum("Rights", number);
        type.IsFlags = true;
        var high = new EnumMember("High", false, HandBuiltModel.Literal(number, 4));
        var low = new EnumMember("Low", false, HandBuiltModel.Literal(number, 1));
        type.MembersList.AddRange([high, new EnumMember("Both", false, HandBuiltModel.Literal(number, 5)), low,
            new EnumMember("Alias", false, HandBuiltModel.Literal(number, 1))]);

        Assert.Equal([low, high], EnumSemantics.Round(type));
        Assert.Null(EnumSemantics.Lookup(type, number).AllowedBits);
    }

    [Fact]
    public void WideningReadsTheNumberButAnOptionalOfTheEnumKeepsTheMember()
    {
        var type = HandBuiltModel.Enum("Code", number);
        var wide = new StructType("Int64", "Standard", null, null, null);
        var optional = new UnionType([type, new StructType("Void", "Standard", null, null, null)]);

        Assert.Collection(ValueConversions.Route(type, wide)!,
            step => Assert.Equal((ValueConversion.EnumValue, number), step),
            step => Assert.Equal((ValueConversion.Widen, wide), step));
        Assert.Equal((ValueConversion.Present, optional), Assert.Single(ValueConversions.Route(type, optional)!));
        Assert.Null(ValueConversions.Route(number, type));
    }
}