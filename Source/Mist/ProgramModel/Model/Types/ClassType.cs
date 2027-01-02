using Mist.Generated;
using Mist.ProgramModel.Construction;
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

    private static readonly ClassProjectionFacts Facts = new();

    internal CloneDerivation ProjectionClones { get; set; } = NoClones;

    public Dictionary<OwnershipKind, ClassType> StorageProjections { get; } = [];

    public Dictionary<OwnershipKind, ClassType> UndisciplinedProjections { get; } = [];

    public bool IsUndisciplinedProjection { get; init; }

    public OwnershipKind ProjectionMode { get; init; } = OwnershipKind.Owned;

    public bool IsOrdinaryProjection => ClassProjections.IsOrdinary(this, Facts);

    internal TypeParameter? ClonedDisciplineSlot { get; set; }

    internal TypeParameter? CopiedSlot { get; set; }

    internal CopyingMembers? CopyingMembers { get; set; }

    public TypeParameter? DisciplineSlot => (TypeParameter?)ClassProjections.Slot(this, Facts);

    public static IMistType? DisciplineArgument(IMistType type)
    {
        return ClassProjections.DisciplineArgument(type, Facts);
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
        return ClassProjections.IsSharedRelevant(type, Facts);
    }

    public static (IMistType Definition, IReadOnlyList<IMistType> Arguments) Project(IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        var selected = ClassProjections.Project(definition, arguments, Facts);
        return (selected.Definition, selected.Arguments);
    }

    public bool IsAbstract { get; init; }
}