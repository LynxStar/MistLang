using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PatternSuspensionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("prefix", false)]
    [InlineData("guard", true)]
    [InlineData("then", true)]
    [InlineData("else", false)]
    [InlineData("after", false)]
    public void IfCleanupConflictsOnlyWhileTheNamedBindingIsLive(string position, bool conflicts)
    {
        var type = f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant);
        var receiver = f.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("binding", type);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), type, binding);
        var test = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, f.Boolean);
        var awaitCall = AwaitBool();
        Expression condition = position switch
        {
            "prefix" => new BinaryExpression(HandBuiltModel.Node(), awaitCall, BinaryOperatorKind.LogicalAnd, test, f.Boolean),
            "guard" => new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, awaitCall, f.Boolean),
            _ => test,
        };
        var branch = new IfStatement(condition,
            position == "then" ? HandBuiltModel.Block(Run(awaitCall)) : HandBuiltModel.Block(),
            position == "else" ? HandBuiltModel.Block(Run(awaitCall)) : null);
        var body = position == "after" ? HandBuiltModel.Block(branch, Run(awaitCall)) : HandBuiltModel.Block(branch);

        Judge(body, binding, conflicts);
    }

    [Theory]
    [InlineData("guard", true)]
    [InlineData("result", true)]
    [InlineData("fallback", false)]
    public void SwitchCleanupConflictsOnlyInTheMatchingArmsScope(string position, bool conflicts)
    {
        var type = f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant);
        var receiver = f.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("binding", type);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), type, binding);
        var awaitCall = AwaitBool();
        var value = HandBuiltModel.Literal(f.Boolean, true);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, position == "guard" ? awaitCall : f.Condition(),
            position == "result" ? awaitCall : value);
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null,
            position == "fallback" ? awaitCall : value);
        var choice = new SwitchExpression(HandBuiltModel.Node(), receiver, [arm, fallback], f.Boolean);

        Judge(HandBuiltModel.Block(Return(choice)), binding, conflicts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectedTaskBindingAwaitsAtTheSelectedExit(bool rebinds)
    {
        var node = HandBuiltModel.Node();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var receiver = f.Call(new Method("Make", task, [], new MemberModifiers { IsStatic = true }));
        var zero = HandBuiltModel.Literal(f.Int32, 0);
        var first = new SwitchArm(node, new TypeTestPattern(node, task, f.Local("first", task)), f.Condition(), zero);
        var later = new SwitchArm(node, new TypeTestPattern(node, task, rebinds ? f.Local("later", task) : null), null, zero);
        var fallback = new SwitchArm(node, new CatchAllPattern(node, task, null), null, zero);
        var body = HandBuiltModel.Block(Return(new SwitchExpression(node, receiver, [first, later, fallback], f.Int32)));

        var graph = FlowGraphBuilder.Build(body);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, graph: graph);
        var awaits = PatternSuspensions.AwaitingExits(graph, plan);

        Assert.DoesNotContain(awaits, step => ReferenceEquals(step.Node, first) && !step.Holds);
        Assert.Contains(awaits, step => ReferenceEquals(step.Node, later) &&
            step.Kind == (rebinds ? FlowStepKind.End : FlowStepKind.Select));
        Assert.DoesNotContain(awaits, step => ReferenceEquals(step.Node, later) &&
            step.Kind == (rebinds ? FlowStepKind.Select : FlowStepKind.End));
    }

    [Fact]
    public void ATaskNamedInsideAGuardAwaitsOnBothArmExitsEvenWithLaterTests()
    {
        var node = HandBuiltModel.Node();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var call = f.Call(new Method("Make", task, [], new MemberModifiers { IsStatic = true }));
        var pattern = new TypeTestPattern(node, task, f.Local("task", task));
        var test = new IsPatternExpression(node, call, pattern, f.Boolean);
        var guard = new BinaryExpression(node, test, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var number = HandBuiltModel.Literal(f.Int32, 1);
        var comparison = new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, number);
        var arm = new SwitchArm(node, comparison, guard, number);
        var later = new SwitchArm(node, new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, number), null, number);
        var fallback = new SwitchArm(node, new CatchAllPattern(node, f.Int32, null), null, number);
        var body = HandBuiltModel.Block(Return(new SwitchExpression(node, number, [arm, later, fallback], f.Int32)));

        var graph = FlowGraphBuilder.Build(body);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, graph: graph);
        var awaits = PatternSuspensions.AwaitingExits(graph, plan);

        Assert.Same(test, Assert.IsType<RelevantPatternLifetime>(Assert.Single(plan.Bound(arm))).Site.Test);
        Assert.Equal(2, awaits.Count);
        Assert.Contains(awaits, step => ReferenceEquals(step.Node, arm) && step.RejectedGuard);
        Assert.Contains(awaits, step => ReferenceEquals(step.Node, arm) && step.Holds);
    }

    private static void Judge(Block body, LocalVariable binding, bool conflicts)
    {
        var graph = FlowGraphBuilder.Build(body);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, graph: graph);
        var refused = PatternSuspensions.Conflicts(graph, plan);
        if(conflicts)
        {
            Assert.Same(binding, Assert.Single(refused).Site.Binding);
        }
        else
        {
            Assert.Empty(refused);
        }
    }

    private InvocationExpression AwaitBool()
    {
        var definition = f.Model.Type("Task<>");
        var task = new ConstructedType(definition, [f.Boolean]);
        var make = new Method("CheckAsync", task, [], new MemberModifiers { IsStatic = true });
        var drop = new Method("Drop", f.Boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), f.Call(make), "Drop", f.Boolean);
        return new InvocationExpression(HandBuiltModel.Node(), receiver, [], f.Boolean, drop, []);
    }
}