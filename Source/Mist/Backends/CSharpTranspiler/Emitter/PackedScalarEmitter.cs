using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedScalarEmitter
{
    public static string Bits => TypeNames.Of("Mist.Backends.CSharpTranspiler.Runtime.PackedBits");
    private static string Unsafe => TypeNames.Of("System.Runtime.CompilerServices.Unsafe");

    public static string Read(PackedShape shape, string first, string offset, BigInteger? fixedOffset = null)
    {
        var bits = Raw(first, offset, (int)shape.Bits, fixedOffset);
        if(shape.Default != 0)
        {
            bits = $"({bits} ^ {Number(shape.Default, shape.Bits)})";
        }

        if(shape.Kind == "flags" && EnumClosings.Declared(PackedStorage.Unwrap(shape.Type)) is { Packing: not null } flags)
        {
            bits = $"({bits} & {Number(flags.OwnedFlags, shape.Bits)})";
        }

        var type = TypeNameEmitter.Emit(shape.Type);
        if(shape.Kind == "flags" && EnumClosings.Declared(PackedStorage.Unwrap(shape.Type)) is { Packing: not null } packed && !NativeEnum.Holds(packed))
        {
            return $"{type}.FromNumberλ({bits})";
        }

        if(shape.Kind == "enum")
        {
            var variants = shape.Variants ?? throw new InvalidOperationException("An enum needs variants.");
            var cases = variants.Select(variant => $"{Number(variant.Number, shape.Bits)} => {Variant(shape, variant.Name)}");
            return $"({bits} switch {{ {string.Join(", ", cases)}, _ => {Variant(shape, variants[0].Name)} }})";
        }

        if(shape.Kind == "bool")
        {
            return $"({bits} != 0)";
        }

        if(shape.Kind is "float" or "double")
        {
            return shape.Kind == "float" ? $"{TypeNames.Of("System.BitConverter")}.Int32BitsToSingle(unchecked((int){bits}))"
                : $"{TypeNames.Of("System.BitConverter")}.Int64BitsToDouble(unchecked((long){bits}))";
        }

        if(shape.Signed && shape.Bits < 64)
        {
            bits = $"((long)({bits} << {64 - shape.Bits}) >> {64 - shape.Bits})";
        }

        return $"unchecked(({type}){bits})";
    }

    public static string Encode(PackedShape shape, string value)
    {
        string bits;
        if(shape.Kind == "enum")
        {
            var enumeration = EnumClosings.Declared(PackedStorage.Unwrap(shape.Type))!;
            var native = NativeEnum.Holds(enumeration);
            var source = native ? $"unchecked((ulong){value})"
                : $"{Unsafe}.As<{TypeNameEmitter.Emit(shape.Type)}, {EnumNumbers.Storage(enumeration)}>(ref {value})";
            var cases = shape.Variants!.Select((variant, index) => $"{(native ? Number(variant.Number, 64) : EnumNumbers.Of(enumeration, enumeration.MembersList[index]).ToString(System.Globalization.CultureInfo.InvariantCulture))} => {Number(variant.Number, shape.Bits)}");
            bits = $"({source} switch {{ {string.Join(", ", cases)}, _ => throw new {TypeNames.Of("System.InvalidOperationException")}() }})";
        }
        else
        {
            bits = shape.Kind switch
            {
                "flags" when EnumClosings.Declared(PackedStorage.Unwrap(shape.Type)) is { Packing: not null } packed && !NativeEnum.Holds(packed) => $"{value}.Numberλ()",
                "bool" => $"({value} ? 1UL : 0UL)",
                "float" => $"unchecked((ulong)(uint){TypeNames.Of("System.BitConverter")}.SingleToInt32Bits({value}))",
                "double" => $"unchecked((ulong){TypeNames.Of("System.BitConverter")}.DoubleToInt64Bits({value}))",
                _ => $"unchecked((ulong){value})",
            };
        }

        return shape.Default == 0 ? bits : $"({bits} ^ {Number(shape.Default, shape.Bits)})";
    }

    public static void Write(PackedShape shape, string first, string offset, string value, CSharpWriter writer, BigInteger? fixedOffset = null)
    {
        writer.WriteLine($"var bits = {Encode(shape, value)};");
        Put(first, offset, (int)shape.Bits, "bits", writer, fixedOffset);
    }

    public static string Raw(string first, string offset, int width, BigInteger? fixedOffset = null)
    {
        if(fixedOffset is not { } start)
        {
            return $"{Bits}.Read(in {first}, {offset}, {width})";
        }

        var pieces = new List<string>();
        var done = 0;
        while(done < width)
        {
            var shift = (int)(start % 8);
            var count = Math.Min(width - done, 8 - shift);
            var read = $"((ulong)({Byte(first, start / 8)} >> {shift}) & 0x{(1 << count) - 1:X}UL)";
            pieces.Add(done == 0 ? read : $"({read} << {done})");
            done += count;
            start += count;
        }

        return $"({string.Join(" | ", pieces)})";
    }

    public static void Put(string first, string offset, int width, string value, CSharpWriter writer, BigInteger? fixedOffset = null)
    {
        if(fixedOffset is not { } start)
        {
            writer.WriteLine($"{Bits}.Write(ref {first}, {offset}, {width}, {value});");
            return;
        }

        var done = 0;
        while(done < width)
        {
            var shift = (int)(start % 8);
            var count = Math.Min(width - done, 8 - shift);
            var mask = ((1 << count) - 1) << shift;
            var at = Byte(first, start / 8);
            writer.WriteLine($"{at} = (byte)(((ulong){at} & {255 ^ mask}UL) | ((({value} >> {done}) << {shift}) & {mask}UL));");
            done += count;
            start += count;
        }
    }

    public static string Number(BigInteger number, BigInteger width)
    {
        return $"0x{number & ((BigInteger.One << (int)width) - 1):X}UL";
    }

    private static string Byte(string first, BigInteger index)
    {
        return index == 0 ? $"{Unsafe}.AsRef(in {first})" : $"{Unsafe}.Add(ref {Unsafe}.AsRef(in {first}), (nint){index})";
    }

    private static string Variant(PackedShape shape, string name)
    {
        var enumeration = EnumClosings.Declared(PackedStorage.Unwrap(shape.Type))!;
        return $"{TypeNameEmitter.Emit(shape.Type)}.{EnumMemberSpelling.Of(enumeration, name)}";
    }
}