using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record BackingStorage(Property Property, LocalVariable Value, Parameter Input, IMistType ClosedType);

internal sealed partial class LocalLifetimes
{
    private readonly record struct StoreTransfer(AssignmentExpression Site, object? Target, object? Source)
    {
        private bool ReusesTarget => Target is not null && ReferenceEquals(Source, Target);

        public void Replace(LifetimePlan plan, Holding previous)
        {
            if(!ReusesTarget)
            {
                plan.Replace(Site, Target, previous);
            }
        }

        public Change? Handoff => Source is not null && !ReusesTarget ? new(Source, false, Site.Value) : null;

        public Change? Acquisition => Target is null ? null : new(Target, true, Site);
    }

    private static void PlanBackingWrite(LifetimePlan plan, BackingStorage storage, ValueHandoff handoff)
    {
        if(handoff is not { Role: HandoffRole.Assignment, Site: AssignmentExpression { IsCoalescing: false } assignment }
            || SourcePlace.Of(handoff.Recipient).Backing != storage.Property)
        {
            return;
        }

        // The backing slot starts live. Its replacement and the input guard must survive even when flow skips this site.
        var source = SourcePlace.Of(handoff.Value).Local == storage.Value ? storage.Input : null;
        var store = new StoreTransfer(assignment, null, source);
        store.Replace(plan, Holding.Owned);
        plan.RecordConstruction(assignment, ConstructionFact.Constructed);
        if(store.Handoff is { } change)
        {
            plan.Cover(change.Owner);
            plan.Follow(change.Owner);
            plan.Owe(change.Owner);
            plan.Mark(change.At, change.Owner, change.Owned);
        }
    }
}