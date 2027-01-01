using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Content;

internal sealed record StepContent(ImmutableArray<MemberRun> Runs)
{
    public ValueAction? Value { get; init; }

    public ImmutableArray<OperandAction> Operands { get; init; } = [];

    public ImmutableArray<ConstructionAction> Construction { get; init; } = [];

    public ImmutableArray<RoundAction> Round { get; init; } = [];

    public BranchEdges? Branch { get; init; }

    public FlowActivation? Activation { get; init; }

    public GuardedValue? Choice { get; init; }

    public object? ProjectionPath { get; init; }

    public FlowPlace? Place { get; init; }

    public ImmutableArray<FlowWrite> Writes { get; init; } = [];

    public SourceWrite? Recovery { get; init; }

    public ImmutableArray<WriteAction> Order { get; init; } = [];

    public PatternReads? Pattern { get; init; }

    public Expression? Source { get; init; }

    public IMistType? ContextKey { get; init; }

    public Statement? Initializer => Round.FirstOrDefault(action => action.Phase == RoundPhase.Initialize)?.Site as Statement;
    public Expression? Collection => Round.FirstOrDefault(action => action.Phase == RoundPhase.Collect)?.Site as Expression;
    public bool UsesMembers => Round.Any(action => action.Member is not null);

    public void FollowRound(Action<Expression> test, Action<Block> body, Action<Expression> iterate,
        Action? move = null, Action<LocalVariable>? current = null)
    {
        foreach(var action in Round)
        {
            switch(action.Phase)
            {
                case RoundPhase.Test:
                    test((Expression)action.Site);
                    break;
                case RoundPhase.Move:
                    move!();
                    break;
                case RoundPhase.Current:
                    current!((LocalVariable)action.Site);
                    break;
                case RoundPhase.Body:
                    body((Block)action.Site);
                    break;
                case RoundPhase.Iterate:
                    iterate((Expression)action.Site);
                    break;
            }
        }
    }

    public bool Absent => Construction.Any(action => action.Phase == ConstructionPhase.Absent);
    public bool Zero => Construction.Any(action => action.Phase == ConstructionPhase.Zero);
    public bool HasEntries => Construction.Any(action => action.Phase == ConstructionPhase.Entry);

    public void Enter(Action<Constructor, bool> chain, Action body)
    {
        foreach(var action in Construction)
        {
            switch(action.Phase)
            {
                case ConstructionPhase.Base or ConstructionPhase.Sibling:
                    chain((Constructor)action.Site, action.Phase == ConstructionPhase.Sibling);
                    break;
                case ConstructionPhase.Body:
                    body();
                    break;
            }
        }
    }

    public object? InstallationOf(SlotCapture source)
    {
        return Construction.FirstOrDefault(item => item.Phase == ConstructionPhase.Install && item.Argument == source.Value)?.Site;
    }
}