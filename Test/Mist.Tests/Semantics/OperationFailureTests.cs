using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class OperationFailureTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void CoalescingFollowsEitherPendingOperandButOnlyTheLeftThroughAFailedSlot(
        bool reportedLeft, bool failedSlot, bool prior)
    {
        var node = HandBuiltModel.Node();
        var reported = new ErrorExpression(node);
        var pending = new ErrorExpression(node, deferredDiagnostic: Fallback());
        var element = HandBuiltModel.Class("Element");
        var result = new TupleType([element, failedSlot ? ErrorType.Instance : element]);
        var coalesce = new CoalesceExpression(node, reportedLeft ? reported : pending, reportedLeft ? pending : reported, result);

        Assert.Equal(prior, PriorFailure.Of(coalesce));
        Assert.True(FailureDependency.NeedsAnalysis(coalesce));
        Assert.Equal([coalesce.Left, coalesce.Right], FailureDependency.Inputs(coalesce));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ReplaceDoesNotDeferTheOldValueForEitherOperand()
    {
        var node = HandBuiltModel.Node();
        var slot = new ErrorExpression(node, deferredDiagnostic: Fallback());
        var replacement = new ErrorExpression(node, [new ErrorExpression(node, deferredDiagnostic: Fallback())]);
        var replace = new ReplaceExpression(node, slot, replacement, ErrorType.Instance);

        Assert.False(PriorFailure.Of(replace));
        Assert.False(FailureDependency.NeedsAnalysis(replace));
        Assert.Empty(FailureDependency.Inputs(replace));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void ARepeatedSpreadReadCarriesPriorFailureWithoutRevisitingTheSource(bool reported)
    {
        var node = HandBuiltModel.Node();
        var operand = new ErrorExpression(node, deferredDiagnostic: reported ? null : Fallback());
        var source = new SpreadSourceExpression(node, operand);
        var read = new SpreadSourceReadExpression(node, source);

        Assert.Equal(reported, PriorFailure.Of(read));
        Assert.Equal(!reported, FailureDependency.NeedsAnalysis(source));
        Assert.False(FailureDependency.NeedsAnalysis(read));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AReportedOperandTakesPrecedenceOverAnOperatorsPendingDecision(bool reported)
    {
        var node = HandBuiltModel.Node();
        Expression operand = reported ? new ErrorExpression(node) : new UnresolvedExpression(node);
        var unary = new UnaryExpression(node, UnaryOperatorKind.Negate, operand, ErrorType.Instance);
        var diagnostics = new DiagnosticBag(PipelineStage.SemanticModelConstruction);
        var fallback = Fallback();

        var error = OverloadFailure.Retain([unary], node, diagnostics, () => diagnostics.Replay(fallback));

        Assert.Empty(diagnostics.Admitted);
        Assert.Same(reported ? null : fallback, error.DeferredDiagnostic);
        Assert.Equal(reported, error.IsReported);
    }

    private static Diagnostic Fallback()
    {
        return DiagnosticFixtures.Occurrence("MIST0390", DiagnosticSeverity.Error,
            PipelineStage.SemanticModelConstruction, "No matching overload.", compilationUnitPath: "hand-built.mist");
    }
}