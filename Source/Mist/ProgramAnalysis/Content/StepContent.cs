using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

internal sealed record StepContent(ImmutableArray<MemberRun> Runs)
{
    public ImmutableArray<OperandAction> Operands { get; init; } = [];

    public ImmutableArray<ConstructionAction> Construction { get; init; } = [];

    public ImmutableArray<RoundAction> Round { get; init; } = [];

    public BranchEdges? Branch { get; init; }

    public FlowActivation? Activation { get; init; }

    public GuardedValue? Choice { get; init; }

    public object? ProjectionPath { get; init; }

    public FlowPlace? Place { get; init; }

    public ImmutableArray<FlowWrite> Writes { get; init; } = [];

    public ImmutableArray<WriteAction> Order { get; init; } = [];

    public PatternReads? Pattern { get; init; }

    public Expression? Source { get; init; }

    public IMistType? ContextKey { get; init; }
}