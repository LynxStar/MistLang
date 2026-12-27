using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed class LifetimePlanDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "2")]
    public void EachOwnerASelectedArgumentMayHandOnHasItsOwnChoice()
    {
        var token = f.Local("token");
        var other = f.Local("other");
        var first = Ref(token);
        var second = Ref(other);
        var third = Ref(token);
        var node = HandBuiltModel.Node();
        var selection = new SwitchExpression(node, f.Condition(),
            [Arm(first, f.Condition()), Arm(second, f.Condition()), Arm(third, null)], f.Token);
        var later = f.Call(f.Risky);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(
            Declare(token, f.New(1)), Declare(other, f.New(2)), Run(f.Call(f.Pair, selection, later))));

        var marks = plan.MarksAfter(later, atArgument: true);
        var tokenChoice = Assert.IsType<ArgumentChoice>(Assert.Single(marks, mark => ReferenceEquals(mark.Owner, token)).Choice);
        var otherChoice = Assert.IsType<ArgumentChoice>(Assert.Single(marks, mark => ReferenceEquals(mark.Owner, other)).Choice);
        var chosen = tokenChoice.Selection;
        Assert.Same(chosen, otherChoice.Selection);
        Assert.NotEqual(tokenChoice.OwnerIndex, otherChoice.OwnerIndex);
        Assert.DoesNotContain(0, new[] { tokenChoice.OwnerIndex, otherChoice.OwnerIndex });
        Assert.Equal(
            [tokenChoice.OwnerIndex, otherChoice.OwnerIndex, tokenChoice.OwnerIndex],
            [chosen.ChoiceAt(first), chosen.ChoiceAt(second), chosen.ChoiceAt(third)]);
        Assert.Equal([chosen], plan.ArgumentSelectionsOf(token));
        Assert.Equal([chosen], plan.ArgumentSelectionsOf(other));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ALoopStepsDiscardedTaskReplaceEndsWhereItStands()
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("pending", f.Task)), Fresh(f.Task), f.Task);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(new FlowGraphs(), new ForStatement(null, f.Condition(), replace, HandBuiltModel.Block()));

        Assert.True(plan.EndsAtStatement(replace));
    }

    private static SwitchArm Arm(Expression result, Expression? guard)
    {
        return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), result.Type, null), guard, result);
    }
}