using System.Globalization;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The C# form of a packed group: its storage is one field of a whole number type, and each packed field is a
/// property that shifts and masks it. A field is stored exclusive-or its default, so C#'s zeroed storage is every
/// field at its default. Every constant written here comes from <see cref="PackedSlot"/>.
/// </summary>
internal static class PackedEmitter
{
    public static void EmitProperty(Property property, StructType? self, bool hides, CSharpWriter writer)
    {
        var group = property.Packed!.Group;
        var layout = PackedLayout.Of(group);
        if(layout.Of(property) is not { } field)
        {
            return;
        }

        var modifiers = MemberModifierEmitter.Emit(property.Modifiers, false, false, AccessorAccess.Of(property, self: self).Member);
        var storage = Storage(group);
        writer.WriteLine($"{modifiers}{(hides ? "new " : "")}{TypeNameEmitter.Emit(property.Type)} {IdentifierSpelling.Of(property.Name)}");
        using(writer.Block())
        {
            writer.WriteLine($"readonly get => {Read(layout, field, storage, TypeNameEmitter.Emit(property.Type), Underlying(field))};");
            writer.WriteLine($"set => {storage} = {Write(layout, field, storage, TypeNameEmitter.Emit(group.Storage.Type), "value")};");
        }
    }

    public static string Storage(PackedGroup group)
    {
        return $"this.{IdentifierSpelling.Of(group.Storage.Name)}";
    }

    public static string Read(PackedLayout layout, PackedField field, string storage, string type, string? underlying)
    {
        var slot = field.Slot;
        var bits = Differing($"(({Raw(layout, storage)} >> {slot.Offset}) & {Hex(slot.Mask)})", slot);
        var number = !slot.Signed ? bits : slot.Width == 64 ? $"(long){bits}" : $"((long)({bits} << {64 - slot.Width}) >> {64 - slot.Width})";
        return field.Kind switch
        {
            PackedKind.Flag => $"{bits} != 0UL",
            PackedKind.Variant => $"(({type}?)unchecked(({underlying}){number}))!",
            _ => $"unchecked(({type}){number})",
        };
    }

    public static string Write(PackedLayout layout, PackedField field, string storage, string storageType, string value)
    {
        var slot = field.Slot;
        var bits = field.Kind switch
        {
            PackedKind.Flag => $"({value} ? 1UL : 0UL)",
            PackedKind.Variant => $"(unchecked((ulong)(long){value}.Value) & {Hex(slot.Mask)})",
            _ => $"(unchecked((ulong)(long){value}) & {Hex(slot.Mask)})",
        };
        return $"unchecked(({storageType})(({Raw(layout, storage)} & ~{Hex(slot.Placed)}) | ({Differing(bits, slot)} << {slot.Offset})))";
    }

    public static string Raw(PackedLayout layout, string storage)
    {
        return layout.StorageSigned ? $"unchecked((ulong)({Unsigned(layout.StorageBits)}){storage})" : $"(ulong){storage}";
    }

    public static string Unsigned(int bits)
    {
        return bits switch
        {
            8 => "byte",
            16 => "ushort",
            32 => "uint",
            _ => "ulong",
        };
    }

    public static string Hex(ulong value)
    {
        return "0x" + value.ToString("X", CultureInfo.InvariantCulture) + "UL";
    }

    private static string Differing(string bits, PackedSlot slot)
    {
        return slot.DefaultBits == 0 ? bits : $"({bits} ^ {Hex(slot.DefaultBits)})";
    }

    private static string? Underlying(PackedField field)
    {
        return field.Kind == PackedKind.Variant && EnumClosings.Underlying(Requirement.Unrefined(field.Property.Type)) is { } underlying ? TypeNameEmitter.Emit(underlying) : null;
    }
}