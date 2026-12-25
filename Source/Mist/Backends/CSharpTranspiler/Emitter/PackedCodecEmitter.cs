using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class PackedCodecEmitter(CSharpWriter writer, string stem = "ǀPackedCodec", StructType? host = null)
{
    private int sequence;
    private readonly Dictionary<IMistType, string> emitted = new(ReferenceEqualityComparer.Instance);

    public string Emit(PackedShape shape, bool own = false, string? ownPrefix = null)
    {
        if(shape.Error is not null || shape.Kind == "open" || (shape.Parts ?? []).Any(HasOpenShape))
        {
            throw new InvalidOperationException($"ICE: packed codec requires a closed valid shape for {shape.Type.FullyQualifiedName}.");
        }

        var type = TypeNameEmitter.Emit(shape.Type);
        if(!own && Declaration(shape.Type) is StructType structure && IsSource(structure)
            && required?.GetValueOrDefault(structure)?.Exists(candidate => TypeIdentity.Same(candidate.Type, shape.Type)) == true)
        {
            var bridge = $"{type}.{OwnPrefix(structure, shape.Type)}";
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

        var prefix = own ? ownPrefix ?? "ǀPackedCodec" : $"{stem}{sequence++}";
        emitted[shape.Type] = prefix;
        var access = own ? "internal" : "private";
        if(NeedsReflection(shape))
        {
            using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(PackedStorage.Unwrap(shape.Type) as ConstructedType));
            var customEquality = PackedEquality.Expression(shape.Type);
            return PackedReflectionEmitter.Emit(shape, prefix, writer, customEquality);
        }

        var children = (shape.Parts ?? []).Select(part => (Part: part, Codec: Emit(part.Shape))).ToArray();
        var fields = children.Select((child, index) => Member(shape, child.Part, $"{prefix}Field{index}", own)).ToArray();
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
            else if(shape.Kind == "wideflags")
            {
                writer.WriteLine($"var value = default({type});");
                writer.WriteLine($"var fallback = {type}.__CreateDefault();");
                writer.WriteLine($"var owned = ~default({type});");
                writer.WriteLine($"for(var i = 0; i < {(shape.Bits + 7) / 8}; i++) value.Writeλ(i, (byte)(({PackedScalarEmitter.Bits}.Read(in first, offset + i * 8L, (int){TypeNames.Of("System.Math")}.Min(8L, {shape.Bits}L - i * 8L)) ^ (natural ? 0UL : (ulong)fallback.Readλ(i))) & owned.Readλ(i)));");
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
            else if(shape.Kind == "wideflags")
            {
                writer.WriteLine($"var fallback = {type}.__CreateDefault();");
                writer.WriteLine($"for(var i = 0; i < {(shape.Bits + 7) / 8}; i++) {PackedScalarEmitter.Bits}.Write(ref first, offset + i * 8L, (int){TypeNames.Of("System.Math")}.Min(8L, {shape.Bits}L - i * 8L), (ulong)(value.Readλ(i) ^ fallback.Readλ(i)));");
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
        var custom = PackedEquality.Expression(shape.Type);
        var equal = custom ?? (shape.Kind != "struct" ? "left == right" : string.Join(" && ", children.Select((child, index) => $"{child.Codec}Equal({fields[index]("left")}, {fields[index]("right")})").DefaultIfEmpty("true")));
        writer.WriteLine($"{access} static bool {prefix}Equal({type} left, {type} right) => {equal};");
        writer.WriteLine($"{access} static int {prefix}Hash({type} value)");
        using(writer.Block())
        {
            if(custom is not null)
            {
                writer.WriteLine(PackedEquality.HasHash(shape.Type) ? "return value.GetHashCode();" : "return 0;");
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
        var number = shape.Kind == "wideflags" ? "value.Numberλ()" : shape.Kind == "struct" ? string.Join(" | ", children.Where(child => child.Part.Shape.Bits > 0 && child.Part.Offset < 64).Select(child =>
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
                if(shape.Kind is "flags" or "wideflags" && EnumClosings.Declared(PackedStorage.Unwrap(shape.Type)) is { Packing: not null } flags)
                {
                    terms.Add($"(bits & ~{PackedScalarEmitter.Number(flags.OwnedFlags | flags.SkippedFlags, shape.Bits)}) == 0");
                }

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

    private static bool HasOpenShape(PackedPart part)
    {
        return part.Shape.Error is not null || part.Shape.Kind == "open" || (part.Shape.Parts ?? []).Any(HasOpenShape);
    }

    private Func<string, string> Member(PackedShape owner, PackedPart part, string name, bool own)
    {
        var type = TypeNameEmitter.Emit(owner.Type);
        var fieldType = TypeNameEmitter.Emit(part.Shape.Type);
        if(part.Member is not null && PackedStorage.Region(part.Member, owner.Type) is not null)
        {
            var slot = part.Member is Property property ? BackingStorage.Slot(property) : part.Name;
            return value => $"{value}.{IdentifierSpelling.Of(slot)}";
        }

        if(owner.Type is ITupleType || (own && Declaration(owner.Type) is StructType source && IsSource(source) && part.Member is not Property)
            || (part.Name == "Value" && part.Member is null))
        {
            return value => $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {value}.{IdentifierSpelling.Of(part.Name)})";
        }

        var metadata = part.Member is Property stored ? BackingStorage.MetadataName(stored) : part.Name;
        var attribute = $"[{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}({TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}.Field, Name = {PackedEmitter.Quote(metadata)})]";
        if(PackedStorage.Unwrap(owner.Type) is ConstructedType { Definition: StructType definition } closing)
        {
            var target = AccessorTarget.Opened(closing);
            var widths = AccessorTarget.Widths(definition, closing);
            var stem = $"{name}Accessor";
            var holder = new AccessorHolder(host is null ? stem : AccessorHolder.NameFor(host, stem), AccessorTarget.Parameters(definition, target, widths), [attribute, Signature(definition, part, target, widths)], target, widths);
            var arguments = holder.Parameters.Count == 0 ? "" : $"<{string.Join(", ", AccessorTarget.Arguments(definition, closing, target))}>";
            if(host is not null && AccessorHolder.IsInsideAGeneric(host))
            {
                holder.Place(host, writer);
            }
            else
            {
                using var unsubstituted = TypeNameEmitter.Unsubstituted();
                holder.Write("private", writer);
            }

            return value => $"{holder.Name}{arguments}.Get(ref {value})";
        }

        writer.WriteLine(attribute);
        writer.WriteLine($"private static extern ref {fieldType} {name}(ref {type} value);");
        return value => $"{name}(ref {value})";
    }

    private static string Signature(StructType definition, PackedPart part, ConstructedType target, IReadOnlyList<(MemberType Type, IReadOnlyList<int> Widths)> widths)
    {
        var open = AccessorTarget.Itself(definition);
        using var unsubstituted = TypeNameEmitter.Unsubstituted();
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(target));
        using var specialized = AccessorTarget.Enter(widths);
        return $"internal static extern ref {TypeNameEmitter.Emit(StorageType(open, part))} Get(ref {TypeNameEmitter.Emit(open)} value);";
    }

    private static IMistType StorageType(IMistType owner, PackedPart part)
    {
        var storage = ValueStorage.Describe(owner);
        var field = storage.Fields.FirstOrDefault(field => field.Name == part.Name
            && (part.Member is not Field || ReferenceEquals(field.Field, part.Member)));
        return field?.Type ?? (storage.BaseType is { } ancestor ? StorageType(ancestor, part)
            : throw new InvalidOperationException($"ICE: packed field {part.Name} has no storage in {owner.FullyQualifiedName}."));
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