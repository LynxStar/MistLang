using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

internal readonly struct OrderedWrite(FlowStep step, StepContent? content)
{
    private ImmutableArray<WriteAction> Order => content?.Order ?? [];

    public LocalVariable? Variable => step.Variable;
    public bool Uninitialized => step.Kind == FlowStepKind.Declare && Order.IsEmpty;
    public bool Matched => step.Kind == FlowStepKind.Bind;
    public Expression? Initializer => step.Kind == FlowStepKind.Declare ? First(WritePhase.Store)?.Incoming : null;

    public IEnumerable<Expression> Outputs => WriteEffects.Filled(step);
    public IEnumerable<SourceWrite> OldReads => Order.IsEmpty ? [] : Sources(WritePhase.ReadOld);
    public IEnumerable<SourceWrite> Stores => Order.IsEmpty ? [] : Sources(WritePhase.Store);
    public Expression? ComputedTarget => First(WritePhase.Compute)?.Source?.Target;

    // A rejected tuple names one target for diagnostics even when it has no recoverable leaves.
    public IEnumerable<SourceWrite> Destinations => content?.Recovery is { } target ? [target] : Stores;

    public Expression? RecoveryTarget => content?.Recovery is { } recovery && recovery.Coalescing == (step.Kind == FlowStepKind.Run)
        ? recovery.Target : null;

    public (Expression Site, Expression Value)? ReturnedOld => step.Kind == FlowStepKind.Evaluate
        && First(WritePhase.ReadOld) is { Result: WriteResult.Old, Site: Expression site, OldRead: { } value } ? (site, value) : null;

    private FlowWrite? First(WritePhase phase)
    {
        foreach(var action in Order)
        {
            if(action.Phase == phase)
            {
                return action.Write;
            }
        }

        return null;
    }

    private IEnumerable<SourceWrite> Sources(WritePhase phase)
    {
        foreach(var action in Order)
        {
            if(action.Phase == phase && action.Write.Source is { } write)
            {
                yield return write;
            }
        }
    }
}