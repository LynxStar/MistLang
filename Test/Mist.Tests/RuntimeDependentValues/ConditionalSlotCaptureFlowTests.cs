using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class ConditionalSlotCaptureFlowTests
{
    [Fact]
    public void AConditionalCallDeclaresItsWrittenAndInferredSlotsOnlyWhenTheReceiverIsPresent()
    {
        var slots = new HandBuiltSlots();
        var written = slots.Capture(new LocalVariable("n", slots.Int));
        var inferred = slots.Capture(new LocalVariable("m", slots.Int));
        var built = slots.Refinements.Built;
        var optional = built.Interner.GetOrCreateUnionType([HandBuiltModel.Class("Target"), built.Type("Void")]);
        var receiver = HandBuiltRefinements.Local(optional, "receiver");
        var member = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Read", slots.Int, isConditional: true);
        var call = new InvocationExpression(HandBuiltModel.Node(), member, [inferred.Initializer], slots.Int, null, [slots.Int])
        {
            Captures = [written, inferred],
        };

        var graph = FlowGraphBuilder.Build(call);
        var present = Assert.Single(graph.Blocks, block =>
            block.Steps.Any(step => step is { Kind: FlowStepKind.AssumePresence, Holds: true } && ReferenceEquals(step.Node, receiver)));
        var absent = Assert.Single(graph.Blocks, block =>
            block.Steps.Any(step => step is { Kind: FlowStepKind.AssumePresence, Holds: false } && ReferenceEquals(step.Node, receiver)));

        Assert.Equal(
            [(FlowStepKind.Evaluate, written.Initializer), (FlowStepKind.Declare, written.Declaration),
                (FlowStepKind.Evaluate, inferred.Initializer), (FlowStepKind.Declare, inferred.Declaration), (FlowStepKind.Evaluate, call)],
            present.Steps.Skip(2).Select(step => (step.Kind, step.Node)));
        Assert.DoesNotContain(absent.Steps, step => step.Kind is FlowStepKind.Declare or FlowStepKind.Evaluate);
    }
}