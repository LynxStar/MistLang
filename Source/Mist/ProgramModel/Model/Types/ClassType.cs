using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

internal sealed class ClassType(
    string name, string namespaceName, Scope? parentScope, MistType? declaringType, TypeDeclarationNode? declarationNode)
    : ConcreteType(name, namespaceName, parentScope, declaringType, declarationNode),
    IClassType
{
    private static readonly CloneDerivation NoClones = new([]);

    internal CloneDerivation ProjectionClones { get; set; } = NoClones;

    public Dictionary<OwnershipKind, ClassType> StorageProjections { get; } = [];

    public Dictionary<OwnershipKind, ClassType> UndisciplinedProjections { get; } = [];

    public bool IsUndisciplinedProjection { get; init; }

    public OwnershipKind ProjectionMode { get; init; } = OwnershipKind.Owned;

    public bool IsOrdinaryProjection => IsUndisciplinedProjection && ProjectionMode == OwnershipKind.Unrestricted;

    internal TypeParameter? ClonedDisciplineSlot { get; set; }

    internal TypeParameter? CopiedSlot { get; set; }

    internal CopyingMembers? CopyingMembers { get; set; }

    public TypeParameter? DisciplineSlot => ClonedDisciplineSlot ?? TypeParametersList.Find(parameter => parameter.ProjectedOwnership is not null);

    public static IMistType? DisciplineArgument(IMistType type)
    {
        var definition = type is ConstructedType closed ? closed.Definition : type;
        if(definition is not ClassType { IsOrdinaryProjection: false, DisciplineSlot: { } slot })
        {
            return null;
        }

        return type is ConstructedType construction ? construction.TypeArguments.ElementAtOrDefault(slot.Ordinal) : slot;
    }

    public ClassType? ProjectionSource { get; init; }

    public static MistType? Unprojected(MistType? type)
    {
        return type is ClassType { ProjectionSource: { } source } ? source : type;
    }

    internal bool StoredByTarget { get; set; }

    public override bool IsTargetStored => (ProjectionSource ?? this).StoredByTarget || base.IsTargetStored;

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
            || (definition is ConcreteType { Discipline: SubstructuralDiscipline.None } && OwnedDeclarations.IsOwned(type))
            || (definition is TypeParameter parameter && parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Owned));
    }

    private bool ProjectsOrdinary(IMistType type)
    {
        var argument = OwnedTypes.Unwrapped(type);
        return argument switch
        {
            TypeParameter { ProjectedOwnership: OwnershipKind.Unrestricted, DeclaringType: ClassType { IsOrdinaryProjection: true } } => true,
            TypeParameter parameter => parameter.ProjectedOwnership is null && OwnedTypes.DeclaredDiscipline(parameter) is null,
            UnionType union => union.Constituents.All(ProjectsOrdinary),
            ITupleType tuple => tuple.ElementTypes.All(ProjectsOrdinary),
            IQualifiedType => false,
            _ when ResultTypes.IsProjection(this) && IsSharedRelevant(argument) => true,
            _ when(argument is ConstructedType closed ? closed.Definition : argument) is ClassType { DisciplineSlot: not null, IsOrdinaryProjection: false } => false,
            _ => OwnedTypes.DisciplineOf(argument) == SubstructuralDiscipline.None && !OwnedTypes.IsOwnedValue(argument, ProjectionClones),
        };
    }

    public static (IMistType Definition, IReadOnlyList<IMistType> Arguments) Project(IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        if(definition is ClassType { IsOrdinaryProjection: true, ProjectionSource: { DisciplineSlot: { } originSlot } origin }
            && originSlot.Ordinal < arguments.Count
            && !origin.ProjectsOrdinary(arguments[originSlot.Ordinal])
            && !IsSharedRelevant(ConversionRelation.Unrefined(arguments[originSlot.Ordinal])))
        {
            definition = origin;
        }

        if(definition is ClassType source
            && source.DisciplineSlot is { ProjectedOwnership: OwnershipKind.Owned } slot
            && slot.Ordinal < arguments.Count)
        {
            var argument = arguments[slot.Ordinal];
            var projections = HasUndisciplinedOwner(argument is IQualifiedType qualified ? qualified.ReferentType : argument)
                && source.UndisciplinedProjections.Count > 0 ? source.UndisciplinedProjections : source.StorageProjections;
            if(argument is IQualifiedType storage)
            {
                var referents = arguments.ToArray();
                referents[slot.Ordinal] = storage.ReferentType;
                if(projections.TryGetValue(storage.Ownership, out var variant))
                {
                    return (variant, referents);
                }

                if(storage.Ownership == OwnershipKind.Owned)
                {
                    return (definition, referents);
                }
            }

            if(source.UndisciplinedProjections.TryGetValue(OwnershipKind.Unrestricted, out var ordinary) && source.ProjectsOrdinary(argument))
            {
                return (ordinary, arguments);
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