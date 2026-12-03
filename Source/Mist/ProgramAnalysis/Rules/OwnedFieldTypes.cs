using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class OwnedFieldTypes
{
    public static IEnumerable<Violation> Of(ConcreteType owned, CloneDerivation clones)
    {
        foreach(var slot in InstanceStorage.Of(owned))
        {
            if(WhyRefused(slot.Type, clones) is { } reason)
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
}