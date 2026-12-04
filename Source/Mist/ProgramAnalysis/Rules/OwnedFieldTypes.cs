using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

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

    public static IEnumerable<InstanceStorage> OrdinaryHolds(ConcreteType ordinary, CloneDerivation clones)
    {
        return InstanceStorage.Of(ordinary).Where(slot => OwnedTypes.IsOwnedValue(slot.Type, clones));
    }

    public static CompositeMember? CompositeRefusal(CompositeKind kind, IReadOnlyList<IMistType> parts, CloneDerivation clones)
    {
        if(parts.FirstOrDefault(part => OwnedTypes.IsOwnedValue(part, clones)) is not { } owned)
        {
            return null;
        }

        foreach(var part in parts.Where(part => !ReferenceEquals(part, owned)))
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
        var parts = Parts(unwrapped);
        if(parts is not null && CompositeRefusal(unwrapped is UnionType ? CompositeKind.Union : CompositeKind.Tuple, parts, clones) is { } refusal)
        {
            return refusal;
        }

        var nested = unwrapped switch
        {
            ConstructedType { Enclosing: { } enclosing } constructed => constructed.TypeArguments.Prepend(enclosing),
            ConstructedType constructed => constructed.TypeArguments,
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType),
            _ => parts ?? [],
        };
        return nested.Select(part => CompositeRefusal(part, clones)).FirstOrDefault(found => found is not null);
    }

    public static CompositeMember? CompositeRefusal(TypeClosing closing, CloneDerivation clones, TypeInterner? interner)
    {
        return closing.Resolve(interner) is { } resolved ? CompositeRefusal(resolved, clones) : null;
    }

    public static IEnumerable<(SyntaxNode Node, CompositeMember Refusal)> ClosedCompositeRefusals(
        IEnumerable<ClosedTypeUse> types, CloneDerivation clones, IEnumerable<IMistType>? judgedWhereWritten = null)
    {
        var identities = new ClosingIdentity();
        var judged = (judgedWhereWritten ?? []).Select(identities.Of).ToHashSet();
        foreach(var use in types)
        {
            if(Parts(use.Type) is { } parts && !judged.Contains(identities.Of(use.Type))
                && !(use.Open is { } open && judged.Contains(identities.Of(open)) && Parts(open) is { } openParts && CompositeRefusal(KindOf(open), openParts, clones) is not null)
                && CompositeRefusal(KindOf(use.Type), parts, clones) is { } refusal && judged.Add(identities.Of(use.Type)))
            {
                yield return (use.Node, refusal);
            }
        }
    }

    private static CompositeKind KindOf(IMistType composite)
    {
        return composite is UnionType ? CompositeKind.Union : CompositeKind.Tuple;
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