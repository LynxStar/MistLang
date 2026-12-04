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
        return CompositeRefusal(kind, parts, clones, deferOpen: false);
    }

    private static CompositeMember? CompositeRefusal(CompositeKind kind, IReadOnlyList<IMistType> parts, CloneDerivation clones, bool deferOpen)
    {
        if(parts.FirstOrDefault(part => OwnedTypes.IsOwnedValue(part, clones)) is not { } owned)
        {
            return null;
        }

        foreach(var part in parts.Where(part => !ReferenceEquals(part, owned)))
        {
            if(Refusal(part, clones, deferOpen) is var (member, predicate))
            {
                return new CompositeMember(kind, owned, member, predicate);
            }
        }

        return null;
    }

    public static CompositeMember? CompositeRefusal(IMistType type, CloneDerivation clones)
    {
        return CompositeRefusal(type, clones, deferOpen: false);
    }

    private static CompositeMember? CompositeRefusal(IMistType type, CloneDerivation clones, bool deferOpen)
    {
        var unwrapped = OwnedTypes.Unwrapped(type);
        var parts = Parts(unwrapped);
        if(parts is not null && CompositeRefusal(unwrapped is UnionType ? CompositeKind.Union : CompositeKind.Tuple, parts, clones, deferOpen) is { } refusal)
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
        return nested.Select(part => CompositeRefusal(part, clones, deferOpen)).FirstOrDefault(found => found is not null);
    }

    public static CompositeMember? CompositeRefusal(TypeClosing closing, CloneDerivation clones, TypeInterner? interner)
    {
        return closing.Resolve(interner) is { } resolved ? CompositeRefusal(resolved, clones) : null;
    }

    public static IEnumerable<(SyntaxNode Node, CompositeMember Refusal)> ClosedCompositeRefusals(
        IReadOnlyList<ScopedTypeUse> types, IEnumerable<MemberClosing> closings, TypeInterner interner, CloneDerivation clones,
        IReadOnlyList<ConstructionDependency>? constructionDependencies = null)
    {
        foreach(var use in MemberTypeClosings.Expand(types, closings, interner, constructionDependencies ?? []))
        {
            if(CompositeRefusal(use.Type, clones, deferOpen: true) is { } refusal)
            {
                yield return (use.Node, refusal);
            }
        }
    }

    private static (IMistType Member, string Predicate)? Refusal(IMistType type, CloneDerivation clones, bool deferOpen = false)
    {
        if(OwnedTypes.Holdable(type, clones))
        {
            return null;
        }

        var unwrapped = OwnedTypes.Unwrapped(type);

        if(unwrapped is SpreadType spread)
        {
            return Refusal(spread.Operand, clones, deferOpen);
        }

        if(Parts(unwrapped) is { } parts)
        {
            return parts.Select(part => Refusal(part, clones, deferOpen)).FirstOrDefault(found => found is not null);
        }

        return unwrapped switch
        {
            TypeParameter when deferOpen => null,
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