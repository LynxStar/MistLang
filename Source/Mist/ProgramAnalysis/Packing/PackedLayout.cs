using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packing;

internal enum PackedKind
{
    Boolean,
    Integer,
    Enum,
    Nested,
}

/// <summary>
/// One field of a packed struct: where its bits sit and which numbers are values of its type.
/// <see cref="Ranges"/> is null where every number of the width is a value.
/// </summary>
internal sealed record PackedSlot(
    Field Field, int Offset, int Width, PackedKind Kind, bool IsSigned, IReadOnlyList<(long Low, long High)>? Ranges, IMistType Bare);

/// <summary>
/// Exploration MIST-4211. The layout is a language fact, not an emission choice: the number a packed struct
/// converts to is observable, so fields fill from the lowest bit in declaration order and each takes the
/// width its type states.
/// </summary>
internal sealed class PackedLayout
{
    private PackedLayout(StructType type, PackedStorage storage, List<PackedSlot> slots, List<(Field Field, string Reason)> unsized, int usedBits)
    {
        Type = type;
        Storage = storage;
        Slots = slots;
        Unsized = unsized;
        UsedBits = usedBits;
    }

    public StructType Type { get; }

    public PackedStorage Storage { get; }

    public IReadOnlyList<PackedSlot> Slots { get; }

    public IReadOnlyList<(Field Field, string Reason)> Unsized { get; }

    public int UsedBits { get; }

    public static PackedLayout? Of(IMistType? type)
    {
        if(type is not StructType { Packed: { } storage } packed)
        {
            return null;
        }

        var slots = new List<PackedSlot>();
        var unsized = new List<(Field, string)>();
        var offset = 0;
        foreach(var field in packed.FieldsList.Where(field => !field.Modifiers.IsStatic))
        {
            if(Describe(field, offset, out var reason) is { } slot)
            {
                slot = Written(field) is { } written && written >= slot.Width && slot.Kind != PackedKind.Nested ? slot with { Width = written } : slot;
                slots.Add(slot);
                offset += slot.Width;
            }
            else
            {
                unsized.Add((field, reason));
            }
        }

        return new PackedLayout(packed, storage, slots, unsized, offset);
    }

    public static int? Written(Field field)
    {
        return field.DeclarationNode is Mist.Generated.FieldDeclarationNode { PackedBits: { } bits }
            && int.TryParse(bits.Lexeme, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var width)
            ? width
            : null;
    }

    public static int? Needed(Field field)
    {
        return Describe(field, 0, out _)?.Width;
    }

    public static int? WidthOf(IMistType type)
    {
        return Describe(new Field("probe", type, default, default), 0, out _)?.Width;
    }

    private static PackedSlot? Describe(Field field, int offset, out string reason)
    {
        reason = "";
        var bare = Bare(field.Type);
        var values = Requirement.OfType(field.Type)?.Values;

        if(bare is StructType { Packed: { } nested })
        {
            return new PackedSlot(field, offset, nested.Bits, PackedKind.Nested, false, null, bare);
        }

        if(EnumClosings.Declared(bare) is EnumType { DeclarationNode: not null } declared)
        {
            var constants = declared.MembersList.Select(member => EnumConstants.Of(declared, member)).ToList();
            if(constants.Count == 0 || constants.Any(constant => constant is null or < 0))
            {
                reason = "its members are not all whole numbers of 0 or more";
                return null;
            }

            var stated = declared.UnderlyingType is { } underlying && Requirement.OfType(underlying)?.Values is { Low: >= 0, High: < long.MaxValue } own
                ? BitsFor(own.High.Value)
                : (int?)null;
            return new PackedSlot(field, offset, stated ?? BitsFor(constants.Max()!.Value), PackedKind.Enum, false, null, bare);
        }

        if(bare.FullyQualifiedName == "Standard.Boolean")
        {
            return new PackedSlot(field, offset, 1, PackedKind.Boolean, false, null, bare);
        }

        if(Natural(bare) is not var (width, signed))
        {
            reason = "only bool, whole numbers, enums of whole numbers and packed structs have a fixed number of bits";
            return null;
        }

        if(values is { IsEverything: false, Low: { } low, High: { } high } && high != long.MaxValue && low != long.MinValue)
        {
            var ranges = values.Intervals.Select(interval => (interval.Low, interval.High)).ToList();
            return low >= 0
                ? new PackedSlot(field, offset, BitsFor(high), PackedKind.Integer, false, ranges, bare)
                : new PackedSlot(field, offset, Math.Max(BitsFor(high), BitsFor(-(low + 1))) + 1, PackedKind.Integer, true, ranges, bare);
        }

        return new PackedSlot(field, offset, width, PackedKind.Integer, signed, null, bare);
    }

    public static int BitsFor(long highest)
    {
        var bits = 1;
        while(bits < 63 && (1L << bits) <= highest)
        {
            bits++;
        }

        return bits;
    }

    private static IMistType Bare(IMistType type)
    {
        while(true)
        {
            switch(type)
            {
                case TypeAlias { AliasedType: { } aliased }:
                    type = aliased;
                    break;
                case RefinedType refined:
                    type = refined.BaseType;
                    break;
                default:
                    return type;
            }
        }
    }

    private static (int Width, bool Signed)? Natural(IMistType type)
    {
        return type.FullyQualifiedName switch
        {
            "Standard.Byte" => (8, false),
            "Standard.SByte" => (8, true),
            "Standard.UInt16" => (16, false),
            "Standard.Int16" => (16, true),
            "Standard.UInt32" => (32, false),
            "Standard.Int32" => (32, true),
            "Standard.UInt64" => (64, false),
            "Standard.Int64" => (64, true),
            _ => null,
        };
    }
}
