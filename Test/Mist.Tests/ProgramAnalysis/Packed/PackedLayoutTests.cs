using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "1")]
public sealed class PackedLayoutTests
{
    private readonly PackedFragments f = new();

    [Fact]
    public void EntriesTakeTheBitsInTheOrderWrittenFromTheLowest()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt16");
        _ = PackedFragments.Add(group, "Enabled", f.Bool);
        _ = PackedFragments.Add(group, "Ready", f.Bool);
        _ = group.Reserve(2);
        _ = PackedFragments.Add(group, "Level", f.Range(0, 7), 3);
        _ = PackedFragments.Add(group, "State", f.Mode, 2);

        var layout = PackedLayout.Of(group);

        Assert.Empty(layout.Refusals);
        Assert.Equal(16, layout.StorageBits);
        Assert.Equal(9, layout.UsedBits);
        Assert.Equal([("Enabled", 0, 1), ("Ready", 1, 1), ("Level", 4, 3), ("State", 7, 2)], layout.Fields.Select(field => (field.Property.Name, field.Slot.Offset, field.Slot.Width)));
        Assert.Equal([PackedKind.Flag, PackedKind.Flag, PackedKind.Number, PackedKind.Variant], layout.Fields.Select(field => field.Kind));
        Assert.Equal(0xFE0CUL, layout.ReservedMask);
        Assert.Equal(0xFFFFUL, layout.StorageMask);
        Assert.Equal(0UL, layout.DefaultMask);
    }

    [Theory]
    [InlineData("Byte", 8, false)]
    [InlineData("SByte", 8, true)]
    [InlineData("UInt16", 16, false)]
    [InlineData("Int16", 16, true)]
    [InlineData("UInt32", 32, false)]
    [InlineData("Int32", 32, true)]
    [InlineData("UInt64", 64, false)]
    [InlineData("Int64", 64, true)]
    public void EachWholeNumberTypeIsStorageOfItsSizeAndAFieldOfItsSize(string name, int bits, bool negative)
    {
        var group = f.Group(PackedFragments.Holder(), name);
        _ = PackedFragments.Add(group, "Whole", f.Of(name));

        var layout = PackedLayout.Of(group);
        var field = Assert.Single(layout.Fields);

        Assert.Empty(layout.Refusals);
        Assert.Equal((bits, negative), (layout.StorageBits, layout.StorageSigned));
        Assert.Equal(new PackedSlot(0, bits, negative), field.Slot);
        Assert.True(field.EveryPatternIsAValue);
        Assert.Equal(0UL, layout.ReservedMask);
    }

    [Theory]
    [InlineData(0, 7, 3, false)]
    [InlineData(0, 8, 4, false)]
    [InlineData(1, 9, 4, false)]
    [InlineData(-4, 3, 3, true)]
    [InlineData(-5, 3, 4, true)]
    [InlineData(0, 0, 1, false)]
    public void ARangeNeedsTheFewestBitsThatHoldItAndIsSignedWhenItGoesBelowZero(long low, long high, int needed, bool negative)
    {
        var group = f.Group(PackedFragments.Holder(), "UInt32");
        _ = PackedFragments.Add(group, "Level", f.Range(low, high), needed, f.Number(low));

        var layout = PackedLayout.Of(group);
        var field = Assert.Single(layout.Fields);

        Assert.Empty(layout.Refusals);
        Assert.Equal((needed, negative), (field.Slot.Width, field.Slot.Signed));
        Assert.Equal([new PackedRange(low, high)], field.Admitted.AsEnumerable());

        var narrow = f.Group(PackedFragments.Holder(), "UInt32");
        _ = PackedFragments.Add(narrow, "Level", f.Range(low, high), needed - 1, f.Number(low));
        Assert.Equal(needed > 1 ? [ProgramAnalysisDiagnostics.PackedWidthTooSmall] : [ProgramAnalysisDiagnostics.PackedWidthOutOfRange], PackedLayout.Of(narrow).Refusals.Select(refusal => refusal.Descriptor));
    }

    [Fact]
    public void AnEnumIsMeasuredFromItsLowestAndHighestMemberAndAdmitsOnlyItsMembers()
    {
        var sparse = f.Enum("Sparse", ("Low", -2, false), ("Zero", 0, true), ("Five", 5, false), ("Six", 6, false));
        var group = f.Group(PackedFragments.Holder(), "UInt32");
        _ = PackedFragments.Add(group, "Which", sparse, 4);

        var field = Assert.Single(PackedLayout.Of(group).Fields);

        Assert.Empty(PackedLayout.Of(group).Refusals);
        Assert.Equal(PackedKind.Variant, field.Kind);
        Assert.True(field.Slot.Signed);
        Assert.Equal([new PackedRange(-2, -2), new PackedRange(0, 0), new PackedRange(5, 6)], field.Admitted.AsEnumerable());
        Assert.False(field.EveryPatternIsAValue);
        Assert.Equal([true, true, true, true, false, false, false], new long[] { -2, 0, 5, 6, -1, 1, 7 }.Select(value => field.Admits(field.Slot.Bits(value))));
    }

    [Fact]
    public void AWiderWidthThanNeededIsKeptAndAdmitsNoMoreValues()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt32");
        _ = PackedFragments.Add(group, "State", f.Mode, 4);
        _ = PackedFragments.Add(group, "Delta", f.Range(-4, 3), 6);
        _ = PackedFragments.Add(group, "Wide", f.Int, 40);

        var layout = PackedLayout.Of(group);

        Assert.Equal([(0, 4, false), (4, 6, true), (10, 40, true)], layout.Fields.Select(field => (field.Slot.Offset, field.Slot.Width, field.Slot.Signed)));
        Assert.Equal([false, false, false], layout.Fields.Select(field => field.EveryPatternIsAValue));
        Assert.False(layout.Fields[0].Admits(3));
        Assert.True(layout.Fields[1].Admits(layout.Fields[1].Slot.Bits(-4)));
        Assert.False(layout.Fields[1].Admits(layout.Fields[1].Slot.Bits(-5)));
        Assert.False(layout.Fields[1].Admits(4));
        Assert.True(layout.Fields[2].Admits(layout.Fields[2].Slot.Bits(int.MinValue)));
        Assert.False(layout.Fields[2].Admits(layout.Fields[2].Slot.Bits((long)int.MaxValue + 1)));
    }

    [Fact]
    public void AFieldStartsAtItsInitializerOrAtTheDefaultOfItsType()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt32");
        var mode = f.Enum("Mode", ("Idle", 0, false), ("Active", 1, true), ("Paused", 2, false));
        _ = PackedFragments.Add(group, "Plain", f.Bool);
        _ = PackedFragments.Add(group, "On", f.Bool, null, f.H.Literal(true));
        _ = PackedFragments.Add(group, "State", mode, 2);
        _ = PackedFragments.Add(group, "Other", mode, 2, PackedFragments.Member(mode, "Paused"));
        _ = PackedFragments.Add(group, "Level", f.Range(0, 7), 3, f.Number(5));
        _ = PackedFragments.Add(group, "Delta", f.Range(-4, 3), 3, f.Number(-3));
        _ = PackedFragments.Add(group, "Count", f.Of("Byte"));

        var layout = PackedLayout.Of(group);

        Assert.Empty(layout.Refusals);
        Assert.Equal([0UL, 1UL, 1UL, 2UL, 5UL, 5UL, 0UL], layout.Fields.Select(field => field.Slot.DefaultBits));
        Assert.Equal(0b0_101_101_10_01_1_0UL, layout.DefaultMask);
        Assert.All(layout.Fields, field => Assert.Equal(field.Slot.DefaultBits, field.Slot.Read(0)));
    }

    [Fact]
    public void ANumberIsAValueWhenEveryFieldAdmitsItsBitsAndNoOtherBitIsOn()
    {
        var kind = f.Enum("Kind", ("Data", 0, true), ("Ack", 1, false), ("Nack", 2, false), ("Ping", 3, false), ("Pong", 4, false));
        var group = f.Group(PackedFragments.Holder(), "UInt16");
        _ = PackedFragments.Add(group, "Version", f.Range(0, 15), 4);
        _ = group.Reserve(1);
        _ = PackedFragments.Add(group, "Kind", kind, 3);
        _ = PackedFragments.Add(group, "Length", f.Of("Byte"));

        var layout = PackedLayout.Of(group);

        Assert.Equal(0x0010UL, layout.ReservedMask);
        Assert.True(layout.Admits(10851));
        Assert.True(layout.Admits(51299));
        Assert.True(layout.Admits(0));
        Assert.True(layout.Admits(0xFF8F));
        Assert.False(layout.Admits(10979));
        Assert.False(layout.Admits(10867));
        Assert.False(layout.Admits(0x1_0000));
        Assert.Equal((3UL, 3UL, 42UL), (layout.Fields[0].Slot.Read(10851), layout.Fields[1].Slot.Read(10851), layout.Fields[2].Slot.Read(10851)));
        Assert.Equal(51299UL, layout.Fields[2].Slot.Write(10851, 200));
    }

    [Fact]
    public void BitsAboveTheLastFieldAreReservedAndTheHighestBitCanBeAField()
    {
        var partial = f.Group(PackedFragments.Holder(), "Byte");
        _ = PackedFragments.Add(partial, "A", f.Bool);
        _ = PackedFragments.Add(partial, "B", f.Bool);
        _ = PackedFragments.Add(partial, "C", f.Bool);
        var full = f.Group(PackedFragments.Holder(), "Int64");
        _ = full.Reserve(63);
        _ = PackedFragments.Add(full, "Top", f.Bool);

        Assert.Equal(0xF8UL, PackedLayout.Of(partial).ReservedMask);
        Assert.True(PackedLayout.Of(partial).Admits(7));
        Assert.False(PackedLayout.Of(partial).Admits(200));
        Assert.Empty(PackedLayout.Of(full).Refusals);
        Assert.Equal(63, PackedLayout.Of(full).Fields[0].Slot.Offset);
        Assert.True(PackedLayout.Of(full).Admits(1UL << 63));
        Assert.False(PackedLayout.Of(full).Admits(1));
    }

    [Fact]
    public void ARefinedSixtyFourBitNumberKeepsItsRange()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt64");
        _ = PackedFragments.Add(group, "Big", f.H.Refine(f.Of("UInt64"), ComparisonKind.GreaterThanOrEqual, 0L), 64);

        var field = Assert.Single(PackedLayout.Of(group).Fields);

        Assert.Empty(PackedLayout.Of(group).Refusals);
        Assert.Equal([new PackedRange(0, ulong.MaxValue)], field.Admitted.AsEnumerable());
        Assert.True(field.EveryPatternIsAValue);
    }

    [Theory]
    [InlineData("<=", 9223372036854775807UL, 0UL, 9223372036854775807UL)]
    [InlineData("<", 9223372036854775807UL, 0UL, 9223372036854775806UL)]
    [InlineData(">", 9223372036854775807UL, 9223372036854775808UL, ulong.MaxValue)]
    [InlineData(">=", 9223372036854775807UL, 9223372036854775807UL, ulong.MaxValue)]
    [InlineData("<=", 10000000000000000000UL, 0UL, 10000000000000000000UL)]
    [InlineData(">=", 10000000000000000000UL, 10000000000000000000UL, ulong.MaxValue)]
    [InlineData("<", ulong.MaxValue, 0UL, ulong.MaxValue - 1)]
    [InlineData("<=", ulong.MaxValue, 0UL, ulong.MaxValue)]
    [InlineData("==", 9223372036854775808UL, 9223372036854775808UL, 9223372036854775808UL)]
    [InlineData("<=", 0UL, 0UL, 0UL)]
    public void AnUnsignedSixtyFourBitRangeEndsWhereItSaysOnEitherSideOfTheLargestSignedNumber(string written, ulong bound, ulong low, ulong high)
    {
        var whole = f.Of("UInt64");
        var kind = written switch
        {
            "<=" => ComparisonKind.LessThanOrEqual,
            "<" => ComparisonKind.LessThan,
            ">=" => ComparisonKind.GreaterThanOrEqual,
            ">" => ComparisonKind.GreaterThan,
            _ => ComparisonKind.Equal,
        };
        var group = f.Group(PackedFragments.Holder(), "UInt64");
        _ = PackedFragments.Add(group, "Big", f.H.Refine(whole, kind, f.H.Literal(bound, whole)), 64, low == 0 ? null : f.H.Literal(low, whole));

        var layout = PackedLayout.Of(group);
        var field = Assert.Single(layout.Fields);

        Assert.Empty(layout.Refusals);
        Assert.Equal([new PackedRange(low, high)], field.Admitted.AsEnumerable());
        Assert.Equal(low, field.Slot.DefaultBits);
        Assert.True(layout.Admits(low));
        Assert.True(layout.Admits(high));
        Assert.Equal(low == 0, layout.Admits(0));
        Assert.Equal(high == ulong.MaxValue, layout.Admits(ulong.MaxValue));
        if(low > 0)
        {
            Assert.False(layout.Admits(low - 1));
        }

        if(high < ulong.MaxValue)
        {
            Assert.False(layout.Admits(high + 1));
        }
    }

    [Fact]
    public void AnUnsignedSixtyFourBitRangeIsReadThroughEveryRefinementBeneathIt()
    {
        var whole = f.Of("UInt64");
        var most = f.H.Refine(whole, ComparisonKind.LessThanOrEqual, f.H.Literal(10000000000000000000UL, whole), "Most");
        var upper = f.H.Refine(most, ComparisonKind.GreaterThan, f.H.Literal(9223372036854775807UL, whole), "Upper");
        var holed = HandBuiltRefinements.RefinePattern(upper, new NegatedPattern(HandBuiltModel.Node(), whole, f.H.Compare(whole, ComparisonKind.Equal, f.H.Literal(9300000000000000000UL, whole))), "Holed");
        var group = f.Group(PackedFragments.Holder(), "UInt64");
        _ = PackedFragments.Add(group, "Big", holed, 64, f.H.Literal(9223372036854775808UL, whole));

        var layout = PackedLayout.Of(group);
        var field = Assert.Single(layout.Fields);

        Assert.Empty(layout.Refusals);
        Assert.Equal(
            [new PackedRange(9223372036854775808UL, 9299999999999999999UL), new PackedRange(9300000000000000001UL, 10000000000000000000UL)],
            field.Admitted.AsEnumerable());
        Assert.False(layout.Admits(9223372036854775807UL));
        Assert.False(layout.Admits(9300000000000000000UL));
        Assert.False(layout.Admits(10000000000000000001UL));
        Assert.True(layout.Admits(9300000000000000001UL));
    }

    [Fact]
    public void AnUnsignedSixtyFourBitRangeWithABoundThatIsNoConstantHasNoWidth()
    {
        var whole = f.Of("UInt64");
        var group = f.Group(PackedFragments.Holder(), "UInt64");
        _ = PackedFragments.Add(group, "Big", f.H.Refine(whole, ComparisonKind.LessThan, HandBuiltRefinements.Local(whole, "limit")), 64);

        Assert.Equal([ProgramAnalysisDiagnostics.PackedFieldNoFixedWidth], PackedLayout.Of(group).Refusals.Select(refusal => refusal.Descriptor));
    }

    [Theory]
    [InlineData("String")]
    [InlineData("Double")]
    [InlineData("Char")]
    [InlineData("Single")]
    public void ATypeWithNoFixedNumberOfBitsIsRefusedAndTakesNone(string name)
    {
        var group = f.Group(PackedFragments.Holder(), "UInt16");
        _ = PackedFragments.Add(group, "Odd", f.Of(name));
        _ = PackedFragments.Add(group, "After", f.Bool);

        var layout = PackedLayout.Of(group);
        var refusal = Assert.Single(layout.Refusals);

        Assert.Same(ProgramAnalysisDiagnostics.PackedFieldNoFixedWidth, refusal.Descriptor);
        Assert.Same(group.Entries[0], refusal.Entry);
        Assert.Equal(new NameValue("Odd"), refusal.Values[0]);
        Assert.Equal(0, Assert.Single(layout.Fields).Slot.Offset);
    }

    [Fact]
    public void AStructATypeParameterAForeignEnumARefinedBoolAndAnUnreadableRangeHaveNoFixedWidth()
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "UInt64");
        var foreign = HandBuiltModel.Enum("FileAttributes", f.Int);
        foreign.MembersList.Add(new ProgramModel.Model.Members.EnumMember("ReadOnly", false, HandBuiltModel.Literal(f.Int, 1L)));
        var textual = f.Enum("Named");
        textual.MembersList.Add(new ProgramModel.Model.Members.EnumMember("First", true, f.H.Literal("first")));
        _ = PackedFragments.Add(group, "Inner", HandBuiltModel.Struct("Inner"));
        _ = PackedFragments.Add(group, "Open", new TypeParameter("T", 0, owner.Scope, owner));
        _ = PackedFragments.Add(group, "Foreign", foreign, 1);
        _ = PackedFragments.Add(group, "Truth", HandBuiltRefinements.RefinePattern(f.Bool, f.H.Compare(f.Bool, ComparisonKind.Equal, true)), 1);
        _ = PackedFragments.Add(group, "Vague", HandBuiltModel.Refined(f.Int, "Vague"), 3);
        _ = PackedFragments.Add(group, "Text", textual, 1);
        _ = PackedFragments.Add(group, "None", f.Enum("None"), 1);
        _ = PackedFragments.Add(group, "Never", f.Range(5, 4), 1);

        var layout = PackedLayout.Of(group);

        Assert.Empty(layout.Fields);
        Assert.Equal(Enumerable.Repeat(ProgramAnalysisDiagnostics.PackedFieldNoFixedWidth, 8), layout.Refusals.Select(refusal => refusal.Descriptor));
        Assert.Equal(group.Entries, layout.Refusals.Select(refusal => refusal.Entry));
    }

    [Fact]
    public void ARangeAndAnEnumWriteTheirWidthAndABoolAndAWholeNumberNeedNot()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt64");
        _ = PackedFragments.Add(group, "Flag", f.Bool);
        _ = PackedFragments.Add(group, "Count", f.Of("Byte"));
        _ = PackedFragments.Add(group, "Level", f.Range(0, 7, "Priority"));
        _ = PackedFragments.Add(group, "State", f.Mode);

        var layout = PackedLayout.Of(group);

        Assert.Equal([ProgramAnalysisDiagnostics.PackedWidthNotWritten, ProgramAnalysisDiagnostics.PackedWidthNotWritten], layout.Refusals.Select(refusal => refusal.Descriptor));
        Assert.Equal([group.Entries[2], group.Entries[3]], layout.Refusals.Select(refusal => refusal.Entry));
        Assert.Equal([new NameValue("Level"), new QuantityValue(3), new TextValue("Priority Level : 3;")], new[] { layout.Refusals[0].Values[0], layout.Refusals[0].Values[2], layout.Refusals[0].Values[3] });
        Assert.Equal([new NameValue("State"), new QuantityValue(2), new TextValue("Mode State : 2;")], new[] { layout.Refusals[1].Values[0], layout.Refusals[1].Values[2], layout.Refusals[1].Values[3] });
        Assert.Equal([0, 1, 9, 12], layout.Fields.Select(field => field.Slot.Offset));
    }

    [Fact]
    public void AWidthNeverNarrowsATypeAndTheFieldsAfterItStayWhereTheyWereWritten()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt16");
        _ = PackedFragments.Add(group, "Count", f.Int, 4);
        _ = PackedFragments.Add(group, "State", f.Enum("Big", ("A", 0, true), ("B", 1, false), ("C", 2, false), ("D", 3, false), ("E", 4, false)), 2);
        _ = PackedFragments.Add(group, "After", f.Bool);

        var layout = PackedLayout.Of(group);

        Assert.Equal([ProgramAnalysisDiagnostics.PackedWidthTooSmall, ProgramAnalysisDiagnostics.PackedWidthTooSmall], layout.Refusals.Select(refusal => refusal.Descriptor));
        Assert.Equal([new NameValue("Count"), new QuantityValue(4), new QuantityValue(32)], new[] { layout.Refusals[0].Values[0], layout.Refusals[0].Values[1], layout.Refusals[0].Values[3] });
        Assert.Equal([new NameValue("State"), new QuantityValue(2), new QuantityValue(3)], new[] { layout.Refusals[1].Values[0], layout.Refusals[1].Values[1], layout.Refusals[1].Values[3] });
        Assert.Equal(6, layout.Fields[2].Slot.Offset);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    [InlineData(-1)]
    public void AWidthAndAReservedCountAreFromOneToSixtyFour(int bits)
    {
        var group = f.Group(PackedFragments.Holder(), "UInt64");
        _ = PackedFragments.Add(group, "Level", f.Range(0, 7), bits);
        _ = group.Reserve(bits);
        _ = group.Reserve(64 - 3);

        var layout = PackedLayout.Of(group);

        Assert.Equal([ProgramAnalysisDiagnostics.PackedWidthOutOfRange, ProgramAnalysisDiagnostics.PackedWidthOutOfRange], layout.Refusals.Select(refusal => refusal.Descriptor));
        Assert.Equal([new TextValue("packed field 'Level'"), new TextValue("'reserved'")], layout.Refusals.Select(refusal => refusal.Values[0]));
        Assert.Equal(64, layout.UsedBits);
    }

    [Fact]
    public void AGroupThatNeedsMoreBitsThanItsStorageIsRefusedAtTheFirstEntryThatDoesNotFit()
    {
        var group = f.Group(PackedFragments.Holder(), "Byte");
        _ = PackedFragments.Add(group, "A", f.Bool);
        _ = PackedFragments.Add(group, "Level", f.Range(0, 7), 3);
        _ = group.Reserve(2);
        _ = PackedFragments.Add(group, "State", f.Mode, 2);
        _ = PackedFragments.Add(group, "Last", f.Bool);
        _ = PackedFragments.Add(group, "More", f.Bool);

        var refusal = Assert.Single(PackedLayout.Of(group).Refusals);

        Assert.Same(ProgramAnalysisDiagnostics.PackedGroupDoesNotFit, refusal.Descriptor);
        Assert.Same(group.Entries[4], refusal.Entry);
        Assert.Equal([new QuantityValue(10), new QuantityValue(8), new TextValue("'Last'"), new QuantityValue(8), new QuantityValue(8)],
            new[] { refusal.Values[0], refusal.Values[2], refusal.Values[3], refusal.Values[4], refusal.Values[5] });
    }

    [Fact]
    public void AReservedEntryThatDoesNotFitIsNamedAndAGroupThatFillsItsStorageIsAccepted()
    {
        var over = f.Group(PackedFragments.Holder(), "Byte");
        _ = PackedFragments.Add(over, "A", f.Bool);
        _ = over.Reserve(8);
        var exact = f.Group(PackedFragments.Holder(), "Byte");
        _ = PackedFragments.Add(exact, "A", f.Bool);
        _ = exact.Reserve(7);

        var refusal = Assert.Single(PackedLayout.Of(over).Refusals);

        Assert.Same(over.Entries[1], refusal.Entry);
        Assert.Equal([new TextValue("'reserved 8'"), new QuantityValue(1), new QuantityValue(8)], new[] { refusal.Values[3], refusal.Values[4], refusal.Values[5] });
        Assert.Empty(PackedLayout.Of(exact).Refusals);
    }

    [Fact]
    public void AFieldWhoseTypeHasNoDefaultIsRefusedUnlessItHasAnInitializer()
    {
        var bare = f.Enum("Bare", ("One", 0, false), ("Two", 1, false));
        var group = f.Group(PackedFragments.Holder(), "UInt32");
        _ = PackedFragments.Add(group, "Row", f.Range(1, 9, "Slot"), 4);
        _ = PackedFragments.Add(group, "Which", bare, 1);
        _ = PackedFragments.Add(group, "Kept", f.Range(1, 9, "Slot"), 4, f.Number(1));
        _ = PackedFragments.Add(group, "Chosen", bare, 1, PackedFragments.Member(bare, "Two"));

        var layout = PackedLayout.Of(group);

        Assert.Equal([ProgramAnalysisDiagnostics.PackedFieldNoDefault, ProgramAnalysisDiagnostics.PackedFieldNoDefault], layout.Refusals.Select(refusal => refusal.Descriptor));
        Assert.Equal([new NameValue("Row"), new TextValue("does not admit 0"), new TextValue("Slot Row : 4 = 1;")], new[] { layout.Refusals[0].Values[0], layout.Refusals[0].Values[2], layout.Refusals[0].Values[3] });
        Assert.Equal([new NameValue("Which"), new TextValue("marks no member 'default'"), new TextValue("Bare Which : 1 = Bare.One;")], new[] { layout.Refusals[1].Values[0], layout.Refusals[1].Values[2], layout.Refusals[1].Values[3] });
        Assert.Equal([1UL, 1UL], layout.Fields.Skip(2).Select(field => field.Slot.DefaultBits));
    }

    [Fact]
    public void AnInitializerThatIsNotALiteralOrAnEnumMemberIsRefused()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt32");
        var computed = new ProgramModel.Model.Expressions.BinaryExpression(HandBuiltModel.Node(), f.Number(1), ProgramModel.Model.Expressions.BinaryOperatorKind.Add, f.Number(2), f.Int);
        _ = PackedFragments.Add(group, "Count", f.Of("Byte"), null, computed);
        _ = PackedFragments.Add(group, "Broken", f.Of("Byte"), null, new ProgramModel.Model.Expressions.ErrorExpression(HandBuiltModel.Node()));

        var refusal = Assert.Single(PackedLayout.Of(group).Refusals);

        Assert.Same(ProgramAnalysisDiagnostics.PackedInitializerNotConstant, refusal.Descriptor);
        Assert.Same(group.Entries[0], refusal.Entry);
        Assert.Equal([new NameValue("Count")], refusal.Values.AsEnumerable());
    }

    [Theory]
    [InlineData("Double")]
    [InlineData("String")]
    [InlineData("Boolean")]
    [InlineData("Char")]
    public void StorageThatIsNotAWholeNumberIsRefusedAtTheStorage(string name)
    {
        var group = f.Group(PackedFragments.Holder(), name);
        _ = PackedFragments.Add(group, "A", f.Bool);
        _ = group.Reserve(70);

        var refusal = Assert.Single(PackedLayout.Of(group).Refusals, refusal => refusal.Descriptor != ProgramAnalysisDiagnostics.PackedWidthOutOfRange);

        Assert.Same(ProgramAnalysisDiagnostics.PackedStorageNotWholeNumber, refusal.Descriptor);
        Assert.True(refusal.AtStorage);
        Assert.Null(refusal.Entry);
        Assert.Equal(0, PackedLayout.Of(group).StorageBits);
    }

    [Fact]
    public void ARefinedStorageTypeIsNotStorageAndAFailedTypeIsNotReportedTwice()
    {
        var refined = PackedFragments.Group(PackedFragments.Holder(), f.Range(0, 7));
        var failed = PackedFragments.Group(PackedFragments.Holder(), ErrorType.Instance);
        _ = PackedFragments.Add(failed, "Lost", ErrorType.Instance, 3);

        Assert.Same(ProgramAnalysisDiagnostics.PackedStorageNotWholeNumber, Assert.Single(PackedLayout.Of(refined).Refusals).Descriptor);
        Assert.Empty(PackedLayout.Of(failed).Refusals);
        Assert.Empty(PackedLayout.Of(failed).Fields);
    }

    [Fact]
    public void TheLayoutOfAGroupIsComputedOnce()
    {
        var group = f.Group(PackedFragments.Holder(), "Byte");
        var flag = PackedFragments.Add(group, "A", f.Bool);

        Assert.Same(PackedLayout.Of(group), PackedLayout.Of(group));
        Assert.Same(group.Entries[0], PackedLayout.Of(group).Of(flag)!.Entry);
        Assert.Null(PackedLayout.Of(group).Of(PackedFragments.Add(f.Group(PackedFragments.Holder(), "Byte"), "B", f.Bool)));
    }
}