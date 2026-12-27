using System.Collections.Immutable;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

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

internal sealed record RoundAction(RoundPhase Phase, object Site, MemberRun? Member = null);

internal sealed record BranchEdges(Expression Test, Block Positive, Statement? Negative);

internal sealed record FlowExit(Statement? Loop, FlowBlock? Target);

internal sealed partial class FlowContent
{
    private readonly Dictionary<Block, FlowLoop> rounds = [];
    private readonly Dictionary<Statement, FlowExit> exits = [];

    private void IndexControl(FlowGraph graph)
    {
        foreach(var loop in graph.Loops)
        {
            rounds[loop.Body] = loop;
        }

        foreach(var block in graph.Blocks)
        {
            foreach(var step in block.Steps)
            {
                if(step is { Kind: FlowStepKind.Evaluate, Node: ReturnStatement or BreakStatement })
                {
                    var loop = step.Node is BreakStatement ? block.Steps.SkipWhile(item => item != step)
                        .FirstOrDefault(item => item is { Kind: FlowStepKind.End, Node: ForEachStatement or ForStatement or WhileStatement }).Node : null;
                    exits[(Statement)step.Node] = new(loop as Statement, block.Successors.SingleOrDefault());
                }
            }
        }
    }

    public FlowExit? ExitOf(Statement statement)
    {
        return exits.GetValueOrDefault(statement) ?? (statement is ReturnStatement or BreakStatement ? new(null, null) : null);
    }

    private ImmutableArray<RoundAction> Round(Statement loop, StepContent site)
    {
        switch(loop)
        {
            case ForEachStatement each:
                var introduction = rounds.TryGetValue(each.Body, out var iteration)
                    ? iteration.Header.Successors.SelectMany(block => block.Steps)
                        .First(step => step.Kind == FlowStepKind.Introduce && step.Node == each)
                    : new FlowStep(FlowStepKind.Introduce, each, each.Variable);
                var current = At(introduction);
                var end = At(new FlowStep(FlowStepKind.End, each));
                return [new(RoundPhase.Collect, each.Collection, site.Runs.FirstOrDefault(run => run.Kind == RunKind.Call)),
                    new(RoundPhase.Move, each, site.Runs.FirstOrDefault(run => run.Kind == RunKind.Advance)),
                    new(RoundPhase.Current, introduction.Variable!, current.Runs.FirstOrDefault(run => run.Kind == RunKind.Current)),
                    new(RoundPhase.Body, each.Body), .. end.Runs.Select(run => new RoundAction(RoundPhase.End, each, run))];

            case WhileStatement repeat:
                return [new(RoundPhase.Test, repeat.Condition), new(RoundPhase.Body, repeat.Body)];

            case ForStatement counted:
                var actions = ImmutableArray.CreateBuilder<RoundAction>();
                if(counted.Initializer is { } initial)
                {
                    actions.Add(new(RoundPhase.Initialize, initial));
                }

                if(counted.Condition is { } test)
                {
                    actions.Add(new(RoundPhase.Test, test));
                }

                actions.Add(new(RoundPhase.Body, counted.Body));
                if(counted.Iterator is { } iterator)
                {
                    var siteOfIterator = rounds.TryGetValue(counted.Body, out var round)
                        ? round.Latch.Steps.Last(step => step.Kind == FlowStepKind.End && step.Node == iterator).Node : iterator;
                    actions.Add(new(RoundPhase.Iterate, siteOfIterator));
                }

                return actions.ToImmutable();
            default:
                return [];
        }
    }
}