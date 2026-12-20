using Mist.Generated;
using Mist.ProgramModel.Construction;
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
        var definition = type is ConstructedType closed ? closed.Definition : type;
        return definition is ClassType { IsUndisciplinedProjection: true, ProjectionMode: not OwnershipKind.Unrestricted }
            || (definition is ConcreteType { Discipline: SubstructuralDiscipline.None } and not ClassType { DisciplineSlot: not null } && OwnedDeclarations.IsOwned(type))
            || (definition is TypeParameter parameter && parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Owned));
    }

    // A bare Copyable_Value such as int is declared owned, yet copying it carries no obligation for the projection to own.
    private static bool IsCopyableValue(IMistType argument)
    {
        return (argument is ConstructedType closed ? closed.Definition : argument) is StructType { Modifiers.IsReadonly: true, Discipline: SubstructuralDiscipline.None };
    }

    public static (IMistType Definition, IReadOnlyList<IMistType> Arguments) Project(IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        if(definition is ClassType source
            && source.DisciplineSlot is { ProjectedOwnership: OwnershipKind.Owned } slot
            && slot.Ordinal < arguments.Count)
        {
            var argument = arguments[slot.Ordinal];
            if(IsCopyableValue(argument) && source.UndisciplinedProjections.TryGetValue(OwnershipKind.Unrestricted, out var copied))
            {
                return (copied, arguments);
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

            if(source.UndisciplinedProjections.TryGetValue(OwnershipKind.Unrestricted, out var ordinary)
                && (argument is TypeParameter { ProjectedOwnership: OwnershipKind.Unrestricted, DeclaringType: ClassType { IsUndisciplinedProjection: true } }
                    || (argument is TypeParameter { ProjectedOwnership: null } plain && !plain.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
                    { Kind: TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant }))
                    || ((argument is ConstructedType closed ? closed.Definition : argument) is ConcreteType { Discipline: SubstructuralDiscipline.None } and not ClassType { DisciplineSlot: not null }
                        && !OwnedDeclarations.IsOwned(argument))))
            {
                return (ordinary, arguments);
            }

            if(IsSharedRelevant(argument) && source.StorageProjections.TryGetValue(OwnershipKind.Unrestricted, out var shared))
            {
                return (shared, arguments);
            }
        }

        return (definition, arguments);
    }

    public bool IsAbstract { get; init; }
}