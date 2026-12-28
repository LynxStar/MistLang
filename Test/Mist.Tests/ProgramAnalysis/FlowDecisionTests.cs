using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowDecisionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AReadOnlyNeedsAssignmentOnPathsThatReachIt(bool firstReturns, bool secondReturns)
    {
        var x = Local(h.Int);
        var flag = Local(h.Bool);
        var branch = new IfStatement(flag,
            HandBuiltModel.Block(firstReturns ? new ReturnStatement(null, null) : Write(x)),
            HandBuiltModel.Block(secondReturns ? new ReturnStatement(null, null) : Write(x)));

        AssertAssigned(Declare(x), branch, Evaluate(x));
    }

    [Fact]
    public void AReadAfterAConstantReturnStillNeedsAssignment()
    {
        var x = Local(h.Int);
        var body = HandBuiltModel.Block(Declare(x), If(h.Literal(true), new ReturnStatement(null, null)), Evaluate(x));
        Assert.Equal("MIST0220", Assert.Single(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void AProducedLocalIsAssignedAtDeclarationAndAnUnresolvedReadHasNoLocalSlot()
    {
        var x = Local(h.Int);
        AssertAssigned(Give(x, h.Literal(1L)), Evaluate(x), Evaluate(new ErrorExpression(HandBuiltModel.Node())));
    }

    [Fact]
    public void ACopyReadsTheFirstLocalAfterAssignmentAndAssignsTheSecond()
    {
        var x = Local(h.Int, "x");
        var y = Local(h.Int, "y");
        AssertAssigned(Declare(x), Declare(y), Write(x), Evaluate(Assign(y, x)), Evaluate(y));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALoopReadCanUseAssignmentOnTheCurrentIterationOrAtBreak(bool exits)
    {
        var x = Local(h.Int);
        var flag = Local(h.Bool);
        if(exits)
        {
            AssertAssigned(Declare(x), new WhileStatement(h.Literal(true), HandBuiltModel.Block(Write(x), new BreakStatement())), Evaluate(x));
        }
        else
        {
            AssertAssigned(new WhileStatement(flag, HandBuiltModel.Block(Declare(x), Write(x), Evaluate(x), Evaluate(Assign(flag, h.Literal(false))))));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ABindingIsAssignedOnTheSuccessfulPatternPath(bool shortCircuit, bool copiesBinding)
    {
        var x = Local(h.Int, "x");
        var binding = Local(h.Int, "binding");
        var union = new UnionType([h.Int, h.String]);
        var mixed = Local(union, "mixed");
        var test = new IsPatternExpression(HandBuiltModel.Node(), mixed,
            new TypeTestPattern(HandBuiltModel.Node(), h.Int, binding.Local), h.Bool);
        var condition = shortCircuit ? h.And(Local(h.Bool), test) : test;
        if(copiesBinding || shortCircuit)
        {
            AssertAssigned(Declare(x), new IfStatement(condition,
                HandBuiltModel.Block(Evaluate(Assign(x, binding))), HandBuiltModel.Block(Write(x))), Evaluate(x));
        }
        else
        {
            AssertAssigned(If(condition, Evaluate(binding)));
        }
    }

    [Fact]
    public void IntroducedForeachAndForVariablesAndDeconstructionTargetsAreAssigned()
    {
        var item = Local(h.Int, "item");
        var i = Local(h.Int, "i");
        var a = Local(h.Int, "a");
        var b = Local(h.Int, "b");
        var pair = new TupleLiteralExpression(HandBuiltModel.Node(), [h.Literal(1L), h.Literal(2L)],
            [null, null], new TupleType([h.Int, h.Int]));
        AssertAssigned(
            new ForEachStatement(item.Local, h.Array(2L), HandBuiltModel.Block(Evaluate(item))),
            new ForStatement(Give(i, h.Literal(0L)), h.Binary(i, BinaryOperatorKind.LessThan, h.Literal(2L)),
                Assign(i, h.Binary(i, BinaryOperatorKind.Add, h.Literal(1L), h.Int)), HandBuiltModel.Block(Evaluate(i))),
            new TupleDeconstructionStatement([a.Local, b.Local], pair), Evaluate(a), Evaluate(b));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void NestedBodiesCanReadAssignedCapturesOrAssignBeforeReading(bool async, bool writesInside)
    {
        var x = Local(h.Int);
        var statements = writesInside ? new Statement[] { Write(x), Evaluate(x) } : [Evaluate(x)];
        var body = HandBuiltModel.Block(statements);
        Expression closure = async
            ? new AsyncBlockExpression(HandBuiltModel.Node(), body, h.Built.Type("Task"), false)
            : new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, h.Built.Interner.GetOrCreateFunctionType([], h.Int));
        var entry = writesInside ? new Statement[] { Declare(x) } : [Declare(x), Write(x)];
        AssertAssigned([.. entry, Evaluate(closure)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedReadsOfAnUnassignedLocalReportOnce(bool partialBranch)
    {
        var x = Local(h.Int);
        var entry = partialBranch ? new Statement[] { Declare(x), If(Local(h.Bool), Write(x)) } : [Declare(x)];
        var body = HandBuiltModel.Block([.. entry, Evaluate(x), Evaluate(Read(x.Local, 12))]);
        Assert.Equal("MIST0220", Assert.Single(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), body)).Number.Value);
    }

    private Statement Write(Expression target)
    {
        return Evaluate(Assign(target, h.Literal(1L)));
    }

    private static LocalDeclarationStatement Declare(LocalReferenceExpression local)
    {
        return new(local.Local, null);
    }

    private void AssertAssigned(params Statement[] statements)
    {
        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), HandBuiltModel.Block(statements)));
    }
}