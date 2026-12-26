using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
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
        return Definition(type) is { } definition && !Defaultability.StatesAZero(definition) && Holds(type) && !Stampability.IsStampable(type);
    }

    public static string? Initializer(IMistType type)
    {
        return Needs(type) ? Value(type) : null;
    }

    public static string? Held(IMistType type)
    {
        return Holds(type) ? Value(type) : null;
    }

    private static StructType? Definition(IMistType type)
    {
        return ((type as ConstructedType)?.Definition ?? type) is StructType { IsSupplied: false, ClrMetadataName: null, IsRef: false } definition
            && !PackedStorage.IsPacked(definition) ? definition : null;
    }

    private static bool Holds(IMistType type, IReadOnlyDictionary<TypeParameter, string>? supplied = null)
    {
        return Leaves(type).Any(leaf => Parameter(leaf) is { } parameter
            ? supplied?.ContainsKey(parameter) == true
            : EnumClosings.Declared(leaf) is { Assembly.HasMistSource: true } declared
                && declared.MembersList.Exists(member => member.IsDefault) && !DeclaredZero.Holds(leaf));
    }

    private static IEnumerable<IMistType> Leaves(IMistType type)
    {
        var seen = new HashSet<IMistType>(Defaultability.ClosingComparer);
        var visiting = new StorageRecursion();
        return walk(type);

        IEnumerable<IMistType> walk(IMistType held)
        {
            if(held is ITupleType tuple)
            {
                foreach(var element in tuple.ElementTypes.SelectMany(walk))
                {
                    yield return element;
                }

                yield break;
            }

            if(Definition(held) is not { } definition)
            {
                yield return held;
                yield break;
            }

            if(seen.Contains(held) || !visiting.Enter(definition, held))
            {
                yield break;
            }

            _ = seen.Add(held);
            try
            {
                foreach(var leaf in Slots(definition, held as ConstructedType).SelectMany(slot => walk(slot.Type)))
                {
                    yield return leaf;
                }
            }
            finally
            {
                visiting.Exit();
            }
        }
    }

    private static IEnumerable<(DefaultAssignment Assignment, IMistType Type)> Slots(StructType definition, ConstructedType? receiver = null)
    {
        return DefaultSynthesis.FlattenedAssignments(definition).Where(assignment => PackedStorage.Region(assignment.Storage.Member) is null && !Computes(definition, assignment))
            .Select(assignment => (assignment, TypeSubstitution.ForPath(receiver, assignment.Path, interner: null).Apply(assignment.Storage.Type, interner: null)));
    }

    private static TypeParameter? Parameter(IMistType type)
    {
        return type is SettledParameter settled ? settled.Written : type as TypeParameter;
    }

    private static IEnumerable<TypeParameter> Parameters(StructType type)
    {
        return type.TypeParametersList.Count == 0 && type.DeclaringType is null
            ? [] : Leaves(type).Select(Parameter).OfType<TypeParameter>().Distinct();
    }

    private static string Value(IMistType type, IReadOnlyDictionary<TypeParameter, string>? supplied = null)
    {
        if(Parameter(type) is { } parameter && supplied?.TryGetValue(parameter, out var value) == true)
        {
            return value;
        }

        if(!Holds(type, supplied))
        {
            return $"default({TypeNameEmitter.Emit(type)})";
        }

        if(type is ITupleType tuple)
        {
            var parts = TypeNameEmitter.Expand(tuple.ElementTypes).Select(element => Value(element, supplied)).ToArray();
            return parts.Length < 2 ? $"new {TypeNameEmitter.Emit(type)}({string.Join(", ", parts)})" : $"({string.Join(", ", parts)})";
        }

        if(Definition(type) is not { } definition)
        {
            return DefaultSynthesis.Expression(type)!;
        }

        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        var arguments = Parameters(definition).Select(parameter => Value(closing.Apply(parameter, interner: null), supplied));
        return $"{TypeNameEmitter.Emit(type)}.{Helper}.ǀCreate({string.Join(", ", arguments)})";
    }

    private static string Value(
        StructType definition, DefaultAssignment assignment, IMistType type, IReadOnlyDictionary<TypeParameter, string> supplied)
    {
        return Chosen(definition, assignment) is { } chosen ? $"{TypeNameEmitter.EmitNamed(type)}.{IdentifierSpelling.Of(chosen.Name)}" : Value(type, supplied);
    }

    private static bool States(StructType definition, DefaultAssignment assignment)
    {
        var declaring = assignment.Storage.Field?.DeclaringType ?? assignment.Storage.Property?.DeclaringType;
        return (assignment.Value is not null || assignment.Binding is not null) && Defaultability.StatesAZero(declaring as ConcreteType ?? definition);
    }

    private static EnumMember? Chosen(StructType definition, DefaultAssignment assignment)
    {
        return States(definition, assignment) && assignment.Value is MemberAccessExpression { Member: EnumMemberResult { Member: var chosen } }
            && EnumClosings.Declared(assignment.Storage.Type) is { } declared && NativeEnum.Holds(declared) ? chosen : null;
    }

    private static bool Computes(StructType definition, DefaultAssignment assignment)
    {
        return States(definition, assignment) && Chosen(definition, assignment) is null
            && !(assignment.Value is DefaultExpression { Type: var type } && Defaultability.ClosingComparer.Equals(type, assignment.Storage.Type));
    }

    // A factory on the struct itself runs its static constructor. A nested type can write private fields without triggering it.
    public static void Emit(StructType type, CSharpWriter writer)
    {
        if(Definition(type) is null)
        {
            return;
        }

        var parameters = Parameters(type).ToArray();
        var supplied = parameters.Index().ToDictionary(entry => entry.Item, entry => $"ǀdefault{entry.Index}");
        var slots = Slots(type).Where(slot => Holds(slot.Type, supplied)).ToList();
        if(slots.Count == 0)
        {
            return;
        }

        writer.WriteBlankLine();
        writer.WriteLine($"internal static class {Helper}");
        using(writer.Block())
        {
            var self = TypeEmitter.EmitOwnName(type);
            var signature = parameters.Select(parameter => $"{TypeNameEmitter.Emit(parameter)} {supplied[parameter]}");
            writer.WriteLine($"internal static {self} ǀCreate({string.Join(", ", signature)})");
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

                    writer.WriteLine($"{target} = {Value(type, assignment, held, supplied)};");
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