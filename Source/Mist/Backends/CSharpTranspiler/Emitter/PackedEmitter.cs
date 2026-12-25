using System.Globalization;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

    [ThreadStatic]
    private static Dictionary<string, string>? codecs;

    public static bool OffersEquatable => self is not null && PackedStorage.IsPacked(self) && !HasObjectEquals(self, methods)
        && !AbstractInheritance.Reached(SlotLift.Reached(self), interner: null).Any(each => each.Definition.FullyQualifiedName.StartsWith("System.IEquatable<", StringComparison.Ordinal));

    public static string Access => TypeNames.Of("Mist.Backends.CSharpTranspiler.Runtime.PackedAccess");

    public static IDisposable Enter(MemberType owner, FlattenedStruct? flattened)
    {
        var outer = layouts;
        var parent = self;
        var outerMethods = methods;
        var outerCodecs = codecs;
        codecs = [];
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

        return new Scope(outer, parent, outerMethods, outerCodecs);
    }

    public static void EmitStorage(string typeName, CSharpWriter writer)
    {
        if(layouts is not { Count: > 0 } || self is null)
        {
            return;
        }

        Used = true;
        var values = new PackedCodecEmitter(writer);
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
                codecs![descriptor] = values.Emit(part.Shape);
                EmitSlot(typeName, [part.Name], part.Offset, part.Shape, codecs[descriptor], i, writer);
                EmitFlattened(typeName, [part.Name], part.Offset, part.Shape, descriptor, i, bytes, values, writer);
                if(self.IsRef)
                {
                    writer.WriteLine($"internal ref byte {RegionName(part.Name)} => ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in ǀPackedBits{i}.First);");
                }
            }
        }

        if(!self.PackedRegions.Exists(region => region.WholeType))
        {
            return;
        }

        var wholeLayout = layouts[0].Layout;
        var shape = new PackedShape(wholeLayout.Type, wholeLayout.Bits, "struct", Parts: wholeLayout.Parts);
        var codec = values.Emit(shape, own: true);
        if(shape.Bits <= 64)
        {
            writer.WriteLine($"public readonly ulong ǀPackedNumber() => {codec}Number(this);");
            writer.WriteLine($"public static {typeName}? ǀPackedFrom(ulong number)");
            using(writer.Block())
            {
                var overflow = shape.Bits < 64 ? $"number >> {shape.Bits} != 0 || " : "";
                writer.WriteLine($"if({overflow}!{codec}Valid(number, 0)) return null;");
                writer.WriteLine($"{TypeNames.Of("System.Span")}<byte> bytes = stackalloc byte[8];");
                writer.WriteLine($"{PackedScalarEmitter.Bits}.Write(ref bytes[0], 0, 64, number);");
                writer.WriteLine($"return {codec}Read(in bytes[0], 0, true);");
            }
        }

        if(!HasSameTypeOperator(self, OperatorKind.EqualEqual))
        {
            writer.WriteLine($"public static bool operator ==({typeName} left, {typeName} right) => {codec}Equal(left, right);");
        }

        if(!HasSameTypeOperator(self, OperatorKind.NotEqual))
        {
            var unequal = PackedEquality.Expression(wholeLayout.Type, OperatorKind.NotEqual) ?? "!(left == right)";
            writer.WriteLine($"public static bool operator !=({typeName} left, {typeName} right) => {unequal};");
        }

        if(!HasObjectEquals(self, methods))
        {
            writer.WriteLine($"public override readonly bool Equals(object? other) => other is {typeName} same && this == same;");
        }

        if(OffersEquatable)
        {
            writer.WriteLine($"readonly bool {TypeNames.Of("System.IEquatable")}<{typeName}>.Equals({typeName} other) => this == other;");
            if(!(methods ?? self.MethodsList).Any(method => TypedEqualsSignature(method, self)))
            {
                writer.WriteLine($"public readonly bool Equals({typeName} other) => this == other;");
            }
        }

        if(!(methods ?? self.MethodsList).Any(method => method.Name == "GetHashCode" && method.ParametersList.Count == 0))
        {
            var hash = HasSameTypeOperator(self, OperatorKind.EqualEqual) ? "0" : $"{codec}Hash(this)";
            writer.WriteLine($"public override readonly int GetHashCode() => {hash};");
        }
    }

    private static bool TypedEqualsSignature(Method method, StructType owner)
    {
        return method.Name == "Equals" && method.TypeParametersList.Count == 0 && method.ParametersList is [var parameter]
            && !parameter.Modifier.IsRef && TypeIdentity.Same(TypeNameEmitter.Closed(parameter.Type), TypeNameEmitter.Closed(owner));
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

    internal static bool HasSameTypeOperator(StructType owner, OperatorKind kind, bool includeMethods = false)
    {
        var closed = TypeNameEmitter.Closed(UnionSpecialization.Place(owner));
        if(closed is not ConstructedType && owner.TypeParametersList.Count > 0)
        {
            closed = new ConstructedType(owner, owner.TypeParametersList.Select(TypeNameEmitter.Closed).ToArray());
        }

        return owner.OperatorsList.Exists(op => op.Kind == kind && (includeMethods || !OperatorMethods.Applies(op)) && op.ParametersList.Count == 2
            && op.ParametersList.All(parameter => TypeIdentity.Same(TypeNameEmitter.Closed(parameter.Type), closed)));
    }

    public static bool Stores(object member)
    {
        return layouts?.Exists(entry => entry.Layout.Parts.Any(part => ReferenceEquals(part.Member, member))) == true;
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
                EmitAccessors(part.Shape, part.Offset, i, $"ǀPackedShape{i}_{index}", writer,
                    property is null ? "" : access.Getter, property is null ? "" : access.Setter);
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

    private static string Encode(string name)
    {
        return name.All(character => char.IsLetterOrDigit(character) || character == '_') ? name
            : string.Concat(name.Select(character => ((int)character).ToString("X4", CultureInfo.InvariantCulture)));
    }

    internal static bool Flattens(IMistType type)
    {
        return Declarations.IsAtLeast(Declarations.Effective(type), Accessibility.Internal);
    }

    internal static bool CanName(IMistType type, StructType owner)
    {
        type = PackedStorage.Unwrap(type);
        if(type is DeclaredType declared)
        {
            return declared.DeclaringType is null
                || ((UnionSpecialization.GrantsAssemblyAccess(declared)
                    || MemberAccess.Admits(owner, owner.Assembly, Declarations.ModifiersOf(declared)?.Accessibility ?? Accessibility.Public, declared.DeclaringType))
                    && CanName(declared.DeclaringType, owner));
        }

        return Declarations.Parts(type).All(part => CanName(part, owner))
            && (type is not ConstructedType { Enclosing: { } enclosing } || CanName(enclosing, owner));
    }

    private static void EmitFlattened(string owner, IReadOnlyList<string> path, BigInteger offset, PackedShape shape, string descriptor,
        int region, BigInteger bytes, PackedCodecEmitter values, CSharpWriter writer)
    {
        for(var index = 0; index < (shape.Parts?.Count ?? 0); index++)
        {
            var child = shape.Parts![index];
            var names = path.Append(child.Name).ToArray();
            var start = offset + child.Offset;
            var childDescriptor = $"{descriptor}.Parts[{index}].Shape";
            var inPlace = child.Member is not Property property || SpreadMember.IsSpread(property.Type);
            if(!CanName(child.Shape.Type, self!))
            {
                if(inPlace)
                {
                    EmitFlattened(owner, names, start, child.Shape, childDescriptor, region, bytes, values, writer);
                }

                continue;
            }

            codecs![childDescriptor] = values.Emit(child.Shape);
            EmitSlot(owner, names, start, child.Shape, codecs[childDescriptor], region, writer);
            var typeName = TypeNameEmitter.Emit(child.Shape.Type);
            writer.WriteLine($"{(Flattens(child.Shape.Type) ? "internal" : "private")} {typeName} {PathName(names)}");
            using(writer.Block())
            {
                EmitAccessors(child.Shape, start, region, childDescriptor, writer);
            }

            if(inPlace)
            {
                EmitFlattened(owner, names, start, child.Shape, childDescriptor, region, bytes, values, writer);
            }
        }
    }

    public static string AccessSlotName(IEnumerable<string> path)
    {
        return PathName(path).Replace("ǀPacked", "ǀPackedAccess", StringComparison.Ordinal);
    }

    private static void EmitSlot(string owner, IEnumerable<string> path, BigInteger offset, PackedShape shape, string codec,
        int region, CSharpWriter writer)
    {
        var place = self!.IsRef ? "byte" : owner;
        var first = self.IsRef ? "value" : $"value.ǀPackedBits{region}.First";
        var type = TypeNameEmitter.Emit(shape.Type);
        var access = Flattens(shape.Type) ? "internal" : "private";
        var name = AccessSlotName(path);
        writer.WriteLine($"{access} static readonly {Access}.Slot<{place}, {type}> {name} = new {Access}.Slot<{place}, {type}>(");
        writer.WriteLine($"static (ref {place} value) => {codec}Read(in {first}, {offset}),");
        writer.WriteLine($"static (ref {place} value, {type} part) => {codec}Write(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {first}), {offset}, part));");
        if(access == "private")
        {
            writer.WriteLine($"internal static {Access}.Slot<{place}, T> {name}Of<T>() => ({Access}.Slot<{place}, T>)(object){name};");
        }
    }

    private static void EmitAccessors(PackedShape shape, BigInteger offset, int region, string descriptor,
        CSharpWriter writer, string getter = "", string setter = "")
    {
        var first = $"ǀPackedBits{region}.First";
        var readOnly = self!.IsReadonly ? "" : "readonly ";
        if(shape.Kind is "struct" or "decimal" or "wideflags")
        {
            var codec = codecs![descriptor];
            writer.WriteLine($"{getter}{readOnly}get => {codec}Read(in {first}, {offset});");
            writer.WriteLine($"{setter}set => {codec}Write(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {first}), {offset}, value);");
            return;
        }

        writer.WriteLine($"{getter}{readOnly}get => {PackedScalarEmitter.Read(shape, first, offset.ToString(CultureInfo.InvariantCulture), offset)};");
        writer.WriteLine($"{setter}set");
        using(writer.Block())
        {
            PackedScalarEmitter.Write(shape, first, offset.ToString(CultureInfo.InvariantCulture), "value", writer, offset);
        }
    }

    internal static string Quote(string text)
    {
        return "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private sealed class Scope(List<(PackedRegion Region, PackedLayout Layout)>? outer, StructType? parent, IReadOnlyList<Method>? outerMethods, Dictionary<string, string>? outerCodecs) : IDisposable
    {
        public void Dispose()
        {
            layouts = outer;
            self = parent;
            methods = outerMethods;
            codecs = outerCodecs;
        }
    }
}