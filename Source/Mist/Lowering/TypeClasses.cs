using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal enum TypeClass
{
    Unsupported,

    /// <summary>
    /// The unit type. A member may return it; nothing holds it.
    /// </summary>
    Unit,

    /// <summary>
    /// A built-in number, boolean, character or text.
    /// </summary>
    Primitive,

    /// <summary>
    /// A class or an abstract: the value refers to an object that others may share.
    /// </summary>
    Reference,

    /// <summary>
    /// A struct: the value is its own storage.
    /// </summary>
    Value,

    Optional,

    Union,
}

/// <summary>
/// Which types the spike's lowering handles. The answer is about Mist's own rules only: what kind of declaration the
/// type is, whether it takes type arguments, and whether its values are owned.
/// </summary>
internal static partial class TypeClasses
{
    private static readonly HashSet<string> Primitives =
    [
        .. WellKnownTypes.PrimitiveTypes.Where(type => type != WellKnownTypes.Regex).Select(type => type.FullyQualifiedName),
    ];

    private static readonly HashSet<string> Integers =
    [
        WellKnownTypes.Int32.FullyQualifiedName, WellKnownTypes.Int64.FullyQualifiedName, WellKnownTypes.Int16.FullyQualifiedName,
        WellKnownTypes.UInt32.FullyQualifiedName, WellKnownTypes.UInt64.FullyQualifiedName, WellKnownTypes.UInt16.FullyQualifiedName,
        WellKnownTypes.Byte.FullyQualifiedName, WellKnownTypes.SByte.FullyQualifiedName,
    ];

    public static IMistType Unaliased(IMistType type)
    {
        while(type is TypeAlias { AliasedType: { } aliased })
        {
            type = aliased;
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

    /// <summary>
    /// The class of a type, or the reason the spike leaves bodies that mention it to the existing path.
    /// </summary>
    public static (TypeClass Class, string? Refusal) Of(
        IMistType type, CloneDerivation clones, bool owned = false, Func<ConstructedType, bool>? copied = null)
    {
        var unaliased = Unaliased(type);
        if(OptionalUnion.IsVoid(unaliased))
        {
            return (TypeClass.Unit, null);
        }

        if(unaliased is UnionType union)
        {
            return Composite(union, clones, copied);
        }

        if(Kind(unaliased, copied) is { } refusal)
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

        if(!owned && OwnedTypes.DisciplineOf(unaliased) != SubstructuralDiscipline.None)
        {
            return (TypeClass.Unsupported, "type: linear or relevant value");
        }

        if(!owned && OwnedTypes.IsOwnedValue(unaliased, clones))
        {
            return (TypeClass.Unsupported, "type: owned value");
        }

        return Declaration(unaliased) is StructType ? (TypeClass.Value, null) : (TypeClass.Reference, null);
    }

    /// <summary>
    /// Whether the type is an array or span that owns nothing, so a body that never mentions a parameter of it has
    /// nothing to do for it.
    /// </summary>
    public static bool IsInertSequence(IMistType type, CloneDerivation clones)
    {
        var unaliased = Unaliased(type);
        return unaliased is ConstructedType constructed && WellKnownTypes.HasErasedLength(constructed.Definition)
            && OwnedTypes.DisciplineOf(unaliased) == SubstructuralDiscipline.None && !OwnedTypes.IsOwnedValue(unaliased, clones);
    }

    /// <summary>
    /// Whether a value of the type is owned: someone holds it, and it may have to be released when they let go.
    /// </summary>
    public static bool IsOwned(IMistType type, CloneDerivation clones, Func<ConstructedType, bool>? copied = null)
    {
        var unaliased = Unaliased(type);
        return Kind(unaliased, copied) is null && !OptionalUnion.IsVoid(unaliased) && !IsPrimitive(unaliased) && !TaskResult.Awaits(unaliased)
            && (OwnedTypes.DisciplineOf(unaliased) != SubstructuralDiscipline.None || OwnedTypes.IsOwnedValue(unaliased, clones));
    }

    public static bool OwesRelease(IMistType type)
    {
        return OwnedTypes.DisciplineOf(Unaliased(type)) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    /// <summary>
    /// Whether the type's values may be shared and must still be released, which the spike does not follow.
    /// </summary>
    public static bool IsRelevant(IMistType type)
    {
        return OwnedTypes.DisciplineOf(Unaliased(type)) == SubstructuralDiscipline.Relevant;
    }

    /// <summary>
    /// The declaration a type is a use of. A generic closed with known arguments is one declaration per closing, so it
    /// is classed by what it declares, as a type that takes no arguments is.
    /// </summary>
    public static IMistType Declaration(IMistType type)
    {
        return Unaliased(type) is ConstructedType constructed ? constructed.Definition : Unaliased(type);
    }

    private static string? Constructed(ConstructedType constructed, Func<ConstructedType, bool>? copied)
    {
        if(TypeParameterOccurrences.In(constructed).Count > 0)
        {
            return "type: constructed generic with an open argument";
        }

        if(TypeParameterOccurrences.BearsUnknown(constructed))
        {
            return "type: constructed generic closed with unknown";
        }

        if(constructed.Definition is not (ClassType or StructType or AbstractType))
        {
            return "type: constructed generic";
        }

        if(constructed.Definition is MemberType { IsSupplied: true } or MemberType { DeclarationNode: null })
        {
            return "type: constructed generic the target supplies";
        }

        return copied?.Invoke(constructed) == true ? null : "type: constructed generic that stays shared";
    }

    private static string? Kind(IMistType type, Func<ConstructedType, bool>? copied)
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
            ConstructedType constructed => WellKnownTypes.HasErasedLength(constructed.Definition) ? "type: array or span" : Constructed(constructed, copied),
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