using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

internal sealed class ClassType(
    string name, string namespaceName, Scope? parentScope, MistType? declaringType, TypeDeclarationNode? declarationNode)
    : ConcreteType(name, namespaceName, parentScope, declaringType, declarationNode),
    IClassType
{
    public Dictionary<OwnershipKind, ClassType> StorageProjections { get; } = [];

    public Dictionary<OwnershipKind, ClassType> UndisciplinedProjections { get; } = [];

    public bool IsUndisciplinedProjection { get; init; }

    public OwnershipKind ProjectionMode { get; init; } = OwnershipKind.Owned;

    internal TypeParameter? ClonedDisciplineSlot { get; set; }

    public TypeParameter? DisciplineSlot => ClonedDisciplineSlot ?? TypeParametersList.Find(parameter => parameter.ProjectedOwnership is not null);

    public static IMistType? DisciplineArgument(IMistType type)
    {
        return type is ConstructedType { Definition: ClassType { DisciplineSlot: { } slot } } closed && slot.Ordinal < closed.TypeArguments.Count
            ? closed.TypeArguments[slot.Ordinal]
            : (type as ClassType)?.DisciplineSlot;
    }

    public ClassType? ProjectionSource { get; init; }

    internal static bool IsSharedRelevant(IMistType type)
    {
        var definition = type is ConstructedType closed ? closed.Definition : type;
        return definition is ClassType { ProjectionMode: OwnershipKind.Unrestricted, IsUndisciplinedProjection: false }
            or (ConcreteType { Discipline: SubstructuralDiscipline.Relevant } and not ClassType { DisciplineSlot: not null })
            or TypeParameter { ProjectedOwnership: OwnershipKind.Unrestricted, DeclaringType: not ClassType { IsUndisciplinedProjection: true } };
    }

    private static bool HasUndisciplinedOwner(IMistType type)
    {
        type = ConversionRelation.Unrefined(type);
        var definition = type is ConstructedType closed ? closed.Definition : type;
        return definition is ClassType { IsUndisciplinedProjection: true, ProjectionMode: not OwnershipKind.Unrestricted }
            || (definition is ConcreteType { Discipline: SubstructuralDiscipline.None } and not ClassType { DisciplineSlot: not null } && OwnedDeclarations.IsOwned(type))
            || (definition is TypeParameter parameter && parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Owned));
    }

    private static bool IsOrdinary(IMistType argument)
    {
        argument = ConversionRelation.Unrefined(argument);
        var definition = argument is ConstructedType closed ? closed.Definition : argument;
        return argument switch
        {
            UnionType union => union.Constituents.All(IsOrdinary),
            ITupleType tuple => tuple.ElementTypes.All(IsOrdinary),
            _ when OptionalUnion.IsVoid(argument) => true,
            TypeParameter { ProjectedOwnership: OwnershipKind.Unrestricted, DeclaringType: ClassType { IsUndisciplinedProjection: true } } => true,
            TypeParameter { ProjectedOwnership: null } plain => !plain.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
            { Kind: TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant }),
            _ => definition is AbstractType or EnumType or FunctionType
                or ConcreteType { Modifiers.IsReadonly: true, Discipline: SubstructuralDiscipline.None }
                or ClassType { IsUndisciplinedProjection: true, ProjectionMode: OwnershipKind.Unrestricted }
                || (definition is ConcreteType { Discipline: SubstructuralDiscipline.None } and not ClassType { DisciplineSlot: not null } && !OwnedDeclarations.IsOwned(argument)),
        };
    }

    private static bool Owns(IMistType argument)
    {
        argument = ConversionRelation.Unrefined(argument);
        return argument switch
        {
            IQualifiedType => true,
            UnionType union => union.Constituents.Any(Owns),
            ITupleType tuple => tuple.ElementTypes.Any(Owns),
            TypeParameter parameter => parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
            { Kind: TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant }),
            _ => !IsOrdinary(argument) && OwnedDeclarations.IsOwned(argument),
        };
    }

    public static (IMistType Definition, IReadOnlyList<IMistType> Arguments) Project(IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        // The ordinary projection is chosen from its argument, so a substitution that closes it with a
        // non-ordinary argument -- an alias such as Result<T> closed over a linear Token -- selects again.
        if(definition is ClassType { IsUndisciplinedProjection: true, ProjectionMode: OwnershipKind.Unrestricted, ProjectionSource: { } origin }
            && origin.DisciplineSlot is { } originSlot
            && originSlot.Ordinal < arguments.Count
            && Owns(arguments[originSlot.Ordinal]))
        {
            definition = origin;
        }

        if(definition is ClassType source
            && source.DisciplineSlot is { ProjectedOwnership: OwnershipKind.Owned } slot
            && slot.Ordinal < arguments.Count)
        {
            var argument = arguments[slot.Ordinal];
            // Only Result and its projections read a bare owned declaration such as int as copyable (specs/exceptions Requirement 1.17).
            var isOrdinary = ResultTypes.IsProjection(source) ? !Owns(argument)
                : argument is not IQualifiedType && IsOrdinary(argument) && (!HasUndisciplinedOwner(argument) || ResultTypes.IsResult(source));
            if(isOrdinary && source.UndisciplinedProjections.TryGetValue(OwnershipKind.Unrestricted, out var ordinary))
            {
                return (ordinary, arguments);
            }

            var projections = HasUndisciplinedOwner(argument is IQualifiedType qualified ? qualified.ReferentType : argument)
                && source.UndisciplinedProjections.Count > 0 ? source.UndisciplinedProjections : source.StorageProjections;
            if(argument is IQualifiedType loan && projections.TryGetValue(loan.Ownership, out var variant))
            {
                var referents = arguments.ToArray();
                referents[slot.Ordinal] = loan.ReferentType;
                return (variant, referents);
            }

            if(ReferenceEquals(projections, source.UndisciplinedProjections) && projections.TryGetValue(OwnershipKind.Owned, out var owner))
            {
                return (owner, arguments);
            }

            if(IsSharedRelevant(ConversionRelation.Unrefined(argument)) && source.StorageProjections.TryGetValue(OwnershipKind.Unrestricted, out var shared))
            {
                return (shared, arguments);
            }
        }

        return (definition, arguments);
    }

    public bool IsAbstract { get; init; }
}