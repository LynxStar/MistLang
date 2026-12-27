using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal enum RoundPhase
{
    Initialize,
    Collect,
    Test,
    Move,
    Current,
    Body,
    Iterate,
    End,
}

internal sealed record RoundAction(RoundPhase Phase, object Site, MemberRun? Member = null)
{
    public FlowWrite? Binding { get; init; }
}

internal sealed record BranchEdges(Expression Test, Block Positive, Statement? Negative);

internal enum ConstructionPhase
{
    Capture,
    Forward,
    Absent,
    Zero,
    Construct,
    FillElements,
    DefaultBlock,
    Install,
    Entry,
    Base,
    Sibling,
    Initializer,
    Body,
}

internal sealed record ConstructionAction(ConstructionPhase Phase, object Site, IMistType? Argument = null);

internal sealed record DependentValue(TypeParameter Slot, LiftedType? Constant, bool OnReceiver);

internal enum ActivationKind
{
    Function,
    Start,
    ExistingTask,
}

internal sealed record FlowActivation(ActivationKind Kind, object? Body)
{
    public RunReceiver Capture { get; init; }

    public ImmutableArray<InputAction> Creation { get; init; } = [];

    public MemberRun? Invocation { get; init; }

    public Expression? Receiver => Creation.Any(action => action.Phase == CallPhase.Receiver) ? Capture.Source as Expression : null;
}