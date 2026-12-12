using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class FailureDependencyWrappedInputTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AUnaryOperatorNeedingItsOwnDecisionDefersFailure(bool invalidOperator)
    {
        var f = new HandBuiltModel();
        var operand = new LocalReferenceExpression(HandBuiltModel.Node(10),
            new LocalVariable("value", f.Type(invalidOperator ? "Int32" : "Boolean")));
        var unary = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, operand,
            invalidOperator ? ErrorType.Instance : operand.Type);

        Assert.False(FailureDependency.NeedsAnalysis(operand));
        Assert.Equal(invalidOperator, FailureDependency.NeedsAnalysis(unary));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AsyncLiftPreservesTheFailedCallsPendingDecision(bool pending)
    {
        var f = new HandBuiltModel();
        var operand = FailedCall(f, pending);
        var task = new ConstructedType(f.Type("Task<>"), [operand.Type]);
        var lift = new AsyncExpression(HandBuiltModel.Node(), operand, task, isLift: true);

        Assert.Same(operand, Assert.Single(FailureDependency.Inputs(lift)));
        Assert.Equal(pending, FailureDependency.NeedsAnalysis(lift));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnexpandedSpreadPreservesTheFailedCallsPendingDecision(bool pending)
    {
        var operand = FailedCall(new HandBuiltModel(), pending);
        var spread = new SpreadExpression(HandBuiltModel.Node(), operand, operand.Type);

        Assert.Same(operand, Assert.Single(FailureDependency.Inputs(spread)));
        Assert.Equal(pending, FailureDependency.NeedsAnalysis(spread));
    }

    private static ErrorExpression FailedCall(HandBuiltModel f, bool pending)
    {
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(20),
            new LocalVariable("value", pending ? UnknownType.Instance : f.Type("Int32")));
        var argument = new MemberAccessExpression(HandBuiltModel.Node(30), receiver, "Missing",
            ErrorType.Instance, member: new NotFoundResult(), isFailed: !pending);
        var fallback = pending
            ? DiagnosticFixtures.Occurrence("MIST0390", DiagnosticSeverity.Error,
                PipelineStage.SemanticModelConstruction, "No matching overload.", default, "hand-built.mist", null)
            : null;
        return new ErrorExpression(HandBuiltModel.Node(10), [argument], fallback);
    }
}