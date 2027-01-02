using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Types;

internal sealed class ClassProjectionFacts : IClassProjectionFacts
{
    public bool Undisciplined(IClassType candidate)
    {
        return ((ClassType)candidate).IsUndisciplinedProjection;
    }

    public OwnershipKind Mode(IClassType candidate)
    {
        return ((ClassType)candidate).ProjectionMode;
    }

    public IClassType? Source(IClassType candidate)
    {
        return ((ClassType)candidate).ProjectionSource;
    }

    public ITypeParameter? ClonedSlot(IClassType candidate)
    {
        return ((ClassType)candidate).ClonedDisciplineSlot;
    }

    public OwnershipKind? Ownership(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).ProjectedOwnership;
    }

    public bool Obliged(ITypeParameter parameter)
    {
        return OwnedTypes.DeclaredDiscipline((TypeParameter)parameter) is not null;
    }

    public bool Owned(IMistType subject)
    {
        return OwnedDeclarations.IsOwned(subject);
    }

    public bool OwnedValue(IClassType holder, IMistType subject)
    {
        return OwnedTypes.IsOwnedValue(subject, ((ClassType)holder).ProjectionClones);
    }

    public SubstructuralDiscipline DisciplineOf(IMistType subject)
    {
        return OwnedTypes.DisciplineOf(subject);
    }

    public bool ResultCase(IClassType candidate)
    {
        return ResultTypes.IsProjection(candidate);
    }

    public IMistType Unrefined(IMistType subject)
    {
        return ConversionRelation.Unrefined(subject);
    }

    public IMistType Unwrapped(IMistType subject)
    {
        return OwnedTypes.Unwrapped(subject);
    }

    public bool HasUndisciplinedVariants(IClassType source)
    {
        return ((ClassType)source).UndisciplinedProjections.Count > 0;
    }

    public IClassType? Variant(IClassType source, bool undisciplined, OwnershipKind mode)
    {
        var projected = (ClassType)source;
        return (undisciplined ? projected.UndisciplinedProjections : projected.StorageProjections).GetValueOrDefault(mode);
    }
}