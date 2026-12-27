using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    public static IEnumerable<Property> BackingSlots(ConcreteType type)
    {
        return type.PropertiesList.Where(property => property.HasBackingStorage && !property.IsSupplied
            && property.StorageSource is null && property.ProjectedParameter is null);
    }

    public AccessorUse Accessors(FlowPlace place, FlowWrite? write)
    {
        var site = place.Source;
        if(place.Access is not (Acquisition.Accessor or Acquisition.Returned))
        {
            return new AccessorUse(null, null, null);
        }

        MemberRun? get = null;
        if(write is null || write.OldRead is not null || place.Access == Acquisition.Returned)
        {
            var reads = write?.Kind == WriteKind.Compound ? At(new FlowStep(FlowStepKind.Run, write.Site)) : Of(site);
            get = reads.Runs.FirstOrDefault(run => run.Kind == RunKind.Get && run.Member == place.Member);
        }

        var set = write is null ? null : At(new FlowStep(FlowStepKind.Evaluate, write.Site)).Runs
            .FirstOrDefault(run => run.Kind == RunKind.Set && run.Site == place.Site);
        var offset = site is IndexExpression { FromEnd: { } counted } index
            ? new CountedOffset(counted.Count, index.Index is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd } end ? end.Operand : null)
            : null;
        return new AccessorUse(get, set, offset);
    }
}