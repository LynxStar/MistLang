using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class SlotCaptureFlowTests
{
    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void TheWalkerYieldsACapturesInitializerUnderTheNodeThatWroteTheType()
    {
        var n = new LocalVariable("n", slots.ZeroOrPositive);
        var written = slots.Capture(n);
        var source = HandBuiltRefinements.Local(slots.ArrayOf(written.Value), "a");
        var declaration = HandBuiltSlots.Declare(new LocalVariable("b", source.Type), source, written);
        var test = new TypeTestPattern(HandBuiltModel.Node(), source.Type, null) { Captures = [written] };
        var creation = slots.Create(written);

        var callee = HandBuiltRefinements.Local(slots.Int, "callee");
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [source], slots.Int, null, null) { Captures = [written] };
        var cast = new CastExpression(HandBuiltModel.Node(), source, source.Type, [], source.Type) { Captures = [written] };
        var tested = new AsExpression(HandBuiltModel.Node(), source, source.Type, AsConversionKind.Identity, null, source.Type) { Captures = [written] };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), callee, "Capacity", slots.Int) { Captures = [written] };

        Assert.Equal([written.Initializer, source], BodyWalker.ChildrenOf(declaration));
        Assert.Equal([written.Initializer], BodyWalker.ChildrenOf(test));
        Assert.Equal([written.Initializer], BodyWalker.ChildrenOf(creation));
        Assert.Equal([written.Initializer, callee, source], BodyWalker.ChildrenOf(call));
        Assert.Equal([written.Initializer, source], BodyWalker.ChildrenOf(cast));
        Assert.Equal([written.Initializer, source], BodyWalker.ChildrenOf(tested));
        Assert.Equal([written.Initializer, callee], BodyWalker.ChildrenOf(read));
    }

    [Fact]
    public void ACaptureIsDeclaredOnceBeforeTheOperandsOfItsNode()
    {
        var n = new LocalVariable("n", slots.ZeroOrPositive);
        var written = slots.Capture(n);
        var source = HandBuiltRefinements.Local(slots.ArrayOf(written.Value), "a");
        var declaration = HandBuiltSlots.Declare(new LocalVariable("b", source.Type), source, written);
        var creation = slots.Create(slots.Capture(n));

        var typed = FlowGraphBuilder.Build(HandBuiltModel.Block(declaration)).Blocks.SelectMany(block => block.Steps).ToList();
        var created = FlowGraphBuilder.Build(creation).Blocks.SelectMany(block => block.Steps).ToList();

        Assert.Equal(
            [(FlowStepKind.Evaluate, written.Initializer), (FlowStepKind.Declare, written.Declaration), (FlowStepKind.Evaluate, source), (FlowStepKind.Declare, declaration)],
            typed.Take(4).Select(step => (step.Kind, step.Node)));
        Assert.Equal(written, typed[1].Variable);
        Assert.Equal(
            [(FlowStepKind.Evaluate, creation.Size), (FlowStepKind.Declare, creation.Captures[0].Declaration), (FlowStepKind.Evaluate, creation), (FlowStepKind.End, creation)],
            created.Select(step => (step.Kind, step.Node)));
    }

    [Fact]
    public void AFieldReadThroughAStructLocalDeclaresItsCapturesBeforeTheLocal()
    {
        var holder = HandBuiltModel.Struct("Holder");
        var field = new Field("f", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = holder };
        var owned = slots.Capture(new LocalVariable("n", slots.ZeroOrPositive));
        var receiver = HandBuiltRefinements.Local(holder, "r");
        var read = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "f", slots.Int, member: new FieldResult(field, holder, [])) { Captures = [owned] };

        var steps = FlowGraphBuilder.Build(read).Blocks.SelectMany(block => block.Steps).ToList();

        Assert.Equal(
            [(FlowStepKind.Evaluate, owned.Initializer), (FlowStepKind.Declare, owned.Declaration), (FlowStepKind.Evaluate, receiver), (FlowStepKind.Evaluate, read)],
            steps.Take(4).Select(step => (step.Kind, step.Node)));
        Assert.True(steps[2].IsStorageReceiver);
    }

    [Fact]
    public void TheWalkerYieldsTheCapturesOfEveryOtherBodySiteAheadOfItsOperands()
    {
        var n = new LocalVariable("n", slots.ZeroOrPositive);
        var written = slots.Capture(n);
        var length = slots.Capture(n);
        var source = HandBuiltRefinements.Local(slots.ArrayOf(written.Value), "a");
        var body = HandBuiltModel.Block();
        var loop = new ForEachStatement(new LocalVariable("x", slots.Int), source, body) { Captures = [written] };
        var deconstruction = new TupleDeconstructionStatement([new LocalVariable("x", slots.Int)], source) { Captures = [written] };
        var ambient = new WithBlockStatement(source, body, keyType: source.Type) { Captures = [written] };
        var defaulted = new DefaultExpression(HandBuiltModel.Node(), source.Type) { Captures = [written] };
        var array = new ArrayCreationExpression(HandBuiltModel.Node(), source.Type, length.Initializer, slots.ArrayOf(length.Value)) { Captures = [written, length] };
        var method = new Method("First", slots.Int, [], new MemberModifiers());
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(), source, method, slots.Int) { Captures = [written] };

        Assert.Equal([written.Initializer, source, body], BodyWalker.ChildrenOf(loop));
        Assert.Equal([written.Initializer, source], BodyWalker.ChildrenOf(deconstruction));
        Assert.Equal([written.Initializer, source, body], BodyWalker.ChildrenOf(ambient));
        Assert.Equal([written.Initializer], BodyWalker.ChildrenOf(defaulted));
        Assert.Equal([written.Initializer, length.Initializer], BodyWalker.ChildrenOf(array));
        Assert.Equal([written.Initializer, source], BodyWalker.ChildrenOf(reference));
    }

    [Theory]
    [InlineData("foreach")]
    [InlineData("deconstruction")]
    [InlineData("with")]
    public void AStatementThatWritesATypeDeclaresItsCapturesBeforeItsOwnOperand(string site)
    {
        var written = slots.Capture(new LocalVariable("n", slots.ZeroOrPositive));
        var source = HandBuiltRefinements.Local(slots.ArrayOf(slots.Literal(2)), "a");
        IReadOnlyList<SlotCapture> captures = [written];
        Statement statement = site switch
        {
            "foreach" => new ForEachStatement(new LocalVariable("x", slots.Int), source, HandBuiltModel.Block()) { Captures = captures },
            "deconstruction" => new TupleDeconstructionStatement([new LocalVariable("x", slots.Int)], source) { Captures = captures },
            _ => new WithBlockStatement(source, HandBuiltModel.Block(), keyType: source.Type) { Captures = captures },
        };

        var steps = FlowGraphBuilder.Build(HandBuiltModel.Block(statement)).Blocks.SelectMany(block => block.Steps).ToList();

        Assert.Equal(
            [(FlowStepKind.Evaluate, written.Initializer), (FlowStepKind.Declare, written.Declaration), (FlowStepKind.Evaluate, source)],
            steps.Take(3).Select(step => (step.Kind, step.Node)));
    }
}