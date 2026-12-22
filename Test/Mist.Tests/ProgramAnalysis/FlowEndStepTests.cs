using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FlowTrace;
using static Mist.Tests.Helpers.HandBuiltModel;
using Kind = Mist.ProgramAnalysis.Flow.FlowStepKind;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowEndStepTests
{
    private readonly LifetimeFragments f = new();
    private readonly ResultModel shapes = new();

    [Fact]
    public void AnIfEndsItsConditionOnBothExitsAndMarksTheFalseExitBeforeClosingTheElse()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("x"));
        var test = f.Is(scrutinee, f.Local("n"));
        var then = Block();
        var otherwise = Block();
        var statement = new IfStatement(test, then, otherwise);
        var body = Block(statement);
        var graph = FlowGraphBuilder.Build(body);

        Shows(Along(graph, 0),
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Bind, test.Pattern), (Kind.End, test),
            (Kind.Leave, then), (Kind.End, statement), (Kind.Leave, body));
        var falsePath = Along(graph, 1);
        Shows(falsePath,
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.End, test), (Kind.End, statement),
            (Kind.Leave, otherwise), (Kind.End, statement), (Kind.Leave, body));
        Assert.Equal([false, true], falsePath.Where(step => step.Kind == Kind.End && ReferenceEquals(step.Node, statement)).Select(step => step.Holds));
    }

    [Fact]
    public void ALiteralConditionEndsOnceOnItsOneExit()
    {
        var condition = Literal(f.Boolean, true);
        var stop = new BreakStatement();
        var round = Block(stop);
        var loop = new WhileStatement(condition, round);
        var body = Block(loop);

        Shows(Along(FlowGraphBuilder.Build(body)),
            (Kind.Evaluate, condition), (Kind.End, condition), (Kind.Evaluate, stop), (Kind.Leave, round), (Kind.End, loop), (Kind.Leave, body));
    }

    [Fact]
    public void AWhileEndsItsNamesAfterEachRoundAtItsFalseExitAndWhereABreakLeavesIt()
    {
        var test = f.Is(LifetimeFragments.Ref(f.Local("x")), f.Local("n"));
        var stop = new BreakStatement();
        var stopping = Block(stop);
        var check = f.If(stopping);
        var round = Block(check);
        var loop = new WhileStatement(test, round);
        var body = Block(loop);
        var graph = FlowGraphBuilder.Build(body);
        var breakPath = Along(graph, 0, 0);
        var conditionExit = Along(graph, 0, 1, 1);

        Assert.DoesNotContain(breakPath, step => step is { Kind: Kind.Assume, Holds: false } && ReferenceEquals(step.Node, test));
        Assert.Contains(conditionExit, step => step is { Kind: Kind.Assume, Holds: false } && ReferenceEquals(step.Node, test));
        Shows(breakPath,
            (Kind.Run, test), (Kind.Bind, test.Pattern), (Kind.End, test), (Kind.End, check.Condition), (Kind.Evaluate, stop),
            (Kind.Leave, stopping), (Kind.End, check), (Kind.Leave, round), (Kind.End, loop), (Kind.Leave, body));
        Shows(conditionExit,
            (Kind.Run, test), (Kind.Bind, test.Pattern), (Kind.End, test), (Kind.End, check.Condition), (Kind.End, check),
            (Kind.Leave, round), (Kind.End, loop),
            (Kind.Run, test), (Kind.End, test), (Kind.End, loop), (Kind.Leave, body));
    }

    [Fact]
    public void AForEndsItsStepExpressionThenItsNamesAndItsInitializerScopeLast()
    {
        var counter = f.Local("i", f.Int32);
        var initializer = LifetimeFragments.Declare(counter, Literal(f.Int32, 0L));
        var test = f.Is(LifetimeFragments.Ref(f.Local("x")), f.Local("n"));
        var step = LifetimeFragments.Assign(counter, Literal(f.Int32, 1L));
        var round = Block();
        var loop = new ForStatement(initializer, test, step, round);
        var body = Block(loop);

        Shows(Along(FlowGraphBuilder.Build(body), 0, 1),
            (Kind.Declare, initializer), (Kind.Run, test), (Kind.Bind, test.Pattern), (Kind.End, test),
            (Kind.Leave, round), (Kind.Evaluate, step), (Kind.End, step), (Kind.End, loop),
            (Kind.Run, test), (Kind.End, test), (Kind.End, loop), (Kind.Leave, loop), (Kind.Leave, body));
    }

    [Fact]
    public void AReturnEndsEachEnclosingStatementsNamesAfterItsBranchAndBeforeTheBlockOutside()
    {
        var leave = new ReturnStatement(null, null);
        var innerThen = Block(leave);
        var inner = new IfStatement(f.Is(LifetimeFragments.Ref(f.Local("y")), f.Local("m")), innerThen, null);
        var outerThen = Block(inner);
        var outer = new IfStatement(f.Is(LifetimeFragments.Ref(f.Local("x")), f.Local("n")), outerThen, null);
        var body = Block(outer);

        Shows(Along(FlowGraphBuilder.Build(body), 0, 0),
            (Kind.Run, outer.Condition), (Kind.End, outer.Condition), (Kind.Run, inner.Condition), (Kind.End, inner.Condition),
            (Kind.Evaluate, leave), (Kind.Leave, innerThen), (Kind.End, inner), (Kind.Leave, outerThen), (Kind.End, outer), (Kind.Leave, body));
    }

    [Fact]
    public void APropagationFailingInsideAConditionEndsTheConditionThenTheStatementsNames()
    {
        var propagation = Propagation();
        var test = f.Is(LifetimeFragments.Ref(f.Local("x")), f.Local("n"));
        var condition = new BinaryExpression(Node(), test, BinaryOperatorKind.LogicalAnd, propagation, f.Boolean);
        var then = Block();
        var statement = new IfStatement(condition, then, null);
        var body = Block(statement);
        var graph = FlowGraphBuilder.Build(body);

        Shows(Along(graph, 0, 1),
            (Kind.Run, test), (Kind.Bind, test.Pattern), (Kind.Evaluate, propagation), (Kind.Evaluate, propagation.FailureReturn),
            (Kind.End, condition), (Kind.End, statement), (Kind.Leave, body));
        Shows(Along(graph, 0, 0, 0),
            (Kind.Run, test), (Kind.Bind, test.Pattern), (Kind.Evaluate, propagation), (Kind.End, condition),
            (Kind.Leave, then), (Kind.End, statement), (Kind.Leave, body));
    }

    [Fact]
    public void APropagationFailingInsideAnArmEndsTheArmThenTheExpressionRoot()
    {
        var propagation = Propagation();
        var arm = new SwitchArm(Node(), new CatchAllPattern(Node(), f.Token, null), null, propagation);
        var choice = new SwitchExpression(Node(), LifetimeFragments.Ref(f.Local("x")), [arm], f.Int32);

        Shows(Along(FlowGraphBuilder.Build(choice), 1),
            (Kind.Run, arm), (Kind.Evaluate, propagation.FailureReturn), (Kind.End, arm), (Kind.End, choice));
    }

    [Fact]
    public void APropagationFailingInsideAStatementInAForEachEndsTheStatementThenTheLoop()
    {
        var propagation = Propagation();
        var statement = new ExpressionStatement(propagation);
        var round = Block(statement);
        var loop = new ForEachStatement(f.Local("item"), LifetimeFragments.Ref(f.Local("items")), round);
        var body = Block(loop);

        Shows(Along(FlowGraphBuilder.Build(body), 0, 1),
            (Kind.Run, loop), (Kind.Evaluate, propagation.FailureReturn), (Kind.End, statement), (Kind.Leave, round), (Kind.End, loop), (Kind.Leave, body));
    }

    [Fact]
    public void APropagationFailingInsideAForStepEndsTheStepThenTheLoopThenItsInitializerScope()
    {
        var propagation = Propagation();
        var round = Block();
        var loop = new ForStatement(LifetimeFragments.Declare(f.Local("i", f.Int32), Literal(f.Int32, 0L)), null, propagation, round);
        var body = Block(loop);

        Shows(Along(FlowGraphBuilder.Build(body), 1),
            (Kind.Leave, round), (Kind.Evaluate, propagation.FailureReturn), (Kind.End, propagation), (Kind.End, loop), (Kind.Leave, loop), (Kind.Leave, body));
    }

    [Fact]
    public void AnExpressionRootThatCreatesABodyHasThatBodyJudgedOnce()
    {
        var error = new LocalVariable("error", shapes.Text) { IsKnownResultError = true };
        var known = new IsPatternExpression(Node(), Literal(shapes.Text, "failure"), new CatchAllPattern(Node(), shapes.Text, error), shapes.Boolean);
        var identity = new ResultIdentityExpression(Node(3), new LocalReferenceExpression(Node(3), error));
        var inner = Block(new IfStatement(known, Block(new ExpressionStatement(identity)), null));
        var root = new LambdaExpression(Node(), [], null, inner, isStatic: false, shapes.Void);

        _ = Assert.Single(shapes.Built.Analyze(new ResultAnalyzer(), root));
    }

    private ResultPropagationExpression Propagation()
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        return shapes.Propagate(new InvocationExpression(Node(), Literal(shapes.Integer), [], result, null, null), result);
    }
}