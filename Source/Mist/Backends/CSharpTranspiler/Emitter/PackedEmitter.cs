using System.Globalization;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Exploration (MIST-4210): a packed field is a C# property that shifts and masks the group's one number.
/// </summary>
internal static class PackedEmitter
{
    public static void EmitProperty(Property property, CSharpWriter writer)
    {
        var access = MemberModifierEmitter.Emit(property.Modifiers, false);
        var name = IdentifierSpelling.Of(property.Name);
        if(property.PackedRaw is { } raw)
        {
            writer.WriteLine($"{access}{TypeNameEmitter.Emit(property.Type)} {name} {{ get => this.{IdentifierSpelling.Of(raw.Storage.Name)}; }}");
            return;
        }

        var entry = property.Packed!;
        var layout = PackedLayout.Of(entry.Group);
        var slot = layout.Slots[entry];
        var storage = $"this.{IdentifierSpelling.Of(entry.Group.Storage.Name)}";
        var storageType = TypeNameEmitter.Emit(entry.Group.Storage.Type);
        var unsigned = Unsigned(layout.StorageBits);
        var mask = Hex(slot.Mask);
        var bits = $"(((ulong)unchecked(({unsigned}){storage}) >> {slot.Offset}) & {mask})";
        var typeName = TypeNameEmitter.Emit(property.Type);
        var read = slot.Kind switch
        {
            PackedKind.Flag => $"{bits} != 0UL",
            PackedKind.Variant => $"(({typeName}?)({TypeNameEmitter.Emit(slot.Variants!.UnderlyingType!)}){bits})!",
            _ => $"({TypeNameEmitter.Emit(Requirement.Unrefined(property.Type))}){bits}",
        };
        var written = slot.Kind switch
        {
            PackedKind.Flag => "(value ? 1UL : 0UL)",
            PackedKind.Variant => $"((ulong)({TypeNameEmitter.Emit(slot.Variants!.UnderlyingType!)})value & {mask})",
            _ => $"((ulong)value & {mask})",
        };

        writer.WriteLine($"{access}{typeName} {name}");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"get => {read};");
        writer.WriteLine($"set => {storage} = unchecked(({storageType})({unsigned})(((ulong)unchecked(({unsigned}){storage}) & ~({mask} << {slot.Offset})) | ({written} << {slot.Offset})));");
        writer.Dedent();
        writer.WriteLine("}");
    }

    public static void EmitFromNumber(Method method, PackedGroup group, CSharpWriter writer)
    {
        var layout = PackedLayout.Of(group);
        var owner = TypeNameEmitter.Emit(method.DeclaringType!);
        writer.WriteLine($"public static {owner}? {IdentifierSpelling.Of(method.Name)}({TypeNameEmitter.Emit(group.Storage.Type)} number)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"ulong bits = unchecked(({Unsigned(layout.StorageBits)})number);");
        foreach(var slot in layout.Slots.Values.Where(slot => !slot.EveryPatternIsValid))
        {
            var field = $"((bits >> {slot.Offset}) & {Hex(slot.Mask)})";
            var valid = slot.Kind == PackedKind.Variant
                ? string.Join(" || ", slot.Values.Select(value => $"{field} == {value.ToString(CultureInfo.InvariantCulture)}UL"))
                : $"{field} >= {slot.Low.ToString(CultureInfo.InvariantCulture)}UL && {field} <= {slot.High.ToString(CultureInfo.InvariantCulture)}UL";
            writer.WriteLine($"if(!({valid})) {{ return null; }}");
        }

        writer.WriteLine($"var made = new {owner}();");
        writer.WriteLine($"made.{IdentifierSpelling.Of(group.Storage.Name)} = number;");
        writer.WriteLine("return made;");
        writer.Dedent();
        writer.WriteLine("}");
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
}
