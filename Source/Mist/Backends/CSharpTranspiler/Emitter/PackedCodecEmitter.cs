using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class PackedCodecEmitter(CSharpWriter writer, string stem = "ǀPackedCodec")
{
    [ThreadStatic]
    private static HashSet<StructType>? required;
    private int sequence;
    private readonly Dictionary<IMistType, string> emitted = new(ReferenceEqualityComparer.Instance);

    public static void Prepare(ProgramModelClass model)
    {
        required = [];
        PackedReflectionEmitter.Reset();
        var types = SourceTypes.Of(model).OfType<StructType>().Cast<IMistType>()
            .Concat(model.TypeInterner.ConstructedTypes.ToArray());
        foreach(var type in types)
        {
            var declared = Declaration(type);
            if(declared is not StructType { PackedRegions.Count: > 0 } structure)
            {
                continue;
            }

            foreach(var region in structure.PackedRegions)
            {
                foreach(var part in PackedLayout.Region(type, region).Parts)
                {
                    Visit(part.Shape);
                }
            }
        }
    }

    private static void Visit(PackedShape shape)
    {
        if(Declaration(shape.Type) is StructType structure && IsSource(structure))
        {
            _ = required!.Add(structure);
        }

        foreach(var part in shape.Parts ?? [])
        {
            Visit(part.Shape);
        }
    }

    public static void EmitOwn(IMistType type, CSharpWriter writer)
    {
        if(Declaration(type) is not StructType structure || required?.Contains(structure) != true)
        {
            return;
        }

        var shape = PackedShape.Of(type);
        if(shape.Error is null)
        {
            _ = new PackedCodecEmitter(writer, "ǀPackedMemberCodec").Emit(shape, own: true);
        }
    }

    public string Emit(PackedShape shape, bool own = false)
    {
        var type = TypeNameEmitter.Emit(shape.Type);
        if(!own && Declaration(shape.Type) is StructType structure && IsSource(structure) && required?.Contains(structure) == true)
        {
            var bridge = $"{type}.ǀPackedCodec";
            if(shape.Bits <= 64 && BodyEmitter.PackedPredicate(shape.Type, "value") is { } predicate)
            {
                return RefinedBridge(shape, bridge, predicate);
            }

            return bridge;
        }

        if(!own && emitted.TryGetValue(shape.Type, out var existing))
        {
            return existing;
        }

        var prefix = own ? "ǀPackedCodec" : $"{stem}{sequence++}";
        emitted[shape.Type] = prefix;
        var access = own ? "internal" : "private";
        if(NeedsReflection(shape))
        {
            using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(PackedStorage.Unwrap(shape.Type) as ConstructedType));
            var customEquality = Declaration(shape.Type) is StructType declared && PackedEmitter.HasSameTypeOperator(declared, ProgramModel.Model.Enums.OperatorKind.EqualEqual);
            return PackedReflectionEmitter.Emit(shape, prefix, writer, customEquality);
        }

        var children = (shape.Parts ?? []).Select(part => (Part: part, Codec: Emit(part.Shape))).ToArray();
        var fields = children.Select((child, index) => Member(shape, child.Part, $"{prefix}Field{index}")).ToArray();
        writer.WriteLine($"{access} static {type} {prefix}Read(in byte first, long offset, bool natural = false)");
        using(writer.Block())
        {
            if(shape.Kind == "struct")
            {
                writer.WriteLine($"var value = default({type});");
                for(var index = 0; index < children.Length; index++)
                {
                    var (part, codec) = children[index];
                    writer.WriteLine($"{fields[index]("value")} = {codec}Read(in first, offset + {part.Offset}, natural);");
                }

                writer.WriteLine("return value;");
            }
            else if(shape.Kind == "decimal")
            {
                var words = Enumerable.Range(0, 3).Select(index => $"unchecked((int){PackedScalarEmitter.Raw("first", $"offset + {index * 32}", 32)})");
                writer.WriteLine($"var flags = {PackedScalarEmitter.Raw("first", "offset + 96", 32)};");
                writer.WriteLine($"return new decimal({string.Join(", ", words)}, (flags & 0x80000000UL) != 0, (byte)((flags >> 16) & 255));");
            }
            else
            {
                writer.WriteLine($"return natural ? {PackedScalarEmitter.Read(shape with { Default = 0 }, "first", "offset")} : {PackedScalarEmitter.Read(shape, "first", "offset")};");
            }
        }

        writer.WriteLine($"{access} static void {prefix}Write(ref byte first, long offset, {type} value)");
        using(writer.Block())
        {
            if(shape.Kind == "struct")
            {
                for(var index = 0; index < children.Length; index++)
                {
                    var (part, codec) = children[index];
                    writer.WriteLine($"{codec}Write(ref first, offset + {part.Offset}, {fields[index]("value")});");
                }
            }
            else if(shape.Kind == "decimal")
            {
                writer.WriteLine($"{TypeNames.Of("System.Span")}<int> words = stackalloc int[4];");
                writer.WriteLine("_ = decimal.GetBits(value, words);");
                for(var index = 0; index < 4; index++)
                {
                    PackedScalarEmitter.Put("first", $"offset + {index * 32}", 32, $"unchecked((uint)words[{index}])", writer);
                }
            }
            else
            {
                PackedScalarEmitter.Write(shape, "first", "offset", "value", writer);
            }
        }

        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(PackedStorage.Unwrap(shape.Type) as ConstructedType));
        var custom = Declaration(shape.Type) is StructType owner && PackedEmitter.HasSameTypeOperator(owner, ProgramModel.Model.Enums.OperatorKind.EqualEqual);
        var equal = shape.Kind != "struct" || custom ? "left == right" : string.Join(" && ", children.Select((child, index) => $"{child.Codec}Equal({fields[index]("left")}, {fields[index]("right")})").DefaultIfEmpty("true"));
        writer.WriteLine($"{access} static bool {prefix}Equal({type} left, {type} right) => {equal};");
        writer.WriteLine($"{access} static int {prefix}Hash({type} value)");
        using(writer.Block())
        {
            if(custom)
            {
                writer.WriteLine("return 0;");
            }
            else if(shape.Kind == "struct")
            {
                writer.WriteLine($"var hash = new {TypeNames.Of("System.HashCode")}();");
                for(var index = 0; index < children.Length; index++)
                {
                    writer.WriteLine($"hash.Add({children[index].Codec}Hash({fields[index]("value")}));");
                }

                writer.WriteLine("return hash.ToHashCode();");
            }
            else
            {
                writer.WriteLine("return value.GetHashCode();");
            }
        }

        if(shape.Bits <= 64)
        {
            EmitNumber(shape, prefix, access, children, fields);
        }

        return prefix;
    }

    private string RefinedBridge(PackedShape shape, string bridge, string predicate)
    {
        if(emitted.TryGetValue(shape.Type, out var existing))
        {
            return existing;
        }

        var prefix = $"{stem}{sequence++}";
        emitted[shape.Type] = prefix;
        var type = TypeNameEmitter.Emit(shape.Type);
        writer.WriteLine($"private static {type} {prefix}Read(in byte first, long offset, bool natural = false) => {bridge}Read(in first, offset, natural);");
        writer.WriteLine($"private static void {prefix}Write(ref byte first, long offset, {type} value) => {bridge}Write(ref first, offset, value);");
        writer.WriteLine($"private static bool {prefix}Equal({type} left, {type} right) => {bridge}Equal(left, right);");
        writer.WriteLine($"private static int {prefix}Hash({type} value) => {bridge}Hash(value);");
        writer.WriteLine($"private static ulong {prefix}Number({type} value) => {bridge}Number(value);");
        writer.WriteLine($"private static bool {prefix}Valid(ulong number, int offset)");
        using(writer.Block())
        {
            writer.WriteLine($"if(!{bridge}Valid(number, offset)) return false;");
            writer.WriteLine($"{TypeNames.Of("System.Span")}<byte> buffer = stackalloc byte[8];");
            writer.WriteLine($"{PackedScalarEmitter.Bits}.Write(ref buffer[0], 0, 64, number >> offset);");
            writer.WriteLine($"var value = {bridge}Read(in buffer[0], 0, true);");
            writer.WriteLine($"return {predicate};");
        }

        return prefix;
    }

    private void EmitNumber(PackedShape shape, string prefix, string access,
        (PackedPart Part, string Codec)[] children, Func<string, string>[] fields)
    {
        var type = TypeNameEmitter.Emit(shape.Type);
        var number = shape.Kind == "struct" ? string.Join(" | ", children.Where(child => child.Part.Shape.Bits > 0 && child.Part.Offset < 64).Select(child =>
        {
            var index = Array.IndexOf(children, child);
            return $"({child.Codec}Number({fields[index]("value")}) << {child.Part.Offset})";
        }).DefaultIfEmpty("0UL")) : $"({PackedScalarEmitter.Encode(shape with { Default = 0 }, "value")} & {PackedScalarEmitter.Number(-1, shape.Bits)})";
        writer.WriteLine($"{access} static ulong {prefix}Number({type} value) => {number};");
        writer.WriteLine($"{access} static bool {prefix}Valid(ulong number, int offset)");
        using(writer.Block())
        {
            var terms = new List<string>();
            if(shape.Kind == "struct")
            {
                terms.AddRange(children.Select(child => $"{child.Codec}Valid(number, offset + {child.Part.Offset})"));
            }
            else
            {
                writer.WriteLine($"var bits = (number >> offset) & {PackedScalarEmitter.Number(-1, shape.Bits)};");
                if(shape.Kind == "enum")
                {
                    terms.Add($"({string.Join(" || ", shape.Variants!.Select(variant => $"bits == {PackedScalarEmitter.Number(variant.Number, shape.Bits)}"))})");
                }

                if(shape.Ranges is { Count: > 0 } ranges)
                {
                    var signed = shape.Signed ? $"((long)(bits << {64 - shape.Bits}) >> {64 - shape.Bits})" : "bits";
                    terms.Add($"({string.Join(" || ", ranges.Select(range => $"({signed} >= {Bound(range.Low, shape.Signed)} && {signed} <= {Bound(range.High, shape.Signed)})"))})");
                }
            }

            if(BodyEmitter.PackedPredicate(shape.Type, "value") is { } predicate)
            {
                writer.WriteLine($"{TypeNames.Of("System.Span")}<byte> buffer = stackalloc byte[8];");
                writer.WriteLine($"{PackedScalarEmitter.Bits}.Write(ref buffer[0], 0, 64, number >> offset);");
                writer.WriteLine($"var value = {prefix}Read(in buffer[0], 0, true);");
                terms.Add(predicate);
            }

            writer.WriteLine($"return {string.Join(" && ", terms.DefaultIfEmpty("true"))};");
        }
    }

    private Func<string, string> Member(PackedShape owner, PackedPart part, string name)
    {
        var type = TypeNameEmitter.Emit(owner.Type);
        var fieldType = TypeNameEmitter.Emit(part.Shape.Type);
        if(part.Member is not null && PackedStorage.Region(part.Member, owner.Type) is not null)
        {
            var slot = part.Member is Property property ? BackingStorage.Slot(property) : part.Name;
            return value => $"{value}.{IdentifierSpelling.Of(slot)}";
        }

        if(owner.Type is ITupleType || (Declaration(owner.Type) is StructType source && IsSource(source) && part.Member is not Property)
            || (part.Name == "Value" && part.Member is null))
        {
            return value => $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {value}.{IdentifierSpelling.Of(part.Name)})";
        }

        var metadata = part.Member is Property stored ? BackingStorage.MetadataName(stored) : part.Name;
        var attribute = $"[{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}({TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}.Field, Name = {PackedEmitter.Quote(metadata)})]";
        if(PackedStorage.Unwrap(owner.Type) is ConstructedType { Definition: StructType { ImportedStorage: { } storage } definition } closing)
        {
            var arguments = $"<{string.Join(", ", closing.TypeArguments.Select(TypeNameEmitter.Emit))}>";
            using var unsubstituted = TypeNameEmitter.Unsubstituted();
            var parameters = definition.TypeParametersList;
            var open = new ConstructedType(definition, parameters.Cast<IMistType>().ToArray());
            var original = storage.Fields.First(field => field.Name == part.Name).Type;
            writer.WriteLine($"private static class {name}Accessor<{string.Join(", ", parameters.Select(parameter => parameter.Name))}>");
            ConstraintEmitter.Emit(parameters, writer);
            using(writer.Block())
            {
                writer.WriteLine(attribute);
                writer.WriteLine($"internal static extern ref {TypeNameEmitter.Emit(original)} Get(ref {TypeNameEmitter.Emit(open)} value);");
            }

            return value => $"{name}Accessor{arguments}.Get(ref {value})";
        }

        writer.WriteLine(attribute);
        writer.WriteLine($"private static extern ref {fieldType} {name}(ref {type} value);");
        return value => $"{name}(ref {value})";
    }

    private static string Bound(BigInteger value, bool signed)
    {
        return signed ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L" : PackedScalarEmitter.Number(value, 64);
    }

    private static IMistType Declaration(IMistType type)
    {
        var bare = PackedStorage.Unwrap(type);
        return (bare as ConstructedType)?.Definition ?? bare;
    }

    internal static bool NeedsReflection(PackedShape shape)
    {
        if(Declaration(shape.Type) is StructType structure && IsSource(structure))
        {
            return false;
        }

        return (shape.Parts ?? []).Any(part =>
            (!(Declaration(part.Shape.Type) is StructType declared && IsSource(declared)) && !PackedEmitter.Flattens(part.Shape.Type))
            || NeedsReflection(part.Shape));
    }

    private static bool IsSource(StructType type)
    {
        return type.Assembly.HasMistSource && type.ImportedStorage is null && type.ClrMetadataName is null && !type.IsIntrinsic;
    }
}