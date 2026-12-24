using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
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
        Assert.Equal("this.__packed0_Holder", PackedEmitter.Storage(group));
        Assert.True(PackedGroups.IsStorage(group.Storage));
    }

    private (PackedLayout Layout, PackedField Field) Second(string storage, ProgramModel.Contracts.Types.IMistType type, int? width = null, ProgramModel.Model.Expressions.Expression? initializer = null)
    {
        var group = f.Group(PackedFragments.Holder(), storage);
        _ = group.Reserve(3);
        var property = PackedFragments.Add(group, "Field", type, width, initializer);
        var layout = PackedLayout.Of(group);
        Assert.Empty(layout.Refusals);
        return (layout, layout.Of(property)!);
    }
}