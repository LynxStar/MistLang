using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A field type is judged by the standing its own declaration settled (ownership-v3 Requirement 4.1), so nothing
/// here walks the owner's graph. An owned union or tuple passes at the field and its other members are judged where
/// it is written; a base of an owned type is owned (Requirement 1.2) and judges its own storage. A type inside which
/// <see cref="OwnedTypeArguments"/> refuses an instantiation, or that holds <c>unknown</c>, is reported by that rule, and not again.
/// </summary>
internal static class OwnedFieldTypes
{
    public static IEnumerable<Violation> Of(ConcreteType owned, CloneDerivation clones)
    {
        foreach(var slot in InstanceStorage.Of(owned))
        {
            if(WhyRefused(slot.Type, clones) is { } reason && !OwnedTypeArguments.RefusesWithin(slot.Type, clones) && !StorageTypeValidation.ContainsUnknown(slot.Type))
            {
                yield return new Violation(slot, slot.Type, reason);
            }
        }
    }

    public static string? WhyRefused(IMistType type, CloneDerivation clones)
    {
        return Refusal(type, clones) is var (member, predicate)
            ? ReferenceEquals(member, type) ? $"which {predicate}" : $"whose member '{TypeDisplay.Mist(member)}' {predicate}"
            : null;
    }

    public static IEnumerable<Field> OrdinaryHolds(ConcreteType ordinary, CloneDerivation clones)
    {
        return ordinary.FieldsList.Where(field => !field.Modifiers.IsStatic && OwnedTypes.IsOwnedValue(field.Type, clones));
    }

    public static bool RefusedAtDeclaration(Field field, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedValue(field.Type, clones)
            && (field.Modifiers.IsStatic || (field.DeclaringType is ConcreteType declaring && !OwnedTypes.IsOwnedType(declaring, clones)));
    }

    public static bool RefusedType(Field field, CloneDerivation clones)
    {
        return !field.Modifiers.IsStatic && field.DeclaringType is ConcreteType declaring && OwnedTypes.IsOwnedType(declaring, clones)
            && WhyRefused(field.Type, clones) is not null && !OwnedTypeArguments.RefusesWithin(field.Type, clones) && !StorageTypeValidation.ContainsUnknown(field.Type);
    }

    public static CompositeMember? CompositeRefusal(CompositeKind kind, IReadOnlyList<IMistType> parts, CloneDerivation clones)
    {
        if(parts.FirstOrDefault(part => OwnedTypes.IsOwnedValue(part, clones)) is not { } owned)
        {
            return null;
        }

        foreach(var part in parts.Where(part => !ReferenceEquals(part, owned) && !OwnedTypeArguments.RefusesWithin(part, clones)))
        {
            if(Refusal(part, clones) is var (member, predicate))
            {
                return new CompositeMember(kind, owned, member, predicate);
            }
        }

        return null;
    }

    public static CompositeMember? CompositeRefusal(IMistType type, CloneDerivation clones)
    {
        var unwrapped = OwnedTypes.Unwrapped(type);
        return Parts(unwrapped) is not { } parts ? null
            : CompositeRefusal(unwrapped is UnionType ? CompositeKind.Union : CompositeKind.Tuple, parts, clones)
                ?? parts.Select(part => CompositeRefusal(part, clones)).FirstOrDefault(found => found is not null);
    }

    private static (IMistType Member, string Predicate)? Refusal(IMistType type, CloneDerivation clones)
    {
        if(OwnedTypes.Holdable(type, clones))
        {
            return null;
        }

        var unwrapped = OwnedTypes.Unwrapped(type);

        if(unwrapped is SpreadType spread)
        {
            return Refusal(spread.Operand, clones);
        }

        if(Parts(unwrapped) is { } parts)
        {
            return parts.Select(part => Refusal(part, clones)).FirstOrDefault(found => found is not null);
        }

        return unwrapped switch
        {
            TypeParameter => (type, "is a type parameter not constrained 'owned', 'linear' or 'affine'"),
            ConstructedType { Definition.FullyQualifiedName: var name } when name == WellKnownTypes.Array.FullyQualifiedName
                => (type, "is an array, an ordinary type"),
            _ => (type, "is an ordinary type, neither owned nor unchangeable"),
        };
    }

    private static IReadOnlyList<IMistType>? Parts(IMistType unwrapped)
    {
        return unwrapped switch
        {
            UnionType union => union.Constituents,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };
    }

    public sealed record Violation(InstanceStorage Slot, IMistType Type, string Reason);

    public sealed record CompositeMember(CompositeKind Kind, IMistType Owned, IMistType Member, string Predicate);
}