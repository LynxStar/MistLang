using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ResultFlowTests
{
    private readonly ResultModel shapes = new();

    [Fact]
    public void PropagationEvaluatesOnceAndTheFailurePathLeavesAllScopesBeforeReturning()
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var operand = new InvocationExpression(Node(), Literal(shapes.Integer), [], result, null, null);
        var propagation = shapes.Propagate(operand, result);
        var later = Literal(shapes.Integer, 5L);
        var inner = Block(new ExpressionStatement(propagation), new ExpressionStatement(later));
        var outer = Block(inner);
        var graph = FlowGraphBuilder.Build(outer);
        var steps = graph.Blocks.SelectMany(block => block.Steps).ToList();
        _ = Assert.Single(steps, step => ReferenceEquals(step.Node, operand));
        var failure = graph.Blocks.Single(block => block.Steps.Any(step => ReferenceEquals(step.Node, propagation.FailureReturn)));
        Assert.Equal([inner, outer], failure.Steps.Where(step => step.Kind == FlowStepKind.Leave).Select(step => step.Node));
        Assert.DoesNotContain(Reachable(failure).SelectMany(block => block.Steps), step => ReferenceEquals(step.Node, later));
    }

    [Fact]
    public void ACorrelationWithoutProofIsRefusedByAnalysis()
    {
        var inspection = shapes.Inspection(shapes.Integer, shapes.Text);
        var pattern = new TuplePattern(Node(), [], inspection, null, null) { CorrelatedInput = inspection };
        var expression = new IsPatternExpression(Node(), Literal(inspection), pattern, shapes.Boolean);
        var findings = shapes.Built.Analyze(new ResultAnalyzer(), expression);
        Assert.Contains(findings, finding => finding.Number == Mist.Common.Diagnostics.ProgramAnalysisDiagnostics.TupleCorrelationUnproven.Number);
    }

    [Fact]
    public void AProvenErrorCannotBecomeIdentityThroughACopyButReassignmentInvalidatesThatFact()
    {
        var error = new LocalVariable("error", shapes.Text) { IsKnownResultError = true };
        var copy = new LocalVariable("copy", shapes.Text);
        var bind = new CatchAllPattern(Node(), shapes.Text, error);
        var known = new IsPatternExpression(Node(), Literal(shapes.Text, "failure"), bind, shapes.Boolean);
        var copied = new LocalDeclarationStatement(copy, new LocalReferenceExpression(Node(), error));
        var first = new ResultIdentityExpression(Node(3), new LocalReferenceExpression(Node(3), copy));
        var assigned = new AssignmentExpression(Node(), new LocalReferenceExpression(Node(), copy), Literal(shapes.Text, "plain"), shapes.Text);
        var second = new ResultIdentityExpression(Node(4), new LocalReferenceExpression(Node(4), copy));
        var body = Block(new IfStatement(known, Block(copied, new ExpressionStatement(first), new ExpressionStatement(assigned), new ExpressionStatement(second)), null));
        var findings = shapes.Built.Analyze(new ResultAnalyzer(), body);
        var finding = Assert.Single(findings);
        Assert.Equal(Mist.Common.Diagnostics.ProgramAnalysisDiagnostics.ResultErrorIsNotIdentity.Number, finding.Number);
    }

    [Theory]
    [InlineData("taken")]
    [InlineData("replaced")]
    public void AProvenErrorMovedOutByAnExchangeIsStillAnErrorWhereItLandsAndNotWhereItLeft(string form)
    {
        var error = new LocalVariable("error", shapes.Text) { IsKnownResultError = true };
        var landed = new LocalVariable("landed", shapes.Text);
        var known = new IsPatternExpression(Node(), Literal(shapes.Text, "failure"), new CatchAllPattern(Node(), shapes.Text, error), shapes.Boolean);
        var moved = new ReplaceExpression(
            Node(), new LocalReferenceExpression(Node(), error),
            form == "taken" ? new DefaultExpression(Node(), shapes.Text) : Literal(shapes.Text, "plain"), shapes.Text, isTake: form == "taken");
        var landedIdentity = new ResultIdentityExpression(Node(3), new LocalReferenceExpression(Node(3), landed));
        var leftIdentity = new ResultIdentityExpression(Node(4), new LocalReferenceExpression(Node(4), error));
        var body = Block(new IfStatement(known, Block(
            new LocalDeclarationStatement(landed, moved), new ExpressionStatement(landedIdentity), new ExpressionStatement(leftIdentity)), null));

        var finding = Assert.Single(shapes.Built.Analyze(new ResultAnalyzer(), body));

        Assert.Equal(Mist.Common.Diagnostics.ProgramAnalysisDiagnostics.ResultErrorIsNotIdentity.Number, finding.Number);
        Assert.Equal(4, finding.Position().Start.Column);
    }

    [Fact]
    public void AnOwnedFailureReturnKeepsTheEvaluatedCarriersProvenance()
    {
        var resource = Class("OwnedError");
        var result = shapes.Result(shapes.Integer, resource);
        var source = new LocalVariable("source", result) { Ownership = OwnershipKind.Owned };
        var propagation = shapes.Propagate(new LocalReferenceExpression(Node(), source), result);
        var body = Block(new LocalDeclarationStatement(source, Literal(result)));
        var origins = new Origins(body, null, ScopeKind.Readonly);
        Assert.True(OwnershipAnalyzer.YieldsOwned(propagation.FailureReturn.Value!, null, origins));
    }

    private static IEnumerable<FlowBlock> Reachable(FlowBlock start)
    {
        var pending = new Stack<FlowBlock>();
        var seen = new HashSet<FlowBlock>();
        pending.Push(start);
        while(pending.TryPop(out var block))
        {
            if(!seen.Add(block))
            {
                continue;
            }

            yield return block;
            foreach(var next in block.Successors)
            {
                pending.Push(next);
            }
        }
    }
}