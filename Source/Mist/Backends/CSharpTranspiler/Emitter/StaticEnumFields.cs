using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class StaticEnumFields
{
    private const string Helper = "ǀEnumStorage";

    public static bool Needs(IMistType type)
    {
        return Definition(type) is { } definition && !Defaultability.StatesAZero(definition) && Holds(definition, []) && !Stampability.IsStampable(type);
    }

    public static string? Initializer(IMistType type)
    {
        return Needs(type) ? Value(type) : null;
    }

    public static string? Held(IMistType type)
    {
        return Holds(type, []) ? Value(type) : null;
    }

    private static StructType? Definition(IMistType type)
    {
        return ((type as ConstructedType)?.Definition ?? type) is StructType { IsSupplied: false, ClrMetadataName: null, IsRef: false } definition
            && !PackedStorage.IsPacked(definition) ? definition : null;
    }

    private static bool Holds(IMistType type, HashSet<StructType> seen)
    {
        return type is ITupleType tuple ? tuple.ElementTypes.Any(element => Holds(element, seen))
            : Definition(type) is { } definition ? seen.Add(definition) && Slots(definition).Any(slot => Holds(slot.Type, seen))
            : EnumClosings.Declared(type) is { Assembly.HasMistSource: true } declared
                && declared.MembersList.Exists(member => member.IsDefault) && !DeclaredZero.Holds(type);
    }

    private static IEnumerable<(DefaultAssignment Assignment, IMistType Type)> Slots(StructType definition)
    {
        return DefaultSynthesis.FlattenedAssignments(definition).Where(assignment => PackedStorage.Region(assignment.Storage.Member) is null)
            .Select(assignment => (assignment, TypeSubstitution.ForPath(receiver: null, assignment.Path, interner: null).Apply(assignment.Storage.Type, interner: null)));
    }

    private static string Value(IMistType type)
    {
        if(!Holds(type, []))
        {
            return $"default({TypeNameEmitter.Emit(type)})";
        }

        if(type is ITupleType tuple)
        {
            var parts = TypeNameEmitter.Expand(tuple.ElementTypes).Select(Value).ToArray();
            return parts.Length < 2 ? $"new {TypeNameEmitter.Emit(type)}({string.Join(", ", parts)})" : $"({string.Join(", ", parts)})";
        }

        return Definition(type) is null ? DefaultSynthesis.Expression(type)! : $"{TypeNameEmitter.Emit(type)}.{Helper}.ǀCreate()";
    }

    private static string Value(StructType definition, DefaultAssignment assignment, IMistType type)
    {
        return Defaultability.StatesAZero(definition) && assignment.Value is MemberAccessExpression { Member: EnumMemberResult { Member: var chosen } }
            && EnumClosings.Declared(type) is { } declared && NativeEnum.Holds(declared)
            ? $"{TypeNameEmitter.EmitNamed(type)}.{IdentifierSpelling.Of(chosen.Name)}" : Value(type);
    }

    // A factory on the struct itself runs its static constructor. A nested type can write private fields without triggering it.
    public static void Emit(StructType type, CSharpWriter writer)
    {
        if(!Holds(type, []))
        {
            return;
        }

        writer.WriteBlankLine();
        writer.WriteLine($"internal static class {Helper}");
        using(writer.Block())
        {
            var self = TypeEmitter.EmitOwnName(type);
            var slots = Slots(type).Where(slot => Holds(slot.Type, [])).ToList();
            writer.WriteLine($"internal static {self} ǀCreate()");
            using(writer.Block())
            {
                writer.WriteLine($"var ǀvalue = default({self});");
                foreach(var (assignment, held) in slots)
                {
                    var target = assignment.Storage.Property is { } property ? $"{Accessor(property)}(ref ǀvalue)" : $"ǀvalue.{IdentifierSpelling.Of(assignment.Storage.Name)}";
                    if(assignment.Storage.Field is { } field && FieldEmitter.IsReadonly(field, type.IsReadonly))
                    {
                        target = $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {target})";
                    }

                    writer.WriteLine($"{target} = {Value(type, assignment, held)};");
                }

                writer.WriteLine("return ǀvalue;");
            }

            foreach(var (assignment, held) in slots)
            {
                if(assignment.Storage.Property is { } property)
                {
                    writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}({TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}.Field, Name = \"{BackingStorage.MetadataName(property)}\")]");
                    writer.WriteLine($"private static extern ref {TypeNameEmitter.Emit(held)} {Accessor(property)}(ref {self} target);");
                }
            }
        }
    }

    private static string Accessor(Property property)
    {
        return $"ǀOf{BackingStorage.MemberName(property)}";
    }
}