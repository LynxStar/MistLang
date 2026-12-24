using System.Globalization;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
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
    public const string NumberName = "__PackedNumber";

    public const string FromName = "__PackedFrom";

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

    public static void EmitNumber(MistType type, string typeName, CSharpWriter writer, ref bool anyEmitted)
    {
        if(PackedGroups.OnlyGroup(type) is not { } group)
        {
            return;
        }

        var layout = PackedLayout.Of(group);
        var storageType = TypeNameEmitter.Emit(group.Storage.Type);
        var storage = IdentifierSpelling.Of(group.Storage.Name);
        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"public readonly {storageType} {NumberName}() => {Number(layout, Storage(group), storageType)};");
        writer.WriteBlankLine();
        writer.WriteLine($"public static {typeName}? {FromName}({storageType} number)");
        using(writer.Block())
        {
            writer.WriteLine($"var bits = {Raw(layout, "number")};");
            foreach(var refused in Refused(layout, "bits"))
            {
                writer.WriteLine($"if({refused})");
                using(writer.Block())
                {
                    writer.WriteLine("return null;");
                }

                writer.WriteBlankLine();
            }

            writer.WriteLine($"var value = default({typeName});");
            writer.WriteLine($"value.{storage} = {Stored(layout, "bits", storageType)};");
            writer.WriteLine("return value;");
        }

        if(!DeclaresComparison(type))
        {
            writer.WriteBlankLine();
            writer.WriteLine($"public static bool operator ==({typeName} left, {typeName} right) => left.{storage} == right.{storage};");
            writer.WriteBlankLine();
            writer.WriteLine($"public static bool operator !=({typeName} left, {typeName} right) => left.{storage} != right.{storage};");
        }
    }

    public static string Convert(PackedConversion conversion, IMistType target, string operand)
    {
        return conversion == PackedConversion.ToNumber
            ? $"({operand}).{NumberName}()"
            : $"{TypeNameEmitter.Emit(target)}.{FromName}(unchecked(({TypeNameEmitter.Emit(PackedGroups.OnlyGroup(target)!.Storage.Type)})({operand})))";
    }

    public static string Number(PackedLayout layout, string storage, string storageType)
    {
        return layout.DefaultMask == 0 ? storage : $"unchecked(({storageType})({Raw(layout, storage)} ^ {Hex(layout.DefaultMask)}))";
    }

    public static string Stored(PackedLayout layout, string bits, string storageType)
    {
        return layout.DefaultMask == 0 ? $"unchecked(({storageType}){bits})" : $"unchecked(({storageType})({bits} ^ {Hex(layout.DefaultMask)}))";
    }

    public static IEnumerable<string> Refused(PackedLayout layout, string bits)
    {
        if(layout.ReservedMask != 0)
        {
            yield return $"({bits} & {Hex(layout.ReservedMask)}) != 0UL";
        }

        foreach(var field in layout.Fields.Where(field => !field.EveryPatternIsAValue))
        {
            var slot = field.Slot;
            var admitted = string.Join(" or ", field.Patterns.Select(pattern => Pattern(pattern.Low, pattern.High, slot.Mask)));
            yield return $"(({bits} >> {slot.Offset}) & {Hex(slot.Mask)}) is not ({admitted})";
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

    private static string Pattern(ulong low, ulong high, ulong mask)
    {
        return low == high ? Hex(low)
            : low == 0 ? $"<= {Hex(high)}"
            : high == mask ? $">= {Hex(low)}"
            : $">= {Hex(low)} and <= {Hex(high)}";
    }

    public static bool DeclaresComparison(MistType type)
    {
        return type is MemberType { OperatorsList: var declared } && declared.Exists(op => op.Kind is OperatorKind.EqualEqual or OperatorKind.NotEqual
            && op.ParametersList.TrueForAll(parameter => IsItself(Requirement.Unrefined(parameter.Type), type)));
    }

    private static bool IsItself(IMistType written, MistType? owner)
    {
        return ReferenceEquals(written, owner)
            || (written is ConstructedType closed && owner is MemberType definition && ReferenceEquals(closed.Definition, definition)
                && closed.TypeArguments.SequenceEqual<object>(definition.TypeParametersList, ReferenceEqualityComparer.Instance)
                && (closed.Enclosing is null || IsItself(closed.Enclosing, definition.DeclaringType)));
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