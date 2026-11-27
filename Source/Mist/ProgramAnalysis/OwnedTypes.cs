using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The ownership-v3 glossary's Owned_Type, Copyable_Value and Owned_Value. Each reads only what the type's own
/// declaration settled -- its modifiers and base chain, a union's or tuple's member list -- and never a field
/// graph, so no judgment is recomputed from an owner (ownership-v3 Requirement 4.1). Copyable reads the
/// field-aware <see cref="CloneDerivation"/>, not <c>Origins.IsUnchangeable</c>, whose struct arm counts every
/// value type and stays purity's.
/// </summary>
internal static class OwnedTypes
{
    public static bool IsOwnedType(IMistType type, CloneDerivation clones)
    {
        return Unwrapped(type) switch
        {
            UnionType union => union.Constituents.Any(constituent => IsOwnedValue(constituent, clones)),
            ITupleType tuple => tuple.ElementTypes.Any(element => IsOwnedValue(element, clones)),
            TypeParameter parameter => ConstrainedOwned(parameter),
            var unwrapped => OwnedDeclarations.IsOwned(unwrapped),
        };
    }

    public static bool IsCopyable(IMistType type, CloneDerivation clones)
    {
        return clones.Judge(type).Kind == CloneKind.Unchangeable && !Restricted(type);
    }

    public static bool IsOwnedValue(IMistType type, CloneDerivation clones)
    {
        return IsOwnedType(type, clones) && !IsCopyable(type, clones);
    }

    private static bool Restricted(IMistType type)
    {
        type = Unwrapped(type);

        if(ResultTransfers.Payloads(type) is { Count: > 0 } payloads)
        {
            return payloads.Any(Restricted);
        }

        return type switch
        {
            UnionType union => union.Constituents.Any(Restricted),
            ITupleType tuple => tuple.ElementTypes.Any(Restricted),
            TypeParameter parameter => ConstrainedOwned(parameter),
            _ => Declarations(type).Any(declaration => Substructural(declaration) || DeclaresDrop(declaration))
                || PurityJudge.Drops(type, awaitable: false).Any(),
        };
    }

    private static bool Substructural(ConcreteType declaration)
    {
        return declaration.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }

    private static bool DeclaresDrop(ConcreteType declaration)
    {
        return declaration.HasDrop
            || declaration.MethodsList.Exists(method => method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false });
    }

    internal static bool ConstrainedOwned(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine,
        });
    }

    private static IEnumerable<ConcreteType> Declarations(IMistType type)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = DefinitionOf(type) as ConcreteType; current is not null && visited.Add(current); current = DefinitionOf(current.BaseType) as ConcreteType)
        {
            yield return current;
        }
    }

    private static IMistType? DefinitionOf(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    internal static IMistType Unwrapped(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            ConstructedType { Definition: TypeAlias { AliasedType: { } aliased } } alias
                => Unwrapped(TypeSubstitution.ForReceiver(alias).Apply(aliased, interner: null)),
            RefinedType refined => Unwrapped(refined.BaseType),
            LiftedType lifted => Unwrapped(lifted.Type),
            Newtype { SourceType: { } source } => Unwrapped(source),
            ConstructedType { Definition: Newtype { SourceType: { } source } } newtype
                => Unwrapped(TypeSubstitution.ForReceiver(newtype).Apply(source, interner: null)),
            _ => type,
        };
    }

    public static SubstructuralDiscipline DisciplineOf(IMistType type)
    {
        return Unwrapped(type) switch
        {
            UnionType union => Join(union.Constituents.Select(DisciplineOf)),
            ITupleType tuple => Join(tuple.ElementTypes.Select(DisciplineOf)),
            TypeParameter parameter => Join(parameter.ConstraintsList.OfType<KeywordConstraint>().Select(constraint => constraint.Kind switch
            {
                TypeParameterConstraintKind.Linear => SubstructuralDiscipline.Linear,
                TypeParameterConstraintKind.Affine => SubstructuralDiscipline.Affine,
                TypeParameterConstraintKind.Relevant => SubstructuralDiscipline.Relevant,
                _ => SubstructuralDiscipline.None,
            })),
            var unwrapped => Join([ResultTransfers.Discipline(unwrapped), .. Declarations(unwrapped).Select(declaration => declaration.Discipline)]),
        };
    }

    public static bool Holdable(IMistType type, CloneDerivation clones)
    {
        return Holdable(type, clones, static _ => false);
    }

    /// <summary>
    /// Requirement 4.1's field judgment, with <paramref name="assumed"/> naming the type parameters a caller
    /// knows are only ever closed by holdable arguments. A placeholder of an alias or a newtype is judged again
    /// wherever the declaration is used, so it holds here.
    /// </summary>
    internal static bool Holdable(IMistType type, CloneDerivation clones, Func<TypeParameter, bool> assumed)
    {
        return Unwrapped(type) switch
        {
            UnionType union => union.Constituents.All(constituent => Holdable(constituent, clones, assumed)),
            ITupleType tuple => tuple.ElementTypes.All(element => Holdable(element, clones, assumed)),
            TypeParameter parameter => ConstrainedOwned(parameter) || IsPlaceholder(parameter) || assumed(parameter),
            var unwrapped => IsOwnedType(unwrapped, clones) || clones.Judge(unwrapped).Kind == CloneKind.Unchangeable,
        };
    }

    public static bool IsPlaceholder(TypeParameter parameter)
    {
        return parameter.DeclaringMethod is null && parameter.DeclaringType is TypeAlias or Newtype;
    }

    private static SubstructuralDiscipline Join(IEnumerable<SubstructuralDiscipline> disciplines)
    {
        var joined = SubstructuralDiscipline.None;

        foreach(var discipline in disciplines)
        {
            joined = (joined, discipline) switch
            {
                (_, SubstructuralDiscipline.None) => joined,
                (SubstructuralDiscipline.None, _) => discipline,
                _ when joined == discipline => joined,
                _ => SubstructuralDiscipline.Linear,
            };
        }

        return joined;
    }
}