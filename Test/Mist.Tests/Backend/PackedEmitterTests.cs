using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PackedEmitterTests
{
    private readonly PackedFragments f = new();

    [Fact]
    public void ABoolIsOneBitOfTheStorage()
    {
        var (layout, field) = Second("UInt16", f.Bool);

        Assert.Equal("(((ulong)this.s >> 3) & 0x1UL) != 0UL", PackedEmitter.Read(layout, field, "this.s", "bool", null));
        Assert.Equal("unchecked((ushort)(((ulong)this.s & ~0x8UL) | ((value ? 1UL : 0UL) << 3)))", PackedEmitter.Write(layout, field, "this.s", "ushort", "value"));
    }

    [Fact]
    public void ABoolThatStartsTrueIsStoredAsItsDifferenceFromTrue()
    {
        var (layout, field) = Second("UInt16", f.Bool, null, f.H.Literal(true));

        Assert.Equal("((((ulong)this.s >> 3) & 0x1UL) ^ 0x1UL) != 0UL", PackedEmitter.Read(layout, field, "this.s", "bool", null));
        Assert.Equal("unchecked((ushort)(((ulong)this.s & ~0x8UL) | (((value ? 1UL : 0UL) ^ 0x1UL) << 3)))", PackedEmitter.Write(layout, field, "this.s", "ushort", "value"));
    }

    [Fact]
    public void ANumberFromZeroUpIsItsBits()
    {
        var (layout, field) = Second("UInt32", f.Range(0, 7), 3);

        Assert.Equal("unchecked((int)(((ulong)this.s >> 3) & 0x7UL))", PackedEmitter.Read(layout, field, "this.s", "int", null));
        Assert.Equal("unchecked((uint)(((ulong)this.s & ~0x38UL) | ((unchecked((ulong)(long)value) & 0x7UL) << 3)))", PackedEmitter.Write(layout, field, "this.s", "uint", "value"));
    }

    [Fact]
    public void ANumberWithADefaultIsStoredAsItsDifferenceFromTheDefault()
    {
        var (layout, field) = Second("UInt32", f.Range(1, 9), 4, f.Number(9));

        Assert.Equal("unchecked((int)((((ulong)this.s >> 3) & 0xFUL) ^ 0x9UL))", PackedEmitter.Read(layout, field, "this.s", "int", null));
        Assert.Equal("unchecked((uint)(((ulong)this.s & ~0x78UL) | (((unchecked((ulong)(long)value) & 0xFUL) ^ 0x9UL) << 3)))", PackedEmitter.Write(layout, field, "this.s", "uint", "value"));
    }

    [Fact]
    public void ANumberThatGoesBelowZeroIsSignExtendedFromItsWidth()
    {
        var (layout, field) = Second("UInt32", f.Range(-4, 3), 3, f.Number(-1));

        Assert.Equal("unchecked((int)((long)(((((ulong)this.s >> 3) & 0x7UL) ^ 0x7UL) << 61) >> 61))", PackedEmitter.Read(layout, field, "this.s", "int", null));
        Assert.Equal("unchecked((uint)(((ulong)this.s & ~0x38UL) | (((unchecked((ulong)(long)value) & 0x7UL) ^ 0x7UL) << 3)))", PackedEmitter.Write(layout, field, "this.s", "uint", "value"));
    }

    [Fact]
    public void AnEnumIsReadThroughItsConversionFromItsNumberAndWrittenFromItsValue()
    {
        var mode = f.Enum("Mode", ("Idle", 0, false), ("Active", 1, true), ("Paused", 2, false));
        var (layout, field) = Second("Byte", mode, 2);

        Assert.Equal("((Mode?)unchecked((int)((((ulong)this.s >> 3) & 0x3UL) ^ 0x1UL)))!", PackedEmitter.Read(layout, field, "this.s", "Mode", "int"));
        Assert.Equal("unchecked((byte)(((ulong)this.s & ~0x18UL) | (((unchecked((ulong)(long)value.Value) & 0x3UL) ^ 0x1UL) << 3)))", PackedEmitter.Write(layout, field, "this.s", "byte", "value"));
    }

    [Fact]
    public void AnEnumWithAMemberBelowZeroIsSignExtended()
    {
        var sparse = f.Enum("Sparse", ("Low", -2, false), ("Zero", 0, true), ("Five", 5, false));
        var (layout, field) = Second("Byte", sparse, 4);

        Assert.Equal("((Sparse?)unchecked((int)((long)((((ulong)this.s >> 3) & 0xFUL) << 60) >> 60)))!", PackedEmitter.Read(layout, field, "this.s", "Sparse", "int"));
    }

    [Theory]
    [InlineData("SByte", "sbyte", "byte")]
    [InlineData("Int16", "short", "ushort")]
    [InlineData("Int32", "int", "uint")]
    [InlineData("Int64", "long", "ulong")]
    public void SignedStorageIsReadAsItsBitsAndNeverSignExtended(string storage, string keyword, string bits)
    {
        var (layout, field) = Second(storage, f.Bool);

        Assert.Equal($"((unchecked((ulong)({bits})this.s) >> 3) & 0x1UL) != 0UL", PackedEmitter.Read(layout, field, "this.s", "bool", null));
        Assert.Equal($"unchecked(({keyword})((unchecked((ulong)({bits})this.s) & ~0x8UL) | ((value ? 1UL : 0UL) << 3)))", PackedEmitter.Write(layout, field, "this.s", keyword, "value"));
    }

    [Fact]
    public void AFieldOfSixtyFourBitsTakesTheWholeStorage()
    {
        var negative = f.Group(PackedFragments.Holder(), "Int64");
        var wholeField = PackedFragments.Add(negative, "Whole", f.Of("Int64"));
        var whole = PackedLayout.Of(negative).Of(wholeField)!;
        var positive = f.Group(PackedFragments.Holder(), "UInt64");
        var allField = PackedFragments.Add(positive, "All", f.Of("UInt64"));
        var all = PackedLayout.Of(positive).Of(allField)!;

        Assert.Equal("unchecked((long)(long)((unchecked((ulong)(ulong)this.s) >> 0) & 0xFFFFFFFFFFFFFFFFUL))", PackedEmitter.Read(PackedLayout.Of(negative), whole, "this.s", "long", null));
        Assert.Equal("unchecked((ulong)(((ulong)this.s >> 0) & 0xFFFFFFFFFFFFFFFFUL))", PackedEmitter.Read(PackedLayout.Of(positive), all, "this.s", "ulong", null));
        Assert.Equal("unchecked((ulong)(((ulong)this.s & ~0xFFFFFFFFFFFFFFFFUL) | ((unchecked((ulong)(long)value) & 0xFFFFFFFFFFFFFFFFUL) << 0)))", PackedEmitter.Write(PackedLayout.Of(positive), all, "this.s", "ulong", "value"));
    }

    [Fact]
    public void TheHighestBitOfTheStorageCanBeAField()
    {
        var group = f.Group(PackedFragments.Holder(), "Int64");
        _ = group.Reserve(63);
        var topField = PackedFragments.Add(group, "Top", f.Bool);
        var top = PackedLayout.Of(group).Of(topField)!;

        Assert.Equal("((unchecked((ulong)(ulong)this.s) >> 63) & 0x1UL) != 0UL", PackedEmitter.Read(PackedLayout.Of(group), top, "this.s", "bool", null));
        Assert.Equal("unchecked((long)((unchecked((ulong)(ulong)this.s) & ~0x8000000000000000UL) | ((value ? 1UL : 0UL) << 63)))", PackedEmitter.Write(PackedLayout.Of(group), top, "this.s", "long", "value"));
    }

    [Fact]
    public void TheConstantsWrittenAreTheSlotsOwn()
    {
        var (layout, field) = Second("UInt32", f.Range(1, 9), 4, f.Number(9));

        Assert.Equal(new PackedSlot(3, 4, false, 9), field.Slot);
        Assert.Equal("0x" + field.Slot.Mask.ToString("X") + "UL", PackedEmitter.Hex(field.Slot.Mask));
        Assert.Contains($"~{PackedEmitter.Hex(field.Slot.Placed)}", PackedEmitter.Write(layout, field, "s", "uint", "v"), StringComparison.Ordinal);
        Assert.Contains($"^ {PackedEmitter.Hex(field.Slot.DefaultBits)}) << {field.Slot.Offset}", PackedEmitter.Write(layout, field, "s", "uint", "v"), StringComparison.Ordinal);
    }

    [Fact]
    public void APackedFieldIsNotStorageOfItsOwnForTheBackend()
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "Byte");
        var packed = PackedFragments.Add(group, "Flag", f.Bool);
        var plain = new Property("Plain", f.Bool, default) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true } };

        Assert.False(StructAncestorFactory.HoldsState(packed));
        Assert.True(StructAncestorFactory.HoldsState(plain));
        Assert.False(ConstructionLowering.TracksPropertyStorage(packed));
        Assert.False(packed.HasBackingStorage);
        Assert.True(plain.HasBackingStorage);
        Assert.Equal($"this.{group.Storage.Name}", PackedEmitter.Storage(group));
        Assert.True(PackedGroups.IsStorage(group.Storage));
    }

    [Fact]
    public void TheNumberOfAGroupWhoseDefaultsAreZeroIsItsStorage()
    {
        var group = Header(out _);
        var layout = PackedLayout.Of(group);

        Assert.Equal("this.s", PackedEmitter.Number(layout, "this.s", "ushort"));
        Assert.Equal("unchecked((ushort)bits)", PackedEmitter.Stored(layout, "bits", "ushort"));
    }

    [Fact]
    public void TheNumberOfAGroupWithDefaultsPutsThemBack()
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "SByte");
        _ = PackedFragments.Add(group, "Enabled", f.Bool, null, f.H.Literal(true));
        _ = PackedFragments.Add(group, "Delta", f.Range(-4, 3), 4, f.Number(-1));
        var layout = PackedLayout.Of(group);

        Assert.Equal(0x1FUL, layout.DefaultMask);
        Assert.Equal("unchecked((sbyte)(unchecked((ulong)(byte)this.s) ^ 0x1FUL))", PackedEmitter.Number(layout, "this.s", "sbyte"));
        Assert.Equal("unchecked((sbyte)(bits ^ 0x1FUL))", PackedEmitter.Stored(layout, "bits", "sbyte"));
    }

    [Fact]
    public void TheWayBackRefusesReservedBitsAndEveryPatternThatIsNoValueOfItsField()
    {
        var group = Header(out _);

        Assert.Equal(
            [
                "(bits & 0x10UL) != 0UL",
                "((bits >> 5) & 0x7UL) is not (<= 0x4UL)",
            ],
            PackedEmitter.Refused(PackedLayout.Of(group), "bits"));
    }

    [Fact]
    public void TheWayBackSpellsEachRunOfValuesByItsBits()
    {
        var owner = PackedFragments.Holder();
        var group = f.Group(owner, "UInt32");
        var sparse = f.Enum("Sparse", ("Low", -2, false), ("Zero", 0, true), ("Five", 5, false), ("Six", 6, false));
        _ = PackedFragments.Add(group, "Which", sparse, 4);
        _ = PackedFragments.Add(group, "Delta", f.Range(-4, 3), 4);
        _ = PackedFragments.Add(group, "Wide", f.Bool, 2);
        _ = PackedFragments.Add(group, "Mid", f.Range(2, 5, "Mid"), 3, f.Number(2));
        _ = PackedFragments.Add(group, "Whole", f.Of("Byte"));

        Assert.Equal(
            [
                "(bits & 0xFFE00000UL) != 0UL",
                "((bits >> 0) & 0xFUL) is not (0x0UL or >= 0x5UL and <= 0x6UL or 0xEUL)",
                "((bits >> 4) & 0xFUL) is not (<= 0x3UL or >= 0xCUL)",
                "((bits >> 8) & 0x3UL) is not (<= 0x1UL)",
                "((bits >> 10) & 0x7UL) is not (>= 0x2UL and <= 0x5UL)",
            ],
            PackedEmitter.Refused(PackedLayout.Of(group), "bits"));
    }

    [Fact]
    public void AGroupThatTakesEveryNumberRefusesNone()
    {
        var group = f.Group(PackedFragments.Holder(), "UInt16");
        _ = PackedFragments.Add(group, "Low", f.Of("Byte"));
        _ = PackedFragments.Add(group, "High", f.Of("SByte"));

        Assert.Empty(PackedEmitter.Refused(PackedLayout.Of(group), "bits"));
    }

    [Fact]
    public void WhatTheEmittedCheckRefusesIsWhatTheLayoutRefuses()
    {
        var group = Header(out _);
        var layout = PackedLayout.Of(group);
        var kind = layout.Fields[1];

        for(var number = 0UL; number <= 0xFFFF; number++)
        {
            var refused = (number & 0x10UL) != 0UL || !kind.Patterns.Any(pattern => pattern.Low <= ((number >> 5) & 0x7UL) && ((number >> 5) & 0x7UL) <= pattern.High);
            Assert.Equal(layout.Admits(number), !refused);
        }
    }

    [Fact]
    public void ACastIsACallOfTheStructsOwnConversion()
    {
        var group = Header(out var owner);

        Assert.Equal("(h).ǀPackedNumber()", PackedEmitter.Convert(PackedConversion.ToNumber, group.Storage.Type, "h"));
        Assert.Equal("Header.ǀPackedFrom(unchecked((ushort)(n)))", PackedEmitter.Convert(PackedConversion.FromNumber, owner, "n"));
    }

    [Fact]
    public void NoNameTheEmitterAddsCanBeWrittenInSource()
    {
        Assert.All([PackedEmitter.NumberName, PackedEmitter.FromName], name => Assert.DoesNotMatch("^[a-zA-Z_][a-zA-Z0-9_]*$", name));
    }

    [Fact]
    public void TwoValuesAreComparedAsTheirNumbers()
    {
        Assert.Equal("(a).ǀPackedNumber() == (b).ǀPackedNumber()", PackedEmitter.Compare(BinaryOperatorKind.Equal, "a", "b"));
        Assert.Equal("(a).ǀPackedNumber() != (b).ǀPackedNumber()", PackedEmitter.Compare(BinaryOperatorKind.NotEqual, "a", "b"));
    }

    [Fact]
    public void AComparisonTheBinderGaveNoOperatorIsWrittenAsNumbers()
    {
        var plain = Flag("Plain");
        _ = Generic(out var itself, out var overInt);
        var alias = new TypeAlias("Same", "Probe", new Scope(null), null, null!) { AliasedType = plain };

        foreach(var kind in new[] { BinaryOperatorKind.Equal, BinaryOperatorKind.NotEqual })
        {
            Assert.True(PackedEmitter.Compares(Comparison(kind, plain, plain)));
            Assert.True(PackedEmitter.Compares(Comparison(kind, alias, plain)));
            Assert.True(PackedEmitter.Compares(Comparison(kind, itself, itself)));
            Assert.True(PackedEmitter.Compares(Comparison(kind, overInt, overInt)));
        }
    }

    [Fact]
    public void AComparisonTheBinderGaveADeclaredOperatorIsLeftToThatOperator()
    {
        var plain = Flag("Plain");

        foreach(var (kind, declared) in new[] { (BinaryOperatorKind.Equal, OperatorKind.EqualEqual), (BinaryOperatorKind.NotEqual, OperatorKind.NotEqual) })
        {
            var wider = new Operator(declared, f.Bool, [new Parameter("left", plain), new Parameter("right", f.Of("Object"))], new MemberModifiers { IsStatic = true }) { DeclaringType = plain };
            var exact = new Operator(declared, f.Int, [new Parameter("left", plain), new Parameter("right", plain)], new MemberModifiers { IsStatic = true }) { DeclaringType = plain };

            Assert.False(PackedEmitter.Compares(Comparison(kind, plain, plain, wider)));
            Assert.False(PackedEmitter.Compares(Comparison(kind, plain, plain, exact)));
        }
    }

    [Fact]
    public void OnlyEqualityOfOneStructThatIsOnlyItsGroupIsWrittenAsNumbers()
    {
        var plain = Flag("Plain");
        var other = Flag("Other");
        var mixed = Flag("Mixed");
        mixed.FieldsList.Add(new Field("extra", f.Int, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = mixed });
        _ = Generic(out var itself, out var overInt);

        Assert.False(PackedEmitter.Compares(Comparison(BinaryOperatorKind.Equal, plain, other)));
        Assert.False(PackedEmitter.Compares(Comparison(BinaryOperatorKind.Equal, mixed, mixed)));
        Assert.False(PackedEmitter.Compares(Comparison(BinaryOperatorKind.Equal, itself, overInt)));
        Assert.False(PackedEmitter.Compares(Comparison(BinaryOperatorKind.Equal, f.Int, f.Int)));
        Assert.False(PackedEmitter.Compares(Comparison(BinaryOperatorKind.LessThan, plain, plain)));
    }

    [Fact]
    public void TheStructItselfIsWrittenWithNoEqualityOperator()
    {
        var plain = Flag("Plain");
        var writer = new CSharpWriter();
        var any = false;

        PackedEmitter.EmitNumber(plain, "Plain", writer, ref any);

        Assert.True(any);
        Assert.DoesNotContain("operator", writer.ToString(), StringComparison.Ordinal);
    }

    private BinaryExpression Comparison(BinaryOperatorKind kind, IMistType left, IMistType right, Operator? selected = null)
    {
        return new BinaryExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(left, "a"), kind, HandBuiltRefinements.Local(right, "b"), selected?.ReturnType ?? f.Bool) { Operator = selected };
    }

    private StructType Generic(out ConstructedType itself, out ConstructedType overInt)
    {
        var owner = Flag("Bits<>");
        owner.TypeParametersList.Add(new TypeParameter("T", 0, owner.Scope, owner));
        itself = new ConstructedType(owner, owner.TypeParametersList);
        overInt = new ConstructedType(owner, [f.Int]);
        return owner;
    }

    private StructType Flag(string name)
    {
        var owner = PackedFragments.Holder(name);
        _ = PackedFragments.Add(f.Group(owner, "Byte"), "A", f.Bool);
        Assert.NotNull(PackedGroups.OnlyGroup(owner));
        return owner;
    }

    private PackedGroup Header(out StructType owner)
    {
        owner = PackedFragments.Holder("Header");
        var group = f.Group(owner, "UInt16");
        var kind = f.Enum("Kind", ("Data", 0, true), ("Ack", 1, false), ("Nack", 2, false), ("Ping", 3, false), ("Pong", 4, false));
        _ = PackedFragments.Add(group, "Version", f.Range(0, 15, "Version"), 4);
        _ = group.Reserve(1);
        _ = PackedFragments.Add(group, "Kind", kind, 3);
        _ = PackedFragments.Add(group, "Length", f.Of("Byte"));
        return group;
    }

    private (PackedLayout Layout, PackedField Field) Second(string storage, IMistType type, int? width = null, Expression? initializer = null)
    {
        var group = f.Group(PackedFragments.Holder(), storage);
        _ = group.Reserve(3);
        var property = PackedFragments.Add(group, "Field", type, width, initializer);
        var layout = PackedLayout.Of(group);
        Assert.Empty(layout.Refusals);
        return (layout, layout.Of(property)!);
    }
}