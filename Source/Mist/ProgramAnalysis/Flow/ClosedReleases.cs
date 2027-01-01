using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal readonly struct ClosedReleases(CloneDerivation clones, Func<IMistType, bool>? droppable)
{
    public EntryHold? Parameter(Parameter parameter, IMistType type, LifetimePlan plan, bool retained = false)
    {
        if(parameter.Modifier is { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed }
            || !Planned(parameter.Type, type))
        {
            return null;
        }

        var covered = plan.Covers(parameter);
        var entry = plan.EntryOf(parameter);
        if(!covered && TaskHolders.EntryOf(type) == Holding.Unowned)
        {
            return new(parameter, LifetimeRelease.None, Holding.Unowned);
        }

        if(retained)
        {
            return new(parameter, LifetimeRelease.None, entry);
        }

        var release = plan.ReleaseOf(parameter);
        if(ValueEndings.IsRelevant(type) && parameter.Type is not TypeParameter { ProjectedOwnership: not null }
            && (!covered || plan.Follows(parameter)) && droppable?.Invoke(type) != false)
        {
            release = plan.Narrowed(parameter, LifetimeRelease.AtExit);
        }

        return new(parameter, Closed(type, release, parameter.Type), entry);
    }

    public bool Planned(IMistType written, IMistType type)
    {
        return ValueEndings.IsOwned(type, clones) || TaskResult.IsTask(OwnedTypes.Unwrapped(type))
            || TypeParameterOccurrences.In(written).Count > 0;
    }

    public LifetimeRelease Closed(IMistType type, LifetimeRelease release, IMistType written)
    {
        if(release == LifetimeRelease.None || TypeParameterOccurrences.In(written).Count == 0)
        {
            return release;
        }

        return ValueEndings.OwesRelease(type) && droppable?.Invoke(type) != false ? release : LifetimeRelease.None;
    }
}