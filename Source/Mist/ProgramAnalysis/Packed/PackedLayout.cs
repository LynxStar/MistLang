using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

internal enum PackedKind
{
    Flag,
    Number,
    Variant,
}

internal readonly record struct PackedRange(Int128 Low, Int128 High);

internal sealed record PackedField(PackedEntry Entry, PackedSlot Slot, PackedKind Kind, ImmutableArray<PackedRange> Admitted)
{
    public Property Property => Entry.Field!;

    public bool EveryPatternIsAValue => Admitted is [var only] && only.Low <= Slot.Lowest && only.High >= Slot.Highest;

    public bool Admits(ulong bits)
    {
        var value = Slot.Value(bits);
        return Admitted.Any(range => range.Low <= value && value <= range.High);
    }

    public IEnumerable<(ulong Low, ulong High)> Patterns
    {
        get
        {
            var patterns = new List<(ulong Low, ulong High)>();
            foreach(var range in Admitted)
            {
                var (low, high) = (Int128.Max(range.Low, Slot.Lowest), Int128.Min(range.High, Slot.Highest));
                if(high >= 0 && low <= high)
                {
                    patterns.Add((Slot.Bits(Int128.Max(low, 0)), Slot.Bits(high)));
                }

                if(low < 0 && low <= high)
                {
                    patterns.Add((Slot.Bits(low), Slot.Bits(Int128.Min(high, -1))));
                }
            }

            return patterns.OrderBy(pattern => pattern.Low);
        }
    }
}

internal sealed record PackedRefusal(MistDiagnostic Descriptor, PackedEntry? Entry, ImmutableArray<SlotValue> Values, bool AtStorage = false);

/// <summary>
/// Where each field of a packed group sits, which numbers are values of it, and what the group may not hold.
/// Stage 5 reports <see cref="Refusals"/> and emission reads <see cref="Fields"/>, so the two cannot disagree. It reads
/// bound initializers, so nothing asks for it before binding has finished.
/// </summary>
internal sealed class PackedLayout
{
    private static readonly ConditionalWeakTable<PackedGroup, PackedLayout> Cache = [];

    private readonly List<PackedField> fields = [];

    private readonly List<PackedRefusal> refusals = [];

    private PackedLayout(PackedGroup group)
    {
        Group = group;
        var storage = group.Storage.Type;
        StorageBits = Requirement.Refined(storage) is null ? Size(Requirement.Unrefined(storage)) : 0;
        StorageSigned = IsSigned(Requirement.Unrefined(storage));
        if(StorageBits == 0 && !group.Storage.TypeIsFailed && storage is not ErrorType)
        {
            refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedStorageNotWholeNumber, null, [DiagnosticSnapshot.Type(storage)], AtStorage: true));
        }

        var cursor = 0;
        PackedRefusal? overflow = null;
        foreach(var entry in group.Entries)
        {
            var width = entry.Field is { } field ? Place(entry, field, cursor) : Gap(entry);
            if(StorageBits > 0 && cursor + width > StorageBits)
            {
                var what = entry.Field is { } crossing ? $"'{crossing.Name}'" : $"'{PackedGroupBuilder.GapWord} {entry.Reserved}'";
                overflow ??= new PackedRefusal(ProgramAnalysisDiagnostics.PackedGroupDoesNotFit, entry,
                    [new QuantityValue(0), DiagnosticSnapshot.Type(storage), new QuantityValue(StorageBits), new TextValue(what), new QuantityValue(cursor), new QuantityValue(cursor + width - 1)]);
            }

            cursor += width;
        }

        UsedBits = cursor;
        if(overflow is not null)
        {
            refusals.Add(overflow with { Values = overflow.Values.SetItem(0, new QuantityValue(cursor)) });
        }
    }

    public PackedGroup Group { get; }

    public int StorageBits { get; }

    public bool StorageSigned { get; }

    public int UsedBits { get; }

    public IReadOnlyList<PackedField> Fields => fields;

    public IReadOnlyList<PackedRefusal> Refusals => refusals;

    public ulong StorageMask => StorageBits >= 64 ? ulong.MaxValue : (1UL << StorageBits) - 1;

    public ulong ReservedMask => fields.Aggregate(StorageMask, (mask, packed) => mask & ~packed.Slot.Placed);

    public ulong DefaultMask => fields.Aggregate(0UL, (mask, packed) => mask | (packed.Slot.DefaultBits << packed.Slot.Offset));

    public static PackedLayout Of(PackedGroup group)
    {
        return Cache.GetValue(group, static key => new PackedLayout(key));
    }

    public PackedField? Of(Property property)
    {
        return fields.Find(field => ReferenceEquals(field.Property, property));
    }

    public bool Admits(ulong number)
    {
        return (number & ~StorageMask) == 0 && (number & ReservedMask) == 0 && fields.All(field => field.Admits((number >> field.Slot.Offset) & field.Slot.Mask));
    }

    public static int Size(IMistType type)
    {
        var name = type.FullyQualifiedName;
        return name == WellKnownTypes.Byte.FullyQualifiedName || name == WellKnownTypes.SByte.FullyQualifiedName ? 8
            : name == WellKnownTypes.UInt16.FullyQualifiedName || name == WellKnownTypes.Int16.FullyQualifiedName ? 16
            : name == WellKnownTypes.UInt32.FullyQualifiedName || name == WellKnownTypes.Int32.FullyQualifiedName ? 32
            : name == WellKnownTypes.UInt64.FullyQualifiedName || name == WellKnownTypes.Int64.FullyQualifiedName ? 64
            : 0;
    }

    public static bool IsSigned(IMistType type)
    {
        var name = type.FullyQualifiedName;
        return name == WellKnownTypes.SByte.FullyQualifiedName || name == WellKnownTypes.Int16.FullyQualifiedName
            || name == WellKnownTypes.Int32.FullyQualifiedName || name == WellKnownTypes.Int64.FullyQualifiedName;
    }

    private int Gap(PackedEntry entry)
    {
        if(entry.Reserved is >= 1 and <= 64)
        {
            return entry.Reserved;
        }

        refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedWidthOutOfRange, entry, [new TextValue($"'{PackedGroupBuilder.GapWord}'")]));
        return 0;
    }

    private int Place(PackedEntry entry, Property property, int cursor)
    {
        var name = new NameValue(property.Name);
        var type = DiagnosticSnapshot.Type(property.Type);
        if(property.TypeIsFailed || property.Type is ErrorType)
        {
            return 0;
        }

        if(Measure(property.Type) is not var (kind, admitted, variants))
        {
            refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedFieldNoFixedWidth, entry, [name, type]));
            return 0;
        }

        var low = admitted[0].Low;
        var needed = PackedSlot.Needed(low, admitted[^1].High);
        var width = needed;
        var spelled = TypeDisplay.Mist(property.Type);
        if(entry.Width is { } written)
        {
            if(written is < 1 or > 64)
            {
                refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedWidthOutOfRange, entry, [new TextValue($"packed field '{property.Name}'")]));
            }
            else
            {
                width = written;
                if(written < needed)
                {
                    refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedWidthTooSmall, entry, [name, new QuantityValue(written), type, new QuantityValue(needed)]));
                }
            }
        }
        else if(kind == PackedKind.Variant || Requirement.Refined(property.Type) is not null)
        {
            refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedWidthNotWritten, entry, [name, type, new QuantityValue(needed), new TextValue($"{spelled} {property.Name} : {needed};")]));
        }

        var slot = new PackedSlot(cursor, width, Signed: low < 0);
        if(Default(entry, property, kind, admitted, variants, spelled, width) is { } start)
        {
            slot = slot with { DefaultBits = slot.Bits(start) };
        }

        fields.Add(new PackedField(entry, slot, kind, admitted));
        return width;
    }

    private Int128? Default(PackedEntry entry, Property property, PackedKind kind, ImmutableArray<PackedRange> admitted, EnumType? variants, string spelled, int width)
    {
        var name = new NameValue(property.Name);
        if(property.Initializer is { } initializer)
        {
            if(initializer is ErrorExpression or UnresolvedExpression || initializer.Type is ErrorType)
            {
                return null;
            }

            if(Constant(initializer) is { } constant)
            {
                return constant;
            }

            refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedInitializerNotConstant, entry, [name]));
            return null;
        }

        if(kind == PackedKind.Variant)
        {
            if(variants!.MembersList.Find(member => member.IsDefault) is { } marked && EnumConstants.Of(variants, marked) is { } number)
            {
                return number;
            }

            var first = variants.MembersList[0].Name;
            refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedFieldNoDefault, entry,
                [name, DiagnosticSnapshot.Type(property.Type), new TextValue("marks no member 'default'"), new TextValue($"{spelled} {property.Name} : {width} = {spelled}.{first};")]));
            return null;
        }

        if(admitted.Any(range => range.Low <= 0 && range.High >= 0))
        {
            return 0;
        }

        var written = entry.Width is null && Requirement.Refined(property.Type) is null ? "" : $" : {width}";
        refusals.Add(new PackedRefusal(ProgramAnalysisDiagnostics.PackedFieldNoDefault, entry,
            [name, DiagnosticSnapshot.Type(property.Type), new TextValue("does not admit 0"), new TextValue($"{spelled} {property.Name}{written} = {admitted[0].Low};")]));
        return null;
    }

    private static Int128? Constant(Expression initializer)
    {
        return initializer switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Constant(conversion.Operand),
            LiteralExpression { Value: var written } when IntegralConstant.Of(written) is { } whole => whole,
            LiteralExpression or UnaryExpression { Operand: LiteralExpression } or MemberAccessExpression { Member: EnumMemberResult } => Requirement.Constant(initializer),
            _ => null,
        };
    }

    private static (PackedKind Kind, ImmutableArray<PackedRange> Admitted, EnumType? Variants)? Measure(IMistType type)
    {
        var bare = Requirement.Unrefined(type);
        var refined = Requirement.Refined(type) is not null;
        if(bare.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName)
        {
            return refined ? null : (PackedKind.Flag, [new PackedRange(0, 1)], null);
        }

        if(EnumClosings.Declared(bare) is { DeclarationNode: not null, IsFlags: false, MembersList.Count: > 0 } variants)
        {
            var numbers = variants.MembersList.Select(member => EnumConstants.Of(variants, member)).ToList();
            return refined || numbers.Contains(null) ? null : (PackedKind.Variant, Merged(numbers.Select(number => new PackedRange(number!.Value, number.Value))), variants);
        }

        if(Size(bare) is var size and > 0)
        {
            var whole = IsSigned(bare) ? new PackedRange(-((Int128)1 << (size - 1)), ((Int128)1 << (size - 1)) - 1) : new PackedRange(0, ((Int128)1 << size) - 1);
            if(!refined)
            {
                return (PackedKind.Number, [whole], null);
            }

            var stated = bare.FullyQualifiedName == WellKnownTypes.UInt64.FullyQualifiedName
                ? PackedUnsigned.Ranges(type)
                : Requirement.ValuesOf(type)?.Intervals.Select(interval => new PackedRange(interval.Low, interval.High)).ToImmutableArray();
            if(stated is not { } values)
            {
                return null;
            }

            var ranges = Merged(values
                .Select(range => new PackedRange(Int128.Max(range.Low, whole.Low), Int128.Min(range.High, whole.High)))
                .Where(range => range.Low <= range.High));
            return ranges.IsEmpty ? null : (PackedKind.Number, ranges, null);
        }

        return null;
    }

    private static ImmutableArray<PackedRange> Merged(IEnumerable<PackedRange> ranges)
    {
        var merged = new List<PackedRange>();
        foreach(var range in ranges.OrderBy(range => range.Low))
        {
            if(merged.Count > 0 && range.Low <= merged[^1].High + 1)
            {
                merged[^1] = merged[^1] with { High = Int128.Max(merged[^1].High, range.High) };
            }
            else
            {
                merged.Add(range);
            }
        }

        return [.. merged];
    }
}