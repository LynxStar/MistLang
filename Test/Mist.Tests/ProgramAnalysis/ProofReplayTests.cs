using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ProofReplayTests
{
    [Fact]
    public void OnlyAnOperandWithAReachedEvaluationRequiresItsOwnSnapshot()
    {
        var h = new HandBuiltRefinements();
        var left = HandBuiltRefinements.Local(h.Built.Interner.GetOrCreateUnionType([h.Int, h.Built.Type("Void")]));
        var right = h.Literal(1L);
        var choice = new CoalesceExpression(HandBuiltModel.Node(), left, right, h.Int);
        var read = new FlowStep(FlowStepKind.Evaluate, left);
        var replay = ProofReplay.For([read, new FlowStep(FlowStepKind.Evaluate, choice)]);
        var pending = SlotMeeting.Fit with { Replay = replay };
        var current = FactState.Empty with { };
        var recorded = pending with { Replay = replay.After(read, FactState.Empty) };

        Assert.Same(current, pending.AtOperand(current, right));
        _ = Assert.Throws<InvalidOperationException>(() => pending.AtOperand(current, left));
        Assert.Same(FactState.Empty, recorded.AtOperand(current, left));
    }
}