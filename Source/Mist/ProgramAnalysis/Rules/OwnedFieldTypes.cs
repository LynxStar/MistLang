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
            if(slot.Initializer is null && (slot.Field is not null || slot.Property is { IsProjectedStorage: true }) && BorrowedElements.Lease(slot.Type) is not null)
            {
                continue;
            }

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
            if(kind == CompositeKind.Union && part is IQualifiedType && BorrowedElements.Lease(part) is not null)
            {
                continue;
            }

            if(Refusal(part, clones) is var (member, predicate))
            {
                return new CompositeMember(kind, owned, member, predicate);
            }
        }

        return null;
    }

    public static CompositeMember? CompositeRefusal(IMistType type, CloneDerivation clones)
    {
        return RefusedComposites(type, clones).Select(found => found.Refusal).FirstOrDefault();
    }

    public static CompositeMember? CompositeRefusal(TypeClosing closing, CloneDerivation clones, TypeInterner? interner)
    {
        return closing.Resolve(interner) is { } resolved ? CompositeRefusal(resolved, clones) : null;
    }

    public static CompositeMember? LiteralRefusal(IMistType literal, CloneDerivation clones, Func<IMistType, bool> judgedElsewhere)
    {
        return RefusedComposites(literal, clones)
            .Where(found => ReferenceEquals(found.Composite, OwnedTypes.Unwrapped(literal)) || !(DeclarationClosings.IsClosed(found.Composite) || judgedElsewhere(found.Composite)))
            .Select(found => found.Refusal).FirstOrDefault();
    }

    public static CompositeMember? OpenAliasRefusal(TypeClosing closing, CloneDerivation clones, TypeInterner? interner, Func<IMistType, bool> judgedElsewhere)
    {
        return closing.Definition is TypeAlias { AliasedType: { } aliased }
            && RefusedComposites(aliased, clones).Any(found => judgedElsewhere(found.Composite))
            ? null
            : CompositeRefusal(closing, clones, interner);
    }

    public static IEnumerable<(SyntaxNode Node, CompositeMember Refusal)> ClosedCompositeRefusals(
        IEnumerable<ClosedTypeUse> types, CloneDerivation clones, IEnumerable<IMistType>? judgedWhereWritten = null)
    {
        var identities = new ClosingIdentity();
        var judged = (judgedWhereWritten ?? []).Select(identities.Of).ToHashSet();
        var reported = new HashSet<int>();
        var composites = types.Where(use => Parts(use.Type) is not null).ToList();
        var covered = composites.Where(use => use.Forms.Any(form => judged.Contains(identities.Of(form)) && Parts(form) is { } parts && CompositeRefusal(KindOf(form), parts, clones) is not null))
            .Select(use => identities.Of(use.Type)).ToHashSet();
        foreach(var use in composites)
        {
            var identity = identities.Of(use.Type);
            if(!judged.Contains(identity) && !covered.Contains(identity) && !use.Forms.Any(form => reported.Contains(identities.Of(form)))
                && CompositeRefusal(KindOf(use.Type), Parts(use.Type)!, clones) is { } refusal && judged.Add(identity) && reported.Add(identity))
            {
                yield return (use.Node, refusal);
            }
        }
    }

    private static IEnumerable<(IMistType Composite, CompositeMember Refusal)> RefusedComposites(IMistType type, CloneDerivation clones)
    {
        var unwrapped = OwnedTypes.Unwrapped(type);
        var parts = Parts(unwrapped);
        if(parts is not null && CompositeRefusal(KindOf(unwrapped), parts, clones) is { } refusal)
        {
            yield return (unwrapped, refusal);
        }

        var nested = unwrapped switch
        {
            ConstructedType { Enclosing: { } enclosing } constructed => constructed.TypeArguments.Prepend(enclosing),
            ConstructedType constructed => constructed.TypeArguments,
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType),
            _ => parts ?? [],
        };
        foreach(var found in nested.SelectMany(part => RefusedComposites(part, clones)))
        {
            yield return found;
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