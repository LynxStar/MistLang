using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Packed;

internal enum PackedKind
{
    Flag,
    Number,
    Variant,
}

/// <param name="Low">The lowest and highest numbers the field's type admits, which a raw number is checked against.</param>
internal sealed record PackedSlot(PackedEntry Entry, int Offset, int Width, PackedKind Kind, EnumType? Variants, long Low, long High, IReadOnlyList<long> Values)
{
    public ulong Mask => Width >= 64 ? ulong.MaxValue : (1UL << Width) - 1;

    public bool EveryPatternIsValid => Kind == PackedKind.Flag || (Kind == PackedKind.Number && Low == 0 && (ulong)High == Mask)
        || (Kind == PackedKind.Variant && (ulong)Values.Count == Mask + 1);
}

/// <summary>
/// Exploration (MIST-4210): where each field of a packed group sits. Stage 5 reports <see cref="Refusals"/> and
/// emission reads <see cref="Slots"/>, so the two cannot disagree about a position.
/// </summary>
internal sealed class PackedLayout
{
    private static readonly ConditionalWeakTable<PackedGroup, PackedLayout> Cache = [];

    private PackedLayout(PackedGroup group)
    {
        Group = group;
        StorageBits = BitsOf(group.Storage.Type);
        if(StorageBits == 0)
        {
            Refuse(group.Node, $"'{group.Storage.Type.Name}' cannot hold a packed group. The storage is one of byte, ushort, uint, ulong, sbyte, short, int or long.");
            return;
        }

        var cursor = 0;
        foreach(var entry in group.Entries)
        {
            cursor = entry.Property is null ? cursor + entry.Gap : Place(entry, entry.Property, cursor);
        }

        UsedBits = cursor;
        if(cursor > StorageBits)
        {
            var crossing = Slots.Values.OrderBy(slot => slot.Offset).FirstOrDefault(slot => slot.Offset + slot.Width > StorageBits);
            var where = crossing is null ? "" : $" Field '{crossing.Entry.Property!.Name}' would take bits {crossing.Offset} to {crossing.Offset + crossing.Width - 1}.";
            Refuse(crossing?.Entry.Node ?? group.Node, $"This packed group needs {cursor} bits and its storage '{group.Storage.Type.Name}' has {StorageBits}.{where}");
        }
    }

    public PackedGroup Group { get; }

    public int StorageBits { get; }

    public int UsedBits { get; }

    public Dictionary<PackedEntry, PackedSlot> Slots { get; } = [];

    public List<(SyntaxNode Node, string Text)> Refusals { get; } = [];

    public bool IsUsable => Refusals.Count == 0;

    /// <summary>
    /// The bits no field owns. A raw number with one of them set is still a value of the struct: they are
    /// carried, never read.
    /// </summary>
    public ulong ReservedMask
    {
        get
        {
            var all = StorageBits >= 64 ? ulong.MaxValue : (1UL << StorageBits) - 1;
            return Slots.Values.Aggregate(all, (mask, slot) => mask & ~(slot.Mask << slot.Offset));
        }
    }

    public static PackedLayout Of(PackedGroup group)
    {
        return Cache.GetValue(group, static key => new PackedLayout(key));
    }

    public static int BitsOf(IMistType type)
    {
        var name = type.FullyQualifiedName;
        return name == WellKnownTypes.Byte.FullyQualifiedName || name == WellKnownTypes.SByte.FullyQualifiedName ? 8
            : name == WellKnownTypes.UInt16.FullyQualifiedName || name == WellKnownTypes.Int16.FullyQualifiedName ? 16
            : name == WellKnownTypes.UInt32.FullyQualifiedName || name == WellKnownTypes.Int32.FullyQualifiedName ? 32
            : name == WellKnownTypes.UInt64.FullyQualifiedName || name == WellKnownTypes.Int64.FullyQualifiedName ? 64
            : 0;
    }

    private int Place(PackedEntry entry, Property property, int cursor)
    {
        var name = property.Name;
        if(Measure(entry, property) is not { } measured)
        {
            return cursor;
        }

        var (kind, variants, low, high, values) = measured;
        var needed = Math.Max(1, 64 - (int)ulong.LeadingZeroCount((ulong)high));
        var width = entry.Width ?? needed;
        if(entry.Width is { } written && written < needed)
        {
            Refuse(entry.Node, $"Packed field '{name}' is written as {written} bits and its type '{property.Type.Name}' needs {needed}: it reaches {high}.");
            width = needed;
        }

        if(Group.Name is not null && entry.Width is null && kind != PackedKind.Flag && Requirement.Refined(property.Type) is not null | kind == PackedKind.Variant)
        {
            Refuse(entry.Node, $"Packed field '{name}' is in a group whose number '{Group.Name}' can be read, so its width is written: '{property.Type.Name} {name} : {needed};'. Then a type that grows is refused here instead of moving the fields after it.");
        }

        if(low != 0 && !values.Contains(0))
        {
            Refuse(entry.Node, $"Packed field '{name}' has type '{property.Type.Name}', which does not allow 0, and clear storage is the default of a packed group.");
        }

        var offset = cursor;
        if(entry.Position is { } position)
        {
            if(position < cursor)
            {
                var holder = Slots.Values.FirstOrDefault(slot => slot.Offset <= position && position < slot.Offset + slot.Width);
                Refuse(entry.Node, $"Packed field '{name}' is placed at bit {position}, which {(holder is null ? "is reserved above" : $"field '{holder.Entry.Property!.Name}' already holds")}; the next free bit is {cursor}.");
            }
            else
            {
                offset = position;
            }
        }

        Slots[entry] = new PackedSlot(entry, offset, width, kind, variants, low, high, values);
        return offset + width;
    }

    private (PackedKind Kind, EnumType? Variants, long Low, long High, IReadOnlyList<long> Values)? Measure(PackedEntry entry, Property property)
    {
        var name = property.Name;
        var type = property.Type;
        var unrefined = Requirement.Unrefined(type);
        if(unrefined.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName && Requirement.Refined(type) is null)
        {
            return (PackedKind.Flag, null, 0, 1, [0, 1]);
        }

        if(unrefined is EnumType variants)
        {
            var values = variants.MembersList.Select(member => member.Value is null ? null : Requirement.Constant(member.Value)).ToArray();
            if(values.Length == 0 || values.Any(value => value is null or < 0))
            {
                Refuse(entry.Node, $"Packed field '{name}' has enum type '{type.Name}', whose members are not all whole numbers from 0 up, so it has no fixed width.");
                return null;
            }

            var known = values.Select(value => value!.Value).ToArray();
            return (PackedKind.Variant, variants, known.Min(), known.Max(), known);
        }

        if(Requirement.IsIntegral(unrefined))
        {
            var admitted = Requirement.ValuesOf(type);
            if(admitted is null && Requirement.Refined(type) is null)
            {
                var bits = BitsOf(unrefined);
                var unsigned = unrefined.FullyQualifiedName == WellKnownTypes.Byte.FullyQualifiedName
                    || unrefined.FullyQualifiedName == WellKnownTypes.UInt16.FullyQualifiedName || unrefined.FullyQualifiedName == WellKnownTypes.UInt32.FullyQualifiedName;
                if(unsigned)
                {
                    return (PackedKind.Number, null, 0, (1L << bits) - 1, []);
                }
            }

            if(admitted is { Low: >= 0, High: < long.MaxValue } && admitted.Intervals.Length > 0)
            {
                return (PackedKind.Number, null, admitted.Low.Value, admitted.High.Value, admitted.Contains(0) ? [0] : []);
            }

            Refuse(entry.Node, $"Packed field '{name}' has type '{type.Name}', which has no fixed width from 0 up. Give it a range, for example 'type Small = int >= 0 and < 8;', or use byte, ushort or uint.");
            return null;
        }

        Refuse(entry.Node, $"Packed field '{name}' has type '{type.Name}', which has no fixed width. A packed field is a bool, an enum of whole numbers, or a whole number with a range.");
        return null;
    }

    private void Refuse(SyntaxNode node, string text)
    {
        Refusals.Add((node, text));
    }
}
