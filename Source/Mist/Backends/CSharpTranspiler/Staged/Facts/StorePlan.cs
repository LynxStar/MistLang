using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal enum StorePhase
{
    Acquire,
    ReadOld,
    Incoming,
    Compute,
    Store,
    TransferState,
}

internal sealed class StorePlan(FlowWrite write)
{
    public PlacePlan Target { get; } = new(write.Destination);
    public Expression? Input => write.Operand;
    public Expression? Old => write.OldRead;
    public Expression? Peer => write.Peer?.Site as Expression;
    public bool Backing => write.UsesBacking;
    public bool Default => write.InstallsDefault;
    public bool Taken => write.Kind == WriteKind.TakeDestination;
    public bool Absent => write.Condition == WriteCondition.Absent;
    public bool YieldsOld => write.Result == WriteResult.Old;
    public bool Exchange => write.Kind is WriteKind.Swap or WriteKind.Replace or WriteKind.TakeSource;
}

internal sealed partial class BodyContent
{
    public IEnumerable<(StorePhase Phase, StorePlan Store, bool Guarded)> Stores(Expression expression)
    {
        foreach(var action in content.Actions(expression))
        {
            var phase = action.Phase switch
            {
                WritePhase.Acquire => StorePhase.Acquire,
                WritePhase.ReadOld => StorePhase.ReadOld,
                WritePhase.Incoming => StorePhase.Incoming,
                WritePhase.Compute => StorePhase.Compute,
                WritePhase.Store => StorePhase.Store,
                WritePhase.TransferState => StorePhase.TransferState,
                _ => throw new InvalidOperationException("Unknown write phase."),
            };
            yield return (phase, new(action.Write), action.Condition == WriteCondition.Absent);
        }
    }

    public bool IsDestination(object parent, Expression child)
    {
        return content.IsDestination(parent, child);
    }

    public IEnumerable<(int Position, Expression Value)> Elements(ArrayLiteralExpression array)
    {
        return content.Of(array).Writes.Select(write => (write.Destination.Hops[^1].Position!.Value, write.Incoming!));
    }

    public (Expression? Initializer, PlacePlan? Referent) Binding(LocalDeclarationStatement declaration)
    {
        var write = content.Of(declaration).Writes.FirstOrDefault();
        return (write?.Incoming, write?.Referent is { } source ? new PlacePlan(source) : null);
    }

    public PlacePlan? Exposed(ReturnStatement statement)
    {
        return content.Of(statement).Writes is [{ Kind: WriteKind.Expose } write] ? new(write.Destination) : null;
    }

    public object? FilledSlot(AssignmentExpression assignment)
    {
        return new FlowStep(FlowStepKind.Evaluate, assignment).Content(content).Writes
            .FirstOrDefault(write => write.Kind is WriteKind.Assign or WriteKind.TakeDestination or WriteKind.Coalescing)?.Destination.ReceiverSlot;
    }
}