using Mist.ProgramAnalysis.Flow;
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
public sealed class FlowMovingPatternRunTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AnOwnedPatternInAnIfRunsOnItsMatchedPathOnlyBeforeItsBind()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("x"));
        var moving = Moving(f.Local("n"));
        var test = new IsPatternExpression(Node(), scrutinee, moving, f.Boolean);
        var then = Block();
        var otherwise = Block();
        var statement = new IfStatement(test, then, otherwise);
        var body = Block(statement);
        var graph = FlowGraphBuilder.Build(body);

        Shows(Along(graph, 0),
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Run, moving), (Kind.Bind, moving), (Kind.End, test),
            (Kind.Leave, then), (Kind.End, statement), (Kind.Leave, body));
        Shows(Along(graph, 1),
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.End, test), (Kind.End, statement),
            (Kind.Leave, otherwise), (Kind.End, statement), (Kind.Leave, body));
    }

    [Fact]
    public void AnOwnedPatternRunsAfterItsRefinementHoldsAndNotWhereItFails()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("x"));
        var bound = Literal(f.Int32, 0L);
        var refinement = new ComparisonPattern(Node(), f.Int32, ComparisonKind.GreaterThan, bound);
        var moving = new TypeTestPattern(Node(), f.Int32, f.Local("n", f.Int32), refinement: refinement) { MovesScrutinee = true };
        var test = new IsPatternExpression(Node(), scrutinee, moving, f.Boolean);
        var graph = FlowGraphBuilder.Build(test);

        Shows(Along(graph, 0, 0),
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Evaluate, bound), (Kind.Run, moving), (Kind.Bind, moving), (Kind.End, test));
        Shows(Along(graph, 0, 1),
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Evaluate, bound), (Kind.End, test));
    }

    [Fact]
    public void AnOwnedPatternInASwitchArmRunsOnlyWhereTheArmIsChosen()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("x"));
        var moving = Moving(f.Local("n"));
        var one = Literal(f.Int32, 1L);
        var two = Literal(f.Int32, 2L);
        var chosen = new SwitchArm(Node(), moving, null, one);
        var fallback = new SwitchArm(Node(), new CatchAllPattern(Node(), f.Token, null), null, two);
        var choice = new SwitchExpression(Node(), scrutinee, [chosen, fallback], f.Int32);
        var graph = FlowGraphBuilder.Build(choice);

        Shows(Along(graph, 0),
            (Kind.Evaluate, scrutinee), (Kind.Run, chosen), (Kind.Run, moving), (Kind.Bind, moving), (Kind.Match, chosen),
            (Kind.Evaluate, one), (Kind.End, chosen), (Kind.End, choice));
        Shows(Along(graph, 1),
            (Kind.Evaluate, scrutinee), (Kind.Run, chosen), (Kind.End, chosen),
            (Kind.Run, fallback), (Kind.Evaluate, two), (Kind.End, fallback), (Kind.End, choice));
    }

    [Fact]
    public void AnOwnedTupleElementRunsAsItsPositionAndThenAsTheMoveBeforeItsBind()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("pair"));
        var moving = Moving(f.Local("n"));
        var pair = f.Model.Interner.GetOrCreateTupleType([f.Token, f.Token]);
        var tuple = new TuplePattern(Node(), [moving, new CatchAllPattern(Node(), f.Token, null)], pair, null, null);
        var test = new IsPatternExpression(Node(), scrutinee, tuple, f.Boolean);
        var steps = Along(FlowGraphBuilder.Build(test), 0);
        var elements = steps.Select(step => step.Node).OfType<TupleElement>().ToList();

        Assert.Equal([new TupleElement(tuple, 0), new TupleElement(tuple, 1)], elements);
        Shows(steps,
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Run, elements[0]), (Kind.Run, moving), (Kind.Bind, moving),
            (Kind.Run, elements[1]), (Kind.End, test));
    }

    private TypeTestPattern Moving(LocalVariable binding)
    {
        return new TypeTestPattern(Node(), f.Token, binding) { MovesScrutinee = true };
    }
}