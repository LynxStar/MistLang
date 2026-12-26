using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The body of a conversion between a newtype's clone and its copyable source. The two are unrelated C#
/// types that each keep their state private, so storage is reached through UnsafeAccessor fields or packed
/// accessors rather than by name -- no reflection, and nothing the program's own code may touch is widened.
/// A class is allocated uninitialized, every field being written afterwards; a constructor would run the source's code a second
/// time. A source emitted per instantiation (<see cref="UnionSpecialization"/>) is reached as the closed type
/// it is in C#, not through a holder over parameters it does not declare, and so is one nested in such a type.
/// </summary>
internal static class CloneCopyEmitter
{
    public static void EmitBody(CastOperator conversion, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var from = conversion.SourceParameter.Type;
        var to = conversion.TargetType;
        var target = TypeNameEmitter.Emit(to);

        if(Definition(to) is not StructType)
        {
            writer.WriteLine($"if({IdentifierSpelling.Of(conversion.SourceParameter.Name)} is null)");

            using(writer.Block())
            {
                writer.WriteLine("return null;");
            }

            writer.WriteBlankLine();
        }

        writer.WriteLine(Definition(to) is StructType
            ? $"var copy = default({target});"
            : $"var copy = ({target}){TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.GetUninitializedObject(typeof({target}));");

        var clone = (ConcreteType)conversion.DeclaringType!;

        foreach(var (write, read) in Slots(to, diagnostics).Zip(Slots(from, diagnostics)))
        {
            var value = Call(clone, read, IdentifierSpelling.Of(conversion.SourceParameter.Name));
            writer.WriteLine(write.Packed
                ? $"{Call(clone, write, "copy", value)};"
                : $"{Call(clone, write, "copy")} = {value};");
        }

        writer.WriteLine("return copy;");
    }

    public static void EmitAccessors(ConcreteType clone, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slots = Slots(Itself(clone), diagnostics)
            .Concat(Slots(clone.CloneSourceType!, diagnostics))
            .DistinctBy(slot => (slot.Definition, Stem(clone, slot), slot.Storage));

        var owners = slots.GroupBy(slot => slot.Definition).ToList();

        foreach(var line in owners.Where(owner => IsFlat(clone, owner.First())).SelectMany(owner => Declarations(clone, owner, "private", slot => AccessorName(clone, slot))))
        {
            writer.WriteLine(line);
        }

        foreach(var owner in owners.Where(owner => !IsFlat(clone, owner.First())))
        {
            var members = Declarations(clone, owner, "public", slot => $"__{Sanitized(slot.Storage)}");

            var target = Target(clone, owner.First());

            new AccessorHolder(Holder(clone, owner.First()), AccessorTarget.Parameters(owner.Key, target, Widths(clone, owner.First())), members, target, Widths(clone, owner.First())).Place(clone, writer);
        }
    }

    private static List<string> Declarations(ConcreteType clone, IEnumerable<Slot> slots, string accessibility, Func<Slot, string> name)
    {
        var lines = new List<string>();

        foreach(var slot in slots)
        {
            using var closing = (Instance(slot) ?? Target(clone, slot)) is { } instance
                ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(instance))
                : null;
            using var specialized = AccessorTarget.Enter(Widths(clone, slot));
            var owner = TypeNameEmitter.Emit(Target(clone, slot) ?? Itself(slot.Definition));
            var receiver = slot.Definition is StructType ? $"ref {owner}" : owner;

            var attribute = TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor");
            var kind = TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind");
            var type = TypeNameEmitter.Emit(slot.Type);
            if(slot.Packed)
            {
                lines.Add($"[{attribute}({kind}.Method, Name = {PackedEmitter.Quote("get_" + slot.Storage)})]");
                lines.Add($"{accessibility} static extern {type} {name(slot)}_Get({receiver} target);");
                lines.Add($"[{attribute}({kind}.Method, Name = {PackedEmitter.Quote("set_" + slot.Storage)})]");
                lines.Add($"{accessibility} static extern void {name(slot)}_Set({receiver} target, {type} value);");
            }
            else
            {
                lines.Add($"[{attribute}({kind}.Field, Name = {PackedEmitter.Quote(slot.Storage)})]");
                lines.Add($"{accessibility} static extern ref {type} {name(slot)}({receiver} target);");
            }
        }

        return lines;
    }

    private static string Call(ConcreteType clone, Slot slot, string variable, string? value = null)
    {
        var accessor = IsFlat(clone, slot)
            ? AccessorName(clone, slot)
            : $"{Holder(clone, slot)}<{string.Join(", ", AccessorTarget.Arguments(slot.Definition, slot.Owner as ConstructedType, Target(clone, slot)))}>.__{Sanitized(slot.Storage)}";

        if(slot.Packed)
        {
            accessor += value is null ? "_Get" : "_Set";
        }

        var argument = slot.Definition is StructType ? $"ref {variable}" : variable;
        return $"{accessor}({argument}{(value is null ? "" : $", {value}")})";
    }

    private static string AccessorName(ConcreteType clone, Slot slot)
    {
        var stem = Stem(clone, slot);
        return DistinctNames.Of($"__{stem}_{Sanitized(slot.Storage)}", $"{stem}.{slot.Storage}");
    }

    private static string Stem(ConcreteType clone, Slot slot)
    {
        return AccessorHolder.Flat(Instance(slot) ?? Target(clone, slot) ?? (IMistType)slot.Definition);
    }

    private static bool IsFlat(ConcreteType clone, Slot slot)
    {
        return ReferenceEquals(slot.Definition, clone) || UnionSpecialization.Specializes(slot.Definition)
            || AccessorTarget.Parameters(slot.Definition, Target(clone, slot), Widths(clone, slot)).Count == 0;
    }

    private static IReadOnlyList<(MemberType Type, IReadOnlyList<int> Widths)> Widths(ConcreteType clone, Slot slot)
    {
        return ReferenceEquals(slot.Definition, clone) || Instance(slot) is not null ? [] : AccessorTarget.Widths(slot.Definition, slot.Owner);
    }

    private static ConstructedType? Target(ConcreteType clone, Slot slot)
    {
        return ReferenceEquals(slot.Definition, clone) ? null : AccessorTarget.WithinSpecialized(slot.Definition, slot.Owner);
    }

    private static ConstructedType? Instance(Slot slot)
    {
        return slot.Owner is ConstructedType construction && UnionSpecialization.NameOf(construction) is not null
            ? construction
            : null
            ;
    }

    private static string Holder(ConcreteType clone, Slot slot)
    {
        return AccessorHolder.NameFor(clone, $"__{AccessorHolder.Flat(Target(clone, slot) ?? (IMistType)slot.Definition)}_Access{AccessorTarget.Suffix(Widths(clone, slot))}");
    }

    private static string Sanitized(string storage)
    {
        return storage.Replace("<", "", StringComparison.Ordinal).Replace(">k__", "_", StringComparison.Ordinal);
    }

    private static IEnumerable<Slot> Slots(IMistType type, DiagnosticBag diagnostics)
    {
        type = TypeNameEmitter.Closed(type);

        if(Definition(type) is StructType structType)
        {
            var flattened = new StructFlattener(diagnostics).Flatten(structType);

            return flattened.Fields.Where(field => !field.Field.Modifiers.IsStatic)
                .Select(field => new Slot(structType, type, field.Name, field.Type, PackedStorage.IsPacked(type) || PackedStorage.Region(field.Field) is not null))
                .Concat(AutoProperties(structType, type, flattened.Properties));
        }

        var chain = new List<(ConcreteType Definition, IMistType Owner)>();

        for(var current = (IMistType?)type; current is not null && Definition(current) is ConcreteType { DeclarationNode: not null } owner; current = BaseOf(current, owner))
        {
            chain.Insert(0, (owner, current));
        }

        return chain.SelectMany(link => link.Definition.FieldsList.Where(field => !field.Modifiers.IsStatic)
            .Select(field => new Slot(link.Definition, link.Owner, field.Name, field.Type, false))
            .Concat(AutoProperties(link.Definition, link.Owner, link.Definition.PropertiesList)));
    }

    private static IMistType? BaseOf(IMistType type, ConcreteType definition)
    {
        return type is ConstructedType constructed && definition.BaseType is { } baseType
            ? TypeSubstitution.ForReceiver(constructed).Apply(baseType, interner: null)
            : definition.BaseType;
    }

    private static IMistType Itself(ConcreteType definition)
    {
        return definition.TypeParametersList.Count == 0 ? definition : new ConstructedType(definition, definition.TypeParametersList);
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static IEnumerable<Slot> AutoProperties(ConcreteType definition, IMistType owner, IEnumerable<Property> properties)
    {
        return properties
            .Where(property => !property.Modifiers.IsStatic
                && AccessorEmitter.IsBodiless(property.Getter)
                && AccessorEmitter.IsBodiless(property.Setter))
            .Select(property => new Slot(definition, owner, IsPacked(property, owner) ? BackingStorage.Slot(property) : BackingStorage.MetadataName(property), property.Type, IsPacked(property, owner)));
    }

    private static bool IsPacked(Property property, IMistType owner)
    {
        return PackedStorage.IsPacked(owner) || (property.DeclaringType is { } declared && PackedStorage.IsPacked(declared))
            || PackedStorage.Region(property) is not null;
    }

    private sealed record Slot(ConcreteType Definition, IMistType Owner, string Storage, IMistType Type, bool Packed);
}