using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

// Run, Match, Select, End and EndSelection steps are insertions only: with them removed, each graph is these blocks, steps and successors in creation order.
[Trait("Tier", "2")]
public sealed class FlowStepsAdditiveTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ABranchOnAPatternWithAReturnKeepsItsStepsAndBlocks()
    {
        var total = f.Local("total", f.Int32);
        var bound = f.Local("n");
        var scrutinee = LifetimeFragments.Ref(f.Local("x"));
        var test = f.Is(scrutinee, bound);
        var one = Literal(f.Int32, 1L);
        var first = LifetimeFragments.Assign(total, one);
        var then = Block(new ExpressionStatement(first));
        var leave = new ReturnStatement(null, null);
        var otherwise = Block(leave);
        var two = Literal(f.Int32, 2L);
        var second = LifetimeFragments.Assign(total, two);
        var body = Block(new IfStatement(test, then, otherwise), new ExpressionStatement(second));

        Keeps(body,
            ([], []),
            ([Evaluate(scrutinee)], [2, 3]),
            ([new(FlowStepKind.Bind, test.Pattern, bound, BindingSource: scrutinee), Evaluate(test), Assume(test, true), Evaluate(one), Evaluate(first), Leave(then)], [5]),
            ([Evaluate(test) with { Holds = false }, Assume(test, false), Evaluate(leave), Leave(otherwise), Leave(body)], [0]),
            ([Leave(otherwise)], [5]),
            ([Evaluate(two), Evaluate(second), Leave(body)], [0]));
    }

    [Fact]
    public void ALiteralLoopWithABreakAndACountedLoopKeepTheirStepsAndBlocks()
    {
        var always = Literal(f.Boolean, true);
        var stop = new BreakStatement();
        var round = Block(stop);
        var counter = f.Local("i", f.Int32);
        var zero = Literal(f.Int32, 0L);
        var initializer = LifetimeFragments.Declare(counter, zero);
        var check = f.Condition();
        var one = Literal(f.Int32, 1L);
        var step = LifetimeFragments.Assign(counter, one);
        var counted = Block();
        var loop = new ForStatement(initializer, check, step, counted);
        var body = Block(new WhileStatement(always, round), loop);

        Keeps(body,
            ([], []),
            ([], [2]),
            ([Evaluate(always)], [3]),
            ([Evaluate(stop), Leave(round)], [5]),
            ([], [5]),
            ([Evaluate(zero), new(FlowStepKind.Declare, initializer, counter)], [7]),
            ([Leave(round)], [2]),
            ([Evaluate(check)], [8, 9]),
            ([Assume(check, true), Leave(counted), Evaluate(one), Evaluate(step)], [7]),
            ([Assume(check, false)], [10]),
            ([Leave(loop), Leave(body)], [0]));
    }

    [Fact]
    public void AGuardedSwitchACompoundAssignmentAndAForEachKeepTheirStepsAndBlocks()
    {
        var bound = f.Local("n");
        var scrutinee = LifetimeFragments.Ref(f.Local("x"));
        var typed = new TypeTestPattern(Node(), f.Token, bound);
        var guard = f.Condition();
        var one = Literal(f.Int32, 1L);
        var two = Literal(f.Int32, 2L);
        var choice = new SwitchExpression(
            Node(), scrutinee,
            [new SwitchArm(Node(), typed, guard, one), new SwitchArm(Node(), new CatchAllPattern(Node(), f.Token, null), null, two)], f.Int32);
        var picked = f.Local("picked", f.Int32);
        var pick = LifetimeFragments.Declare(picked, choice);
        var three = Literal(f.Int32, 3L);
        var bump = new CompoundAssignmentExpression(Node(), LifetimeFragments.Ref(picked), BinaryOperatorKind.Add, three, f.Int32, null, IncrementForm.None);
        var collection = LifetimeFragments.Ref(f.Local("items"));
        var item = f.Local("item");
        var round = Block();
        var each = new ForEachStatement(item, collection, round);
        var body = Block(pick, new ExpressionStatement(bump), each);

        Keeps(body,
            ([], []),
            ([Evaluate(scrutinee)], [2, 3]),
            ([new(FlowStepKind.Bind, typed, bound, BindingSource: scrutinee), Evaluate(guard)], [4, 5]),
            ([], [6]),
            ([Assume(guard, true), Evaluate(one)], [8]),
            ([Assume(guard, false)], [6]),
            ([Evaluate(two)], [8]),
            ([], []),
            ([Evaluate(choice), new(FlowStepKind.Declare, pick, picked), Evaluate(three), Evaluate(bump), Evaluate(collection)], [9]),
            ([], [10, 11]),
            ([new(FlowStepKind.Introduce, each, item), Leave(round)], [9]),
            ([], [12]),
            ([Leave(body)], [0]));
    }

    private static void Keeps(Block body, params (FlowStep[] Steps, int[] Successors)[] expected)
    {
        var graph = FlowGraphBuilder.Build(body);

        Assert.Equal(expected.Length, graph.Blocks.Count);

        foreach(var (block, (steps, successors)) in graph.Blocks.Zip(expected))
        {
            Assert.Equal(steps, block.Steps.Where(step => step.Kind is not (FlowStepKind.Run or FlowStepKind.Match or FlowStepKind.Select or FlowStepKind.End or FlowStepKind.EndSelection)));
            Assert.Equal(successors, block.Successors.Select(successor => successor.Ordinal));
        }
    }

    private static FlowStep Evaluate(object node)
    {
        return new FlowStep(FlowStepKind.Evaluate, node);
    }

    private static FlowStep Assume(Expression condition, bool holds)
    {
        return new FlowStep(FlowStepKind.Assume, condition, Holds: holds);
    }

    private static FlowStep Leave(Statement scope)
    {
        return new FlowStep(FlowStepKind.Leave, scope);
    }
}