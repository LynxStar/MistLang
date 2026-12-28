using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal enum TypeClass
{
    Unsupported,
    Unit,
    Primitive,
    Reference,
    Value,
    Optional,
    Union,
}

internal static partial class TypeClasses
{
    private static readonly ImmutableHashSet<string> Primitives =
    [
        .. WellKnownTypes.PrimitiveTypes.Where(type => type != WellKnownTypes.Regex).Select(type => type.FullyQualifiedName),
    ];

    private static readonly ImmutableHashSet<string> Integers =
    [
        WellKnownTypes.Int32.FullyQualifiedName, WellKnownTypes.Int64.FullyQualifiedName, WellKnownTypes.Int16.FullyQualifiedName,
        WellKnownTypes.UInt32.FullyQualifiedName, WellKnownTypes.UInt64.FullyQualifiedName, WellKnownTypes.UInt16.FullyQualifiedName,
        WellKnownTypes.Byte.FullyQualifiedName, WellKnownTypes.SByte.FullyQualifiedName,
    ];

    public static IMistType Unaliased(IMistType type)
    {
        return ClosingComparison.Underlying(type);
    }

    public static bool IsView(IMistType type)
    {
        return type is ConstructedType { Definition: ClassType { IsSupplied: false } } closed
            && closed.TypeArguments.Any(argument => argument is UnknownType);
    }

    public static bool IsOpen(IMistType type)
    {
        return TypeParameterOccurrences.In(type).Count > 0 || Unconstructed(type) is not null;
    }

    public static MemberType? Unconstructed(IMistType type)
    {
        var value = Unaliased(type);
        return value is MemberType or ConstructedType { TypeArguments.Count: 0 }
            && Declaration(value) is MemberType { TypeParametersList.Count: > 0 } definition ? definition : null;
    }

    public static bool IsPrimitive(IMistType type)
    {
        return Unaliased(type) is MemberType { TypeParametersList.Count: 0 } member && Primitives.Contains(member.FullyQualifiedName);
    }

    public static bool Is(IMistType type, WellKnownType known)
    {
        return Unaliased(type) is MemberType member && member.FullyQualifiedName == known.FullyQualifiedName;
    }

    public static bool IsRegex(IMistType type)
    {
        return Unaliased(type) is MemberType { Assembly.Kind: MistAssemblyKind.Standard } member && Is(member, WellKnownTypes.Regex);
    }

    public static bool IsInteger(IMistType type)
    {
        return Unaliased(type) is MemberType member && Integers.Contains(member.FullyQualifiedName);
    }

    public static bool IsNumber(IMistType type)
    {
        return IsInteger(type) || Is(type, WellKnownTypes.Double) || Is(type, WellKnownTypes.Single) || Is(type, WellKnownTypes.Decimal);
    }

    public static (TypeClass Class, string? Refusal) Of(
        IMistType type, CloneDerivation clones, bool owned = false)
    {
        var unaliased = Unaliased(type);
        if(OptionalUnion.IsVoid(unaliased))
        {
            return (TypeClass.Unit, null);
        }

        if(unaliased is UnknownType or AnonymousType)
        {
            return (TypeClass.Reference, null);
        }

        if(unaliased is QualifiedType qualified)
        {
            return Of(qualified.ReferentType, clones, owned: true);
        }

        if(unaliased is ITupleType or EnumType)
        {
            return (TypeClass.Value, null);
        }

        if(unaliased is UnionType union)
        {
            return Composite(union, clones);
        }

        if(Deferred(unaliased, clones) is { } deferred)
        {
            return deferred;
        }

        if(Kind(unaliased) is { } refusal)
        {
            return (TypeClass.Unsupported, refusal);
        }

        if(IsPrimitive(unaliased))
        {
            return (TypeClass.Primitive, null);
        }

        if(TaskResult.Awaits(unaliased))
        {
            return (TypeClass.Unsupported, "type: task");
        }

        if(!owned && ProgramFacts.Discipline(unaliased) != SubstructuralDiscipline.None)
        {
            return (TypeClass.Unsupported, "type: linear or relevant value");
        }

        if(!owned && ProgramFacts.OwnedValue(unaliased, clones))
        {
            return (TypeClass.Unsupported, "type: owned value");
        }

        return Declaration(unaliased) is StructType or EnumType ? (TypeClass.Value, null) : (TypeClass.Reference, null);
    }

    public static IMistType? SpanElement(IMistType type)
    {
        return Unaliased(type) is ConstructedType span && (span.Definition.FullyQualifiedName == WellKnownTypes.Span.FullyQualifiedName
            || span.Definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName) ? span.TypeArguments[0] : null;
    }

    public static IMistType? SequenceElement(IMistType type)
    {
        return ArrayElement(type) ?? SpanElement(type);
    }

    public static IMistType? ArrayElement(IMistType type)
    {
        return Unaliased(type) is ConstructedType array
            && array.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            ? array.TypeArguments[0] : null;
    }

    public static bool NativeContract(IMistType type)
    {
        return Declaration(type) is AbstractType contract
            && (contract.Assembly.Kind == MistAssemblyKind.Ambient || ClrSpelling.MetadataName(contract) is not null);
    }

    public static bool FlatCopy(IMistType type)
    {
        return Unaliased(type) is ClassType { IsOwned: true, BaseType: null, DerivedClone: not null, SynthesizedDrop: null } owner
            && !ProgramFacts.OwesRelease(type) && owner.FieldsList.All(field => field.Modifiers.IsStatic || IsPrimitive(field.Type))
            && owner.PropertiesList.All(property => !property.UsesBackingField && property.Getter is not { IsAuto: true });
    }

    public static IMistType Declaration(IMistType type)
    {
        return Unaliased(type) is ConstructedType constructed ? constructed.Definition : Unaliased(type);
    }

    private static string? Constructed(ConstructedType constructed)
    {
        if(TypeParameterOccurrences.In(constructed).Count > 0)
        {
            return "type: constructed generic with an open argument";
        }

        return constructed.Definition is ConcreteType or AbstractType or EnumType ? null : $"type: generic construction {constructed.FullyQualifiedName}";
    }

    internal static string? Kind(IMistType type)
    {
        return type switch
        {
            RefinedType => "type: refined",
            UnionType union => OptionalUnion.InnerType(union) is null ? "type: union" : "type: optional",
            ITupleType => "type: tuple",
            FunctionType => "type: function",
            TypeParameter => "type: type parameter",
            UnknownType => "type: unknown",
            QualifiedType => "type: ownership-qualified",
            ConstructedType sequence when SequenceElement(sequence) is not null => null,
            ConstructedType constructed => Constructed(constructed),
            EnumType => null,
            Newtype => "type: newtype",
            MemberType { TypeParametersList.Count: > 0 } => "type: generic definition",
            MemberType member when Enclosing(member) => "type: nested in a generic",
            ClassType or StructType or AbstractType => null,
            _ => $"type: {type.GetType().Name}",
        };
    }

    public static bool Enclosing(DeclaredType member)
    {
        for(var outer = member.DeclaringType; outer is not null; outer = outer.DeclaringType)
        {
            if(outer is MemberType { TypeParametersList.Count: > 0 })
            {
                return true;
            }
        }

        return false;
    }
}