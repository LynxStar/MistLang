using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowOrderTests
{
    private readonly ClassType type = Class("Item");

    private static FlowContent View(object root)
    {
        return new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(root));
    }

    [Fact]
    public void EagerConversionsBelongToTheirOccurrenceEvenWhenTheOperandRepeats()
    {
        var source = Literal(type);
        var other = Class("Other");
        var pair = new TupleLiteralExpression(Node(), [source, source], [null, null], new TupleType([other, type]));
        var binary = new BinaryExpression(Node(), source, BinaryOperatorKind.Add, source, type) { ParameterTypes = [type, other] };
        Assert.Equal([other, type], View(pair).Of(pair).Operands.Select(input => input.Target));
        Assert.Equal([type, other], View(binary).Of(binary).Operands.Select(input => input.Target));
    }

    [Fact]
    public void FormattingFinishesEachHoleBeforeReadingTheNext()
    {
        var first = Literal(type);
        var last = Literal(type);
        var text = new InterpolatedStringText("between");
        var line = new InterpolatedStringExpression(Node(), [new InterpolatedStringHole(first), text, new InterpolatedStringHole(last)], type);
        var order = View(line).Of(line).Operands;
        Assert.Equal([OperandUse.Format, OperandUse.Text, OperandUse.Format], order.Select(action => action.Use));
        Assert.Equal([first, text, last], order.Select(action => action.Source));
    }

    [Fact]
    public void ArrayStoresFollowAllocationAndCompleteBeforeTheNextInput()
    {
        var first = Literal(type);
        var last = Literal(type);
        var array = new ArrayLiteralExpression(Node(), type, [first, last], type);
        var order = View(array).Of(array).Operands;
        Assert.Equal<OperandAction>([new OperandAction(OperandUse.Allocate, array), new(OperandUse.StoreElement, first, type, 0),
            new(OperandUse.StoreElement, last, type, 1)], order);
        var sized = new ArrayCreationExpression(Node(), type, first, type);
        Assert.Equal([OperandUse.Read, OperandUse.Allocate], View(sized).Of(sized).Operands.Select(action => action.Use));
    }

    [Fact]
    public void LogicalEdgesChooseOnlyOneRightRead()
    {
        var left = Literal(type);
        var right = Literal(type);
        var both = new BinaryExpression(Node(), left, BinaryOperatorKind.LogicalAnd, right, type);
        var either = new BinaryExpression(Node(), left, BinaryOperatorKind.LogicalOr, right, type);
        Assert.Equal(new GuardedValue(left, GuardResult.Read, GuardResult.False, right), View(both).Of(both).Choice);
        Assert.Equal(new GuardedValue(left, GuardResult.True, GuardResult.Read, right), View(either).Of(either).Choice);
    }

    [Fact]
    public void PresenceOpensThePayloadAndAbsenceChoosesTheFallbackOrSkipsTheCall()
    {
        var left = Literal(type);
        var right = Literal(type);
        var fallback = new CoalesceExpression(Node(), left, right, type);
        var member = new MemberAccessExpression(Node(), left, "Read", type, isConditional: true);
        var call = new InvocationExpression(Node(), member, [right], type, null, [type]);
        Assert.Equal(new GuardedValue(left, GuardResult.Payload, GuardResult.Read, right), View(fallback).Of(fallback).Choice);
        Assert.Equal(new GuardedValue(left, GuardResult.Access, GuardResult.Absent), View(call).Of(call).Choice);
    }

    [Fact]
    public void CapturesRunOnceInSourceOrderBeforeInstallationInSlotOrder()
    {
        var first = new SlotCapture("first", type, type, Literal(type), 0);
        var last = new SlotCapture("last", type, type, Literal(type), 1);
        var a = new TypeParameter("A", 0, new Scope(null), type) { IsDependent = true };
        var b = new TypeParameter("B", 1, new Scope(null), type) { IsDependent = true };
        type.TypeParametersList.AddRange([a, b]);
        var target = new ConstructedType(type, [last.Value, first.Value]);
        var creation = new NewExpression(Node(), target, [], null, [], []) { Captures = [first, last] };
        var actions = View(creation).Of(creation).Construction;
        Assert.Equal([ConstructionPhase.Capture, ConstructionPhase.Capture, ConstructionPhase.Construct,
            ConstructionPhase.Install, ConstructionPhase.Install], actions.Select(action => action.Phase));
        Assert.Equal([first, last, creation, a, b], actions.Select(action => action.Site));
        Assert.Same(last.Value, actions[3].Argument);
        Assert.Same(first.Value, actions[4].Argument);
    }

    [Fact]
    public void AForwardedSlotCanBecomeConstantInOneReading()
    {
        var slot = new TypeParameter("N", 0, new Scope(null), type) { IsDependent = true };
        var value = new LiftedType(type, 5L);
        var graph = FlowGraphBuilder.Build(Block());
        var open = new FlowContent(CloneDerivation.Empty, graph);
        var closed = new FlowContent(CloneDerivation.Empty, graph, TypeSubstitution.Empty.With(slot, value));
        Assert.True(open.ValueOf(slot).OnReceiver);
        Assert.Same(value, closed.ValueOf(slot).Constant);
        Assert.Null(open.ValueOf(slot).Constant);
    }

    [Fact]
    public void ConstructionNamesEntryOccurrencesAndDelegationPrecedesTheBody()
    {
        var first = new ObjectInitializerAssignment(Node(), "A", Literal(type), type);
        var second = new ObjectInitializerAssignment(Node(), "B", Literal(type), type);
        var creation = new NewExpression(Node(), type, [], null, [first, second], []);
        var view = View(creation);
        Assert.Equal([creation, first, second], view.Of(creation).Construction.Select(action => action.Site));
        Assert.Empty(new FlowStep(FlowStepKind.Evaluate, creation).Content(view).Construction);
        var chain = new Constructor("Item", type, [], default) { ChainKind = ConstructorChainKind.This };
        Assert.Equal([ConstructionPhase.Sibling, ConstructionPhase.Body], view.Of(chain).Construction.Select(action => action.Phase));
        var zero = new DefaultExpression(Node(), Struct("Cell"));
        Assert.Equal(ConstructionPhase.Zero, Assert.Single(view.Of(zero).Construction).Phase);
    }

    [Fact]
    public void BreakLeavesTheInnerRoundAndReturnLeavesTheWholeGraph()
    {
        var stop = new BreakStatement();
        var leave = new ReturnStatement(null, null);
        var inner = new WhileStatement(Literal(type), Block(stop));
        var initial = new ExpressionStatement(Literal(type));
        var iterator = Literal(type);
        var outer = new ForStatement(initial, Literal(type), iterator, Block(inner, leave));
        var graph = FlowGraphBuilder.Build(outer);
        var view = new FlowContent(CloneDerivation.Empty, graph);
        Assert.Same(inner, view.ExitOf(stop)!.Loop);
        Assert.NotSame(graph.Exit, view.ExitOf(stop)!.Target);
        Assert.Same(graph.Exit, view.ExitOf(leave)!.Target);
        Assert.Equal([initial, outer.Condition, outer.Body, iterator], view.Of(outer).Round.Select(action => action.Site));
        Assert.Equal([RoundPhase.Test, RoundPhase.Body], view.Of(inner).Round.Select(action => action.Phase));
    }

    [Fact]
    public void CollectionIsObtainedOnceAndCurrentIsOnTheSuccessfulMoveEdge()
    {
        var item = new LocalVariable("item", type);
        var drop = new Method("Drop", type, [], default) { DeclaringType = type };
        type.MethodsList.Add(drop);
        var each = new ForEachStatement(item, Literal(type), Block(new BreakStatement()))
        {
            GetEnumerator = new Method("GetEnumerator", type, [], default),
            MoveNext = new Method("MoveNext", type, [], default),
            Current = new Property("Current", type, default) { Getter = new() },
        };
        var graph = FlowGraphBuilder.Build(each);
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var order = view.Of(each).Round;
        Assert.Equal([RoundPhase.Collect, RoundPhase.Move, RoundPhase.Current, RoundPhase.Body, RoundPhase.End], order.Select(action => action.Phase));
        Assert.Same(drop, order[^1].Member!.Member);
        var exits = graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.End && step.Node == each).ToList();
        Assert.Equal(2, exits.Count);
        Assert.All(exits, exit => Assert.Same(order[^1].Member, Assert.Single(exit.Content(view).Runs)));
        Assert.Equal([each.GetEnumerator, each.MoveNext, each.Current], order.Take(3).Select(action => action.Member!.Member));
        Assert.Same(item, order[2].Site);
    }

    [Fact]
    public void OnlyTheMatchingPathBindsTheProjectedPayload()
    {
        var subject = Literal(type);
        var variable = new LocalVariable("child", type);
        var child = new TypeTestPattern(Node(), type, variable);
        var tuple = new TuplePattern(Node(), [child], type, null, null);
        var graph = FlowGraphBuilder.Build(new IsPatternExpression(Node(), subject, tuple, type));
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var optional = new UnionType([type, new HandBuiltModel().Type("Void")]);
        var success = view.Success(child, optional);
        Assert.Equal(SubjectTest.Present, success.Test);
        Assert.Same(type, success.Opens);
        Assert.Equal(new SubjectPath(subject, 0), success.Path);
        var edge = Assert.Single(graph.Blocks.SelectMany(block => block.Steps), step => step.Kind == FlowStepKind.Bind);
        Assert.Same(Assert.Single(edge.Content(view).Writes), success.Binding);
        Assert.Equal(WriteCondition.Match, success.Binding!.Condition);
        Assert.Same(variable, success.Binding.Destination.Root.Binding);
    }

    [Fact]
    public void UnionTestOpensOnlyTheNamedConstituent()
    {
        var other = Class("Other");
        var union = new UnionType([type, other]);
        var typed = new TypeTestPattern(Node(), type, null, type);
        var view = View(new IsPatternExpression(Node(), Literal(union), typed, type));
        var success = view.Success(typed, union);
        Assert.Equal(SubjectTest.Constituent, success.Test);
        Assert.Same(type, success.Opens);
        Assert.Null(success.Binding);
    }

    [Fact]
    public void AFunctionCapturesItsReceiverBeforeAnyForwardedInputIsAvailable()
    {
        var receiver = Literal(type);
        var method = new Method("Use", type, [new Parameter("x", type)], default);
        var reference = new FunctionReferenceExpression(Node(), receiver, method, new FunctionType([type], type));
        var plan = View(reference).Of(reference).Activation!;
        Assert.Same(receiver, plan.Capture.Source);
        Assert.Equal(CallPhase.Receiver, Assert.Single(plan.Creation).Phase);
        Assert.Same(method, plan.Invocation!.Member);
        Assert.Equal([CallPhase.Arguments, CallPhase.Read, CallPhase.Transfer, CallPhase.Invoke],
            plan.Invocation.Order.Select(action => action.Phase));
    }

    [Fact]
    public void NestedBodiesAndTaskLiftsNameTheirOwnWork()
    {
        var value = Literal(type);
        var lambda = new LambdaExpression(Node(), [], value, null, false, new FunctionType([], type));
        var graph = FlowGraphBuilder.Build(lambda);
        var content = new FlowContent(CloneDerivation.Empty, graph);
        var activation = content.Of(lambda).Activation!;
        Assert.Same(graph.Nested[lambda], content.Nested(lambda));
        Assert.Same(value, activation.Body);
        var start = new AsyncExpression(Node(), value, type, true);
        var task = new AsyncExpression(Node(), value, type, false);
        Assert.Equal(new FlowActivation(ActivationKind.Start, value), View(start).Of(start).Activation);
        Assert.Equal(new FlowActivation(ActivationKind.ExistingTask, value), View(task).Of(task).Activation);
    }

    [Fact]
    public void OptionalFormattingOpensOnlyThePresentValue()
    {
        var operand = Literal(new UnionType([type, new HandBuiltModel().Type("Void")]));
        var view = View(operand);
        Assert.Equal(new GuardedValue(operand, GuardResult.Format, GuardResult.AbsentText), view.Formatting(operand));
        Assert.Null(view.Formatting(Literal(type)));
    }

    [Fact]
    public void AStatedArgumentCaptureNamesTheReadThatAlreadyEvaluatesIt()
    {
        var source = Literal(type);
        var capture = new SlotCapture("N", type, type, source, 0);
        var method = new Method("Use", type, [new Parameter("value", type)], new MemberModifiers { IsStatic = true });
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [source], type, method, [type])
        {
            Captures = [capture],
        };
        var order = Assert.Single(View(call).Of(call).Runs).Order;
        Assert.Equal([CallPhase.Arguments, CallPhase.Read, CallPhase.Capture, CallPhase.Transfer, CallPhase.Invoke],
            order.Select(action => action.Phase));
        Assert.Equal(order[1].Index, order[2].Index);
        Assert.Null(FlowContent.CarrierSlot(capture));
    }
}