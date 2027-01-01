using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

/// <summary>
/// Whether a type's default is a flat value that can be stamped into every slot of a bare array or a
/// stackalloc, so that no slot is ever observed holding null: an intrinsic struct, or a tuple or
/// struct of stampable fields. Distinct from <see cref="Defaultability"/>, which asks whether an
/// instance can be BUILT -- a class with no constructor of its own has a default and is still a
/// reference, and a struct with a string field has one and still stamps a null. An enum is flat, but only a
/// flags enum or one that marks a <c>default</c> variant has a default, and .NET marks none. A refinement is stampable
/// as the type it narrows is, provided that type's default is one of its values; one whose predicate is still to be
/// bound is not refused yet. See <see cref="StorageRecursion"/> for the finite recursive storage proof.
/// </summary>
internal static class Stampability
{
    public static bool IsStampable(IMistType type)
    {
        return WhyNotStampable(type) is null;
    }

    public static string? WhyNotStampable(IMistType type)
    {
        return WhyNot(type, new StorageRecursion());
    }

    private static string? WhyNot(IMistType type, StorageRecursion visiting)
    {
        return type switch
        {
            ErrorType => null,
            RefinedType refined => WhyNot(refined.BaseType, visiting) ?? RefinementWhyNot(refined),
            TypeAlias alias => AliasWhyNot(alias, null, visiting),
            Newtype newtype => NewtypeWhyNot(newtype, null, visiting),
            ConstructedType { Definition: Newtype newtype } constructed => NewtypeWhyNot(newtype, constructed, visiting),
            _ when EnumClosings.Declared(type) is { } declared => EnumWhyNot(declared),
            ITupleType tuple => tuple.ElementTypes.Select(element => WhyNot(element, visiting)).FirstOrDefault(reason => reason is not null),
            ConstructedType constructed when RefinementClosings.Slot(constructed) is var (parameter, argument)
                => $"its slot '{parameter.Name}' is the refinement '{argument.Name}', which names no single value",
            ConstructedType { Definition: StructType } constructed when RefinementClosings.UnspecifiedSlot(constructed) is { } slot
                => $"its slot '{slot.Name}' is unknown, which names no single value",
            ConstructedType { Definition: StructType definition } constructed => StructWhyNot(definition, constructed, visiting),
            ConstructedType { Definition: TypeAlias alias } constructed => AliasWhyNot(alias, constructed, visiting),
            ConstructedType constructed => WhyNot(constructed.Definition, visiting),
            TypeParameter parameter => !parameter.IsPack && !parameter.IsDependent && IsConstrained(parameter)
                ? null
                : "it is a type parameter without a stampable constraint",
            SpreadType { Operand: TypeParameter { IsPack: true } pack } => IsConstrained(pack) ? null : "it is a type pack without a stampable constraint",
            StructType structType => StructWhyNot(structType, null, visiting),
            ClassType or IFunctionType => "it is a reference type",
            _ => "it is not a struct",
        };
    }

    private static bool IsConstrained(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable);
    }

    private static string? EnumWhyNot(EnumType type)
    {
        return type.IsFlags ? null : !type.Assembly.HasMistSource ? "it is a .NET enum, and .NET marks no default member"
            : type.MembersList.Exists(member => member.IsDefault) ? null : "it is an enum with no 'default' member";
    }

    private static string? RefinementWhyNot(RefinedType type)
    {
        if(type is { Predicate: null, PredicateScope: null })
        {
            return null;
        }

        var narrowed = TypeDisplay.Mist(ConversionRelation.Unrefined(type));
        return RefinedZero.Decide(type) switch
        {
            true => null,
            false => $"it is a refinement, and the default of '{narrowed}' is not one of its values",
            null => $"it is a refinement, and the default of '{narrowed}' is not known to be one of its values",
        };
    }

    private static string? NewtypeWhyNot(Newtype type, ConstructedType? receiver, StorageRecursion visiting)
    {
        return type.SourceType is { } source
            ? WhyNot(TypeSubstitution.ForReceiver(receiver).Apply(source, interner: null), visiting)
            : "it is not a resolved type";
    }

    private static string? StructWhyNot(StructType type, ConstructedType? receiver, StorageRecursion visiting)
    {
        return type switch
        {
            StructType { IsRef: true } => "it is a ref struct",
            StructType { IsIntrinsic: true } => null,
            _ => FieldsWhyNot(type, receiver, visiting),
        };
    }

    private static string? AliasWhyNot(TypeAlias alias, ConstructedType? receiver, StorageRecursion visiting)
    {
        if(alias.AliasedType is not { } aliased)
        {
            return "it is not a resolved type";
        }

        if(!visiting.Enter(alias, receiver ?? (IMistType)alias))
        {
            return "it contains itself";
        }

        try
        {
            return WhyNot(TypeSubstitution.ForReceiver(receiver).Apply(aliased, interner: null), visiting);
        }
        finally
        {
            visiting.Exit();
        }
    }

    private static string? FieldsWhyNot(StructType type, ConstructedType? receiver, StorageRecursion visiting)
    {
        if(!visiting.Enter(type, receiver ?? (IMistType)type))
        {
            return "it contains itself";
        }

        try
        {
            var layout = ValueStorage.Describe(receiver ?? (IMistType)type);
            if(!layout.IsComplete)
            {
                return "its complete instance storage is unknown";
            }

            if(layout.BaseType is { } baseType && WhyNot(baseType, visiting) is { } baseReason)
            {
                return baseReason;
            }

            foreach(var field in layout.Fields)
            {
                if(WhyNot(field.Type, visiting) is not null)
                {
                    return $"field '{field.Name}' of '{type.Name}' has type '{TypeDisplay.Mist(field.Type)}', which is not stampable";
                }
            }

            return null;
        }
        finally
        {
            visiting.Exit();
        }
    }
}