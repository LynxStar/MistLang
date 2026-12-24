using System.Globalization;
using Mist.ProgramAnalysis.Packing;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Exploration MIST-4211. A packed struct's fields are emitted as properties over one number, so C# refuses
/// a reference to one by itself; the Mist refusal is <c>PackedStructAnalyzer</c>'s.
/// </summary>
internal static class PackedEmitter
{
    public static bool Owns(Field field, MemberModifiers modifiers)
    {
        return !modifiers.IsStatic && field.DeclaringType is StructType { Packed: not null };
    }

    public static string Backing(StructType packed)
    {
        return $"__packed_{packed.Name}";
    }

    public static void EmitField(Field field, string modifiers, string typeName, CSharpWriter writer)
    {
        var layout = PackedLayout.Of(field.DeclaringType)!;
        var slot = layout.Slots.FirstOrDefault(candidate => ReferenceEquals(candidate.Field, field));
        var name = IdentifierSpelling.Of(field.Name);
        if(slot is null || slot.Offset + slot.Width > layout.Storage.Bits)
        {
            writer.WriteLine($"{modifiers}{typeName} {name};");
            return;
        }

        var backing = Backing(layout.Type);
        var keyword = layout.Storage.Keyword;
        var mask = Mask(slot.Width);
        var raw = $"((unchecked((ulong){backing}) >> {slot.Offset}) & {mask})";
        writer.WriteLine($"{modifiers.Replace("readonly ", "", StringComparison.Ordinal)}{typeName} {name}");
        using(writer.Block())
        {
            writer.WriteLine($"readonly get {{ return {Decode(slot, raw)}; }}");
            writer.WriteLine(
                $"set {{ {backing} = unchecked(({keyword})((unchecked((ulong){backing}) & ~({mask} << {slot.Offset})) | (({Encode(slot, "value")} & {mask}) << {slot.Offset}))); }}");
        }
    }

    public static void EmitStorage(StructType self, IEnumerable<Field> instanceFields, CSharpWriter writer)
    {
        var owners = instanceFields.Select(field => field.DeclaringType).OfType<StructType>().Where(owner => owner.Packed is not null).Distinct().ToList();
        foreach(var owner in owners)
        {
            writer.WriteLine($"private {owner.Packed!.Keyword} {Backing(owner)};");
        }

        if(self.Packed is null || PackedLayout.Of(self) is not { } layout || layout.Unsized.Count > 0 || layout.UsedBits > layout.Storage.Bits)
        {
            return;
        }

        var name = TypeNameEmitter.Emit(self);
        var backing = Backing(self);
        var keyword = layout.Storage.Keyword;
        writer.WriteLine($"public readonly ulong __ToBits() {{ return unchecked((ulong){backing}) & {Mask(layout.Storage.Bits)}; }}");
        writer.WriteLine($"public readonly {keyword} __ToStorage() {{ return {backing}; }}");
        writer.WriteLine($"public static {name} __FromBits(ulong raw) {{ var made = default({name}); made.{backing} = unchecked(({keyword})raw); return made; }}");
        writer.WriteLine("public static bool __ValidBits(ulong raw)");
        using(writer.Block())
        {
            writer.WriteLine($"raw &= {Mask(layout.Storage.Bits)};");
            if(layout.UsedBits < 64)
            {
                writer.WriteLine($"if((raw >> {layout.UsedBits}) != 0UL) {{ return false; }}");
            }

            foreach(var slot in layout.Slots)
            {
                var part = $"((raw >> {slot.Offset}) & {Mask(slot.Width)})";
                switch(slot.Kind)
                {
                    case PackedKind.Enum:
                        writer.WriteLine($"if({EnumLookup(slot, part)} is null) {{ return false; }}");
                        break;
                    case PackedKind.Nested:
                        writer.WriteLine($"if(!{TypeNameEmitter.Emit(slot.Bare)}.__ValidBits({part})) {{ return false; }}");
                        break;
                    case PackedKind.Integer when slot.Ranges is { } ranges:
                        var held = $"((long){Decode(slot, part)})";
                        var admitted = string.Join(" || ", ranges.Select(range =>
                            $"({held} >= {range.Low.ToString(CultureInfo.InvariantCulture)}L && {held} <= {range.High.ToString(CultureInfo.InvariantCulture)}L)"));
                        writer.WriteLine($"if(!({admitted})) {{ return false; }}");
                        break;
                }
            }

            writer.WriteLine("return true;");
        }

        writer.WriteLine($"public static {name}? __TryFromBits(ulong raw) {{ return __ValidBits(raw) ? __FromBits(raw) : null; }}");

        if(!self.MethodsList.Exists(method => method.Name == "ToString"))
        {
            writer.WriteLine("public override readonly string ToString()");
            using(writer.Block())
            {
                writer.WriteLine("var parts = new global::System.Collections.Generic.List<string>();");
                foreach(var slot in layout.Slots)
                {
                    var member = IdentifierSpelling.Of(slot.Field.Name);
                    writer.WriteLine(slot.Kind switch
                    {
                        PackedKind.Boolean => $"if({member}) {{ parts.Add(\"{slot.Field.Name}\"); }}",
                        PackedKind.Integer => $"parts.Add(\"{slot.Field.Name}=\" + {member}.ToString(global::System.Globalization.CultureInfo.InvariantCulture));",
                        PackedKind.Nested => $"parts.Add(\"{slot.Field.Name}=(\" + {member}.ToString() + \")\");",
                        _ => $"parts.Add(\"{slot.Field.Name}=\" + {member}.ToString());",
                    });
                }

                writer.WriteLine("return parts.Count == 0 ? \"none\" : string.Join(\", \", parts);");
            }
        }

        if(!self.OperatorsList.Exists(op => op.Kind is OperatorKind.EqualEqual or OperatorKind.NotEqual))
        {
            writer.WriteLine($"public static bool operator ==({name} left, {name} right) {{ return left.{backing} == right.{backing}; }}");
            writer.WriteLine($"public static bool operator !=({name} left, {name} right) {{ return left.{backing} != right.{backing}; }}");
            writer.WriteLine($"public override readonly bool Equals(object? other) {{ return other is {name} same && same.{backing} == {backing}; }}");
            writer.WriteLine($"public override readonly int GetHashCode() {{ return {backing}.GetHashCode(); }}");
        }
    }

    private static string Mask(int width)
    {
        return width >= 64 ? "0xFFFFFFFFFFFFFFFFUL" : $"0x{(1UL << width) - 1:X}UL";
    }

    private static string EnumLookup(PackedSlot slot, string raw)
    {
        var declared = EnumClosings.Declared(slot.Bare)!;
        return $"(({TypeNameEmitter.Emit(slot.Bare)}?)unchecked(({TypeNameEmitter.Emit(declared.UnderlyingType!)}){raw}))";
    }

    private static string Decode(PackedSlot slot, string raw)
    {
        var typeName = TypeNameEmitter.Emit(slot.Kind == PackedKind.Integer ? slot.Field.Type : slot.Bare);
        var shift = 64 - slot.Width;
        return slot.Kind switch
        {
            PackedKind.Boolean => $"{raw} != 0UL",
            PackedKind.Enum => $"{EnumLookup(slot, raw)}!",
            PackedKind.Nested => $"{typeName}.__FromBits({raw})",
            _ when slot.IsSigned => $"unchecked(({typeName})(((long)({raw} << {shift})) >> {shift}))",
            _ => $"unchecked(({typeName}){raw})",
        };
    }

    private static string Encode(PackedSlot slot, string value)
    {
        return slot.Kind switch
        {
            PackedKind.Boolean => $"({value} ? 1UL : 0UL)",
            PackedKind.Enum => $"unchecked((ulong)(long){value}.Value)",
            PackedKind.Nested => $"{value}.__ToBits()",
            _ => $"unchecked((ulong)(long){value})",
        };
    }
}
