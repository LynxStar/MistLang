using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PatternEntryGraphTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AGuardedBindingIsEnteredAtTheHeadOfItsBranchOnly()
    {
        var x = f.Local("x");
        var t = f.Local("t");
        var used = Run(f.Call(f.Take, Ref(t)));
        var then = HandBuiltModel.Block(used);
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(Declare(x, f.New(1)), When(f.Both(f.Moving(Ref(x), t), f.Condition()), then)));

        var (block, index) = Assert.Single(Entries(graph));
        Assert.Same(then, block.Steps[index].Node);
        Assert.Same(t, block.Steps[index].Variable);
        Assert.Contains(block.Steps.Skip(index + 1), step => step.Node is InvocationExpression);
    }

    [Fact]
    public void ATestNoBranchGuardsIsEnteredOnItsMatchedExit()
    {
        var x = f.Local("x");
        var test = f.Moving(Ref(x), f.Local("t"));
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("ok", f.Boolean), test)));

        var (block, index) = Assert.Single(Entries(graph));
        Assert.Same(test, block.Steps[index].Node);
        Assert.Contains(block.Steps.Take(index), step => step.Kind == FlowStepKind.Assume && step.Holds);
    }

    [Fact]
    public void AnArmIsEnteredAfterItsGuardHolds()
    {
        var x = f.Local("x");
        var guard = f.Condition();
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("t")) { MovesScrutinee = true }, guard, HandBuiltModel.Literal(f.Int32, 1));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Int32);
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("r", f.Int32), choice)));

        var (block, index) = Assert.Single(Entries(graph));
        Assert.Same(arm, block.Steps[index].Node);
        Assert.Contains(block.Steps.Take(index), step => step.Kind == FlowStepKind.Assume && ReferenceEquals(step.Node, guard) && step.Holds);
    }

    [Fact]
    public void ALendingBindingIsNeverEntered()
    {
        var x = f.Local("x");
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(Declare(x, f.New(1)), When(f.Lending(Ref(x), f.Local("t")), HandBuiltModel.Block())));

        Assert.Empty(Entries(graph));
    }

    private static List<(FlowBlock Block, int Index)> Entries(FlowGraph graph)
    {
        return [.. graph.Blocks.SelectMany(block => block.Steps.Select((step, index) => (block, step, index)))
            .Where(found => found.step.Kind == FlowStepKind.Enter).Select(found => (found.block, found.index))];
    }
}