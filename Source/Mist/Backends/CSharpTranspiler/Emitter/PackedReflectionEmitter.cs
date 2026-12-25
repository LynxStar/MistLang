using System.Globalization;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedReflectionEmitter
{
    [field: ThreadStatic]
    public static bool Used { get; private set; }

    public static void Reset()
    {
        Used = false;
    }

    private static string Runtime => TypeNames.Of("Mist.Backends.CSharpTranspiler.Runtime.PackedReflection");

    public static string Emit(PackedShape shape, string prefix, CSharpWriter writer, string? customEquality)
    {
        Used = true;
        var type = TypeNameEmitter.Emit(shape.Type);
        var descriptor = prefix + "Shape";
        writer.WriteLine($"private static readonly {Runtime}.Shape {descriptor} = {Shape(shape)};");
        writer.WriteLine($"private static {type} {prefix}Read(in byte first, long offset, bool natural = false) => natural ? {Runtime}.ReadNatural<{type}>(in first, checked((int)((offset + {shape.Bits} + 7) / 8)), offset, {descriptor}) : {Runtime}.Read<{type}>(in first, checked((int)((offset + {shape.Bits} + 7) / 8)), offset, {descriptor});");
        writer.WriteLine($"private static void {prefix}Write(ref byte first, long offset, {type} value) => {Runtime}.Write(ref first, checked((int)((offset + {shape.Bits} + 7) / 8)), offset, {descriptor}, value);");
        var equal = customEquality ?? $"{Runtime}.Equal(left, right, {descriptor})";
        var hash = PackedEquality.HasHash(shape.Type) ? "value.GetHashCode()" : customEquality is not null ? "0" : $"{Runtime}.Hash(value, {descriptor})";
        writer.WriteLine($"private static bool {prefix}Equal({type} left, {type} right) => {equal};");
        writer.WriteLine($"private static int {prefix}Hash({type} value) => {hash};");
        if(shape.Bits <= 64)
        {
            writer.WriteLine($"private static ulong {prefix}Number({type} value) => {Runtime}.Number(value, {descriptor});");
            writer.WriteLine($"private static bool {prefix}Valid(ulong number, int offset) => {Runtime}.ValidNumber(number, offset, {descriptor});");
        }

        return prefix;
    }

    private static string Shape(PackedShape shape)
    {
        var parts = string.Join(", ", (shape.Parts ?? []).Select(part => $"new {Runtime}.Part({PackedEmitter.Quote(part.Member is Property property ? BackingStorage.Slot(property) : part.Name)}, {part.Offset}, {Shape(part.Shape)})"));
        var variants = string.Join(", ", (shape.Variants ?? []).Select(variant => $"new {Runtime}.Variant({PackedEmitter.Quote(variant.Name)}, {PackedEmitter.Quote(variant.Number.ToString(CultureInfo.InvariantCulture))})"));
        var ranges = string.Join(", ", (shape.Ranges ?? []).Select(range => $"new {Runtime}.Range({PackedEmitter.Quote(range.Low.ToString(CultureInfo.InvariantCulture))}, {PackedEmitter.Quote(range.High.ToString(CultureInfo.InvariantCulture))})"));
        var mask = shape.Kind == "enum" ? (BigInteger.One << (int)shape.Bits) - 1 : BigInteger.Zero;
        var type = TypeNameEmitter.Emit(shape.Type);
        var predicate = BodyEmitter.PackedPredicate(shape.Type, $"(({type})packedValue)");
        var test = predicate is null ? "" : $", packedValue => {predicate}, typeof({type})";
        return $"new {Runtime}.Shape({PackedEmitter.Quote(shape.Kind)}, {shape.Bits}, {(shape.Signed ? "true" : "false")}, {PackedEmitter.Quote((shape.Default & mask).ToString(CultureInfo.InvariantCulture))}, new {Runtime}.Part[] {{ {parts} }}, new {Runtime}.Variant[] {{ {variants} }}, new {Runtime}.Range[] {{ {ranges} }}{test})";
    }
}