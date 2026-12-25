using System.Globalization;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedEmitter
{
    [ThreadStatic]
    private static List<(PackedRegion Region, PackedLayout Layout)>? layouts;

    [ThreadStatic]
    private static StructType? self;

    [ThreadStatic]
    private static IReadOnlyList<Method>? methods;

    [field: ThreadStatic]
    public static bool Used { get; private set; }

    public static void Reset()
    {
        Used = false;
    }

    public static string Runtime => TypeNames.Of("Mist.Backends.CSharpTranspiler.Runtime.MistPacked");

    public static IDisposable Enter(MemberType owner, FlattenedStruct? flattened)
    {
        var outer = layouts;
        var parent = self;
        var outerMethods = methods;
        self = owner as StructType;
        methods = flattened is not null ? flattened.Methods : self?.MethodsList;
        layouts = [];
        if(self is not null)
        {
            var specialization = UnionSpecialization.Current();
            var current = ReferenceEquals(specialization?.Definition, self) ? specialization : TypeNameEmitter.Closed(self);
            if(self.PackedRegions.Find(region => region.WholeType) is { } whole)
            {
                layouts.Add((whole, PackedLayout.Of(current)));
            }
            else
            {
                foreach(var ancestor in flattened?.Ancestors ?? [])
                {
                    foreach(var region in ancestor.Definition.PackedRegions)
                    {
                        layouts.Add((region, PackedLayout.Region(TypeNameEmitter.Closed(ancestor.Reference), region)));
                    }
                }

                foreach(var region in self.PackedRegions)
                {
                    layouts.Add((region, PackedLayout.Region(current, region)));
                }
            }
        }

        return new Scope(outer, parent, outerMethods);
    }

    public static void EmitStorage(string typeName, CSharpWriter writer)
    {
        if(layouts is not { Count: > 0 } || self is null)
        {
            return;
        }

        Used = true;
        for(var i = 0; i < layouts.Count; i++)
        {
            var layout = layouts[i].Layout;
            var bytes = BigInteger.Max(1, (layout.Bits + 7) / 8);
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.InteropServices.StructLayout")}({TypeNames.Of("System.Runtime.InteropServices.LayoutKind")}.Sequential, Size = {bytes}, Pack = 1)]");
            writer.WriteLine($"private struct ǀPackedBuffer{i} {{ public byte First; }}");
            writer.WriteLine($"private {(self.IsReadonly ? "readonly " : "")}ǀPackedBuffer{i} ǀPackedBits{i};");
            for(var j = 0; j < layout.Parts.Count; j++)
            {
                var part = layout.Parts[j];
                var descriptor = $"ǀPackedShape{i}_{j}";
                writer.WriteLine($"private static readonly {Runtime}.Shape {descriptor} = {Shape(part.Shape)};");
                EmitFlattened([part.Name], part.Offset, part.Shape, descriptor, i, bytes, writer);
                if(self.IsRef)
                {
                    writer.WriteLine($"internal ref byte {RegionName(part.Name)} => ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in ǀPackedBits{i}.First);");
                    writer.WriteLine($"internal static readonly {Runtime}.Slot {SlotName(part.Name)} = new {Runtime}.Slot(new string[0], {descriptor}, {part.Offset}, {bytes});");
                }
            }
        }

        if(!self.PackedRegions.Exists(region => region.WholeType))
        {
            return;
        }

        var wholeLayout = layouts[0].Layout;
        var shape = new PackedShape(wholeLayout.Type, wholeLayout.Bits, "struct", Parts: wholeLayout.Parts);
        writer.WriteLine($"private static readonly {Runtime}.Shape ǀPackedShape = {Shape(shape)};");
        writer.WriteLine($"public readonly ulong ǀPackedNumber() => {Runtime}.Number(this, ǀPackedShape);");
        writer.WriteLine($"public static {typeName}? ǀPackedFrom(ulong number) => {Runtime}.From<{typeName}>(number, ǀPackedShape);");
        if(!HasSameTypeOperator(self, OperatorKind.EqualEqual))
        {
            writer.WriteLine($"public static bool operator ==({typeName} left, {typeName} right) => {Runtime}.Equal(left, right, ǀPackedShape);");
        }

        if(!HasSameTypeOperator(self, OperatorKind.NotEqual))
        {
            writer.WriteLine($"public static bool operator !=({typeName} left, {typeName} right) => !(left == right);");
        }

        if(!HasObjectEquals(self, methods))
        {
            writer.WriteLine($"public override readonly bool Equals(object? other) => other is {typeName} same && this == same;");
        }

        if(!(methods ?? self.MethodsList).Any(method => method.Name == "GetHashCode" && method.ParametersList.Count == 0))
        {
            var hash = HasSameTypeOperator(self, OperatorKind.EqualEqual) ? "0" : $"{Runtime}.Hash(this, ǀPackedShape)";
            writer.WriteLine($"public override readonly int GetHashCode() => {hash};");
        }
    }

    internal static bool HasObjectEquals(StructType owner, IEnumerable<Method>? emitted = null)
    {
        return (emitted ?? owner.MethodsList).Any(method => ObjectEqualsSignature(method) && !method.Modifiers.IsStatic
            && PackedStorage.Unwrap(method.ReturnType).FullyQualifiedName is "Standard.Boolean" or "System.Boolean");
    }

    internal static IEnumerable<Method> EqualityCollisions(StructType owner)
    {
        if(!PackedStorage.IsPacked(owner))
        {
            yield break;
        }

        var flattened = new StructFlattener(new DiagnosticBag()).Flatten(owner);
        foreach(var method in flattened.Methods)
        {
            using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForPath(null, flattened.MethodPaths.GetValueOrDefault(method), null));
            if(ObjectEqualsSignature(method) && !HasObjectEquals(owner, [method]))
            {
                yield return method;
            }
        }
    }

    private static bool ObjectEqualsSignature(Method method)
    {
        return method.Name == "Equals" && method.TypeParametersList.Count == 0
            && method.ParametersList is [var parameter] && !parameter.Modifier.IsRef && IsObjectParameter(parameter.Type);
    }

    private static bool IsObjectParameter(IMistType type)
    {
        type = PackedStorage.Unwrap(TypeNameEmitter.Closed(type));
        return type is UnknownType || type.FullyQualifiedName == "System.Object"
            || (type is UnionType union && union.Constituents.Count == 2
                && union.Constituents.Any(OptionalUnion.IsVoid) && union.Constituents.Any(IsObjectParameter));
    }

    internal static bool HasSameTypeOperator(StructType owner, OperatorKind kind)
    {
        var closed = TypeNameEmitter.Closed(owner);
        return owner.OperatorsList.Exists(op => op.Kind == kind && op.ParametersList.Count == 2
            && op.ParametersList.All(parameter => TypeIdentity.Same(TypeNameEmitter.Closed(parameter.Type), closed)));
    }

    public static bool EmitMember(object member, MemberModifiers modifiers, IMistType type, CSharpWriter writer, string? storageName = null)
    {
        if(layouts is null)
        {
            return false;
        }

        for(var i = 0; i < layouts.Count; i++)
        {
            var layout = layouts[i].Layout;
            var index = layout.Parts.ToList().FindIndex(part => ReferenceEquals(part.Member, member));
            if(index < 0)
            {
                continue;
            }

            var part = layout.Parts[index];
            var bytes = BigInteger.Max(1, (layout.Bits + 7) / 8);
            var property = storageName is null ? member as Property : null;
            var access = property is null ? default : AccessorAccess.Of(property, self: self);
            var prefix = MemberModifierEmitter.Emit(modifiers, emitReadonly: false, access: property is null ? null : access.Member);
            var typeName = TypeNameEmitter.Emit(type);
            var name = storageName ?? part.Name;
            writer.WriteLine($"{prefix}{typeName} {IdentifierSpelling.Of(name)}");
            using(writer.Block())
            {
                writer.WriteLine($"{(property is null ? "" : access.Getter)}{(self!.IsReadonly ? "" : "readonly ")}get => {Runtime}.Read<{typeName}>(in ǀPackedBits{i}.First, {bytes}, {part.Offset}, ǀPackedShape{i}_{index});");
                writer.WriteLine($"{(property is null ? "" : access.Setter)}set => {Runtime}.Write(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in ǀPackedBits{i}.First), {bytes}, {part.Offset}, ǀPackedShape{i}_{index}, value);");
            }

            return true;
        }

        return false;
    }

    public static string PathName(IEnumerable<string> path)
    {
        return "ǀPacked" + string.Concat(path.Select(name => $"_{name.Length}_{Encode(name)}"));
    }

    public static string RegionName(string component)
    {
        return PathName([component]).Replace("ǀPacked", "ǀPackedRegion", StringComparison.Ordinal);
    }

    public static string SlotName(string component)
    {
        return PathName([component]).Replace("ǀPacked", "ǀPackedSlot", StringComparison.Ordinal);
    }

    private static string Encode(string name)
    {
        return name.All(character => char.IsLetterOrDigit(character) || character == '_') ? name
            : string.Concat(name.Select(character => ((int)character).ToString("X4", CultureInfo.InvariantCulture)));
    }

    internal static bool Flattens(IMistType type)
    {
        return Declarations.IsAtLeast(Declarations.Effective(type), Accessibility.Internal);
    }

    private static void EmitFlattened(IReadOnlyList<string> path, BigInteger offset, PackedShape shape, string descriptor,
        int region, BigInteger bytes, CSharpWriter writer)
    {
        for(var index = 0; index < (shape.Parts?.Count ?? 0); index++)
        {
            var child = shape.Parts![index];
            if(!Flattens(child.Shape.Type))
            {
                continue;
            }

            var names = path.Append(child.Name).ToArray();
            var start = offset + child.Offset;
            var childDescriptor = $"{descriptor}.Parts[{index}].Shape";
            var typeName = TypeNameEmitter.Emit(child.Shape.Type);
            writer.WriteLine($"internal {typeName} {PathName(names)}");
            using(writer.Block())
            {
                writer.WriteLine($"{(self!.IsReadonly ? "" : "readonly ")}get => {Runtime}.Read<{typeName}>(in ǀPackedBits{region}.First, {bytes}, {start}, {childDescriptor});");
                writer.WriteLine($"set => {Runtime}.Write(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in ǀPackedBits{region}.First), {bytes}, {start}, {childDescriptor}, value);");
            }

            if(child.Member is not Property)
            {
                EmitFlattened(names, start, child.Shape, childDescriptor, region, bytes, writer);
            }
        }
    }

    internal static string Quote(string text)
    {
        return "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    public static string Shape(PackedShape shape)
    {
        var parts = string.Join(", ", (shape.Parts ?? []).Select(part => $"new {Runtime}.Part({Quote(part.Member is Property property ? BackingStorage.Slot(property) : part.Name)}, {part.Offset}, {Shape(part.Shape)})"));
        var variants = string.Join(", ", (shape.Variants ?? []).Select(variant => $"new {Runtime}.Variant({Quote(variant.Name)}, {Quote(variant.Number.ToString(CultureInfo.InvariantCulture))})"));
        var ranges = string.Join(", ", (shape.Ranges ?? []).Select(range => $"new {Runtime}.Range({Quote(range.Low.ToString(CultureInfo.InvariantCulture))}, {Quote(range.High.ToString(CultureInfo.InvariantCulture))})"));
        var mask = shape.Kind == "enum" ? (BigInteger.One << (int)shape.Bits) - 1 : BigInteger.Zero;
        var type = TypeNameEmitter.Emit(shape.Type);
        var predicate = BodyEmitter.PackedPredicate(shape.Type, $"(({type})packedValue)");
        var test = predicate is null ? "" : $", packedValue => {predicate}, typeof({type})";
        return $"new {Runtime}.Shape({Quote(shape.Kind)}, {shape.Bits}, {(shape.Signed ? "true" : "false")}, {Quote((shape.Default & mask).ToString(CultureInfo.InvariantCulture))}, new {Runtime}.Part[] {{ {parts} }}, new {Runtime}.Variant[] {{ {variants} }}, new {Runtime}.Range[] {{ {ranges} }}{test})";
    }

    private sealed class Scope(List<(PackedRegion Region, PackedLayout Layout)>? outer, StructType? parent, IReadOnlyList<Method>? outerMethods) : IDisposable
    {
        public void Dispose()
        {
            layouts = outer;
            self = parent;
            methods = outerMethods;
        }
    }
}