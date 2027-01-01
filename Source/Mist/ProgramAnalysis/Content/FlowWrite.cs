using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

internal enum WriteKind
{
    Initialize,
    Assign,
    Coalescing,
    Compound,
    Swap,
    Replace,
    TakeSource,
    TakeDestination,
    RefBind,
    RefRebind,
    Expose,
    Argument,
}

internal enum WriteCondition
{
    Reached,
    Present,
    Absent,
    Match,
    Iteration,
    NormalReturn,
    MayWrite,
    ReadOnly,
    Recovery,
}

internal enum WriteResult
{
    None,
    Old,
    New,
    PresentOrNew,
}

internal enum WritePhase
{
    Acquire,
    ReadOld,
    Incoming,
    Compute,
    Store,
    TransferState,
}

internal sealed record FlowWrite(object Site, WriteKind Kind, FlowPlace Destination, Expression? Incoming = null)
{
    public Expression? Operand => Site is CompoundAssignmentExpression compound && Kind == WriteKind.Compound ? compound.Value : Incoming;
    public SourceWrite? Source { get; init; }
    public Expression? OldRead { get; init; }
    public FlowPlace? Peer { get; init; }
    public FlowPlace? Referent { get; init; }
    public WriteResult Result { get; init; }
    public WriteCondition Condition { get; init; }
    public object? SourcePath { get; init; }
    public ImplicitConversionExpression? Conversion { get; init; } = Incoming as ImplicitConversionExpression;
    public BoundInput? Input { get; init; }
    public bool ReadsPayload => Input is { Mode: not InputMode.Output } || OldRead is not null;
    public bool InstallsDefault => Kind == WriteKind.TakeSource && Incoming is DefaultExpression;
    public bool Exchange => Kind is WriteKind.Swap or WriteKind.Replace or WriteKind.TakeSource;
    public bool UsesBacking => Exchange && Destination.Access == Acquisition.Backing;
}

internal readonly record struct WriteAction(WritePhase Phase, FlowWrite Write, WriteCondition Condition = WriteCondition.Reached);