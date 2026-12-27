using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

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
        while(type is TypeAlias { AliasedType: not null } or RefinedType)
        {
            type = type is RefinedType refined ? refined.BaseType : ((TypeAlias)type).AliasedType!;
        }

        return type;
    }

    public static bool IsPrimitive(IMistType type)
    {
        return Unaliased(type) is MemberType { TypeParametersList.Count: 0 } member && Primitives.Contains(member.FullyQualifiedName);
    }

    public static bool Is(IMistType type, WellKnownType known)
    {
        return Unaliased(type) is MemberType member && member.FullyQualifiedName == known.FullyQualifiedName;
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

        if(unaliased is ITupleType)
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

        return Declaration(unaliased) is StructType ? (TypeClass.Value, null) : (TypeClass.Reference, null);
    }

    public static IMistType? SpanElement(IMistType type)
    {
        return Unaliased(type) is ConstructedType span && span.Definition.FullyQualifiedName == WellKnownTypes.Span.FullyQualifiedName
            ? span.TypeArguments[0] : null;
    }

    public static IMistType? ArrayElement(IMistType type)
    {
        return Unaliased(type) is ConstructedType array
            && array.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            ? array.TypeArguments[0] : null;
    }

    public static bool FlatCopy(IMistType type)
    {
        return Unaliased(type) is ClassType { IsOwned: true, BaseType: null, DerivedClone: not null, SynthesizedDrop: null } owner
            && !OwesRelease(type) && owner.FieldsList.All(field => field.Modifiers.IsStatic || IsPrimitive(field.Type))
            && owner.PropertiesList.All(property => !property.UsesBackingField && property.Getter is not { IsAuto: true });
    }

    public static bool IsOwned(IMistType type, CloneDerivation clones)
    {
        var unaliased = Unaliased(type);
        if(Payload(unaliased) is { } payload)
        {
            return OwesRelease(payload);
        }

        return Kind(unaliased) is null && !OptionalUnion.IsVoid(unaliased) && !IsPrimitive(unaliased) && !TaskResult.Awaits(unaliased)
            && (ProgramFacts.Discipline(unaliased) != SubstructuralDiscipline.None || ProgramFacts.OwnedValue(unaliased, clones));
    }

    public static bool OwesRelease(IMistType type)
    {
        return ProgramFacts.Discipline(Unaliased(type)) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    public static bool IsRelevant(IMistType type)
    {
        return ProgramFacts.Discipline(Unaliased(type)) == SubstructuralDiscipline.Relevant;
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

        if(TypeParameterOccurrences.BearsUnknown(constructed))
        {
            return "type: constructed generic closed with unknown";
        }

        return constructed.Definition is ConcreteType { IsSupplied: false } ? null : $"type: generic construction {constructed.FullyQualifiedName}";
    }

    private static string? Kind(IMistType type)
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
            ConstructedType span when SpanElement(span) is { } element && IsPrimitive(element) => null,
            ConstructedType array when ArrayElement(array) is MemberType { TypeParametersList.Count: 0 } => null,
            ConstructedType constructed => WellKnownTypes.HasErasedLength(constructed.Definition) ? "type: array or span" : Constructed(constructed),
            EnumType => "type: enum",
            Newtype => "type: newtype",
            MemberType { TypeParametersList.Count: > 0 } => "type: generic definition",
            MemberType member when Enclosing(member) => "type: nested in a generic",
            ClassType or StructType or AbstractType => null,
            _ => $"type: {type.GetType().Name}",
        };
    }

    private static bool Enclosing(MemberType member)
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