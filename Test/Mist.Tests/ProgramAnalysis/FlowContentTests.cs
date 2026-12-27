using Mist.Generated;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowContentTests
{
    private readonly ClassType type = Class("Box");
    private readonly FlowContent content = new(CloneDerivation.Empty, FlowGraphBuilder.Build(Block()));

    [Theory]
    [InlineData("Success", true)]
    [InlineData("Failure", false)]
    public void ExplicitResultFactoriesSelectTheCaseEvenForOverlappingPayloads(string name, bool success)
    {
        var owner = new ClassType("Result<,>", "Standard", null, null, null);
        var result = new ConstructedType(owner, [type, type]);
        var method = new Method(name, result, [new Parameter("item", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var payload = Literal(type);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [payload], result, method, [type]);

        var wrap = Assert.IsType<ValueAction.Wrap>(content.Of(call).Value);

        Assert.Same(payload, wrap.Source);
        Assert.Equal(success, wrap.Success);
    }

    [Theory]
    [InlineData(0, OwnershipKind.Unrestricted)]
    [InlineData(3, OwnershipKind.Unrestricted)]
    [InlineData(0, OwnershipKind.Frozen)]
    public void BothDirectionsKeepTheRefOrFrozenSuffix(int width, OwnershipKind ownership)
    {
        var pack = new Parameter("middle", new TupleType([.. Enumerable.Repeat(type, width)])) { IsFlattened = true };
        var byRef = ownership == OwnershipKind.Unrestricted;
        var suffix = new Parameter("last", type, new ParameterModifier(false, byRef, ownership));
        var method = new Method("Use", type, [pack, suffix], default);
        var actual = new LocalReferenceExpression(Node(), new LocalVariable("owner", type));
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method),
            [.. Enumerable.Range(0, width).Select(i => Literal(type, i)), actual], type, method, [pack.Type, type])
        {
            WrittenRef = [.. Enumerable.Repeat(false, width), byRef],
        };
        var run = Assert.Single(content.Of(call).Runs);
        var binding = Assert.IsType<InputPack>(content.Pack(run));
        Assert.Same(pack, binding.Formal);
        Assert.Equal(0, binding.Ordinal);
        Assert.False(binding.Whole);
        Assert.Equal(width, Assert.IsType<TupleType>(binding.Type).ElementTypes.Count);
        var last = Assert.Single(run.For(suffix));
        Assert.Same(actual, last.Source);
        Assert.Equal(1, last.Ordinal);
        Assert.Equal(ownership, last.Formal!.Modifier.Ownership);
        Assert.Equal(byRef ? InputMode.Writable : InputMode.Value, last.Mode);
        Assert.Equal(byRef, last.WrittenRef);
        Assert.Same(last, run.Inputs[width]);
        Assert.Equal(Enumerable.Range(0, width), run.For(pack).Select(input => input.PackIndex!.Value));
        Assert.All(run.Inputs, input => Assert.Same(type, input.Target));
    }

    [Fact]
    public void APackValueAllocatesBeforeItsOrderedTypeObjects()
    {
        var pack = new TypeParameter("Items", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var reference = new TypeReferenceExpression(Node(), pack);
        var other = Class("Other");
        var closing = TypeSubstitution.ForParameters([pack], [new LiftedType(type, new TypePackValue([other, type]))]);
        var reading = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(reference), closing);

        var actions = reading.Of(reference).Operands;

        Assert.Equal([OperandUse.Allocate, OperandUse.StoreElement, OperandUse.StoreElement], actions.Select(action => action.Use));
        Assert.Same(other, Assert.IsType<ValueAction.TypeObject>(actions[1].Source).Referent);
        Assert.Same(type, Assert.IsType<ValueAction.TypeObject>(actions[2].Source).Referent);
    }

    [Fact]
    public void AForwardedPackReadsOnceAtEachWidthAndKeepsItsDeclaredIdentity()
    {
        var pack = new TypeParameter("Items", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var shape = new TupleType([new SpreadType(pack)]);
        var formal = new Parameter("items", shape) { IsFlattened = true };
        var suffix = new Parameter("end", type);
        var method = new Method("Pass", type, [formal, suffix], default);
        var spread = new SpreadExpression(Node(), Literal(shape), shape);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [spread, Literal(type)], type, method, [shape, type]);
        var graph = FlowGraphBuilder.Build(call);
        MemberRun closed(params IMistType[] elements)
        {
            var substitution = TypeSubstitution.ForParameters([pack], [new LiftedType(type, new TypePackValue(elements))]);
            return Assert.Single(new FlowContent(CloneDerivation.Empty, graph, substitution).Of(call).Runs);
        }

        var empty = closed();
        Assert.Empty(empty.For(formal));
        Assert.Equal(InputRole.EmptySpread, empty.Inputs[0].Role);
        var other = Class("Other");
        var two = closed(type, other);
        Assert.Equal([type, other], two.For(formal).Select(input => input.Target));
        Assert.Equal([0, 1], two.For(formal).Select(input => input.Projection!.Value));
        Assert.Equal(2, two.Order.Count(action => action.Phase == CallPhase.Read));
        Assert.Equal(3, two.Order.Count(action => action.Phase == CallPhase.Transfer));
        Assert.Same(suffix, two.Inputs[^1].Formal);
    }

    [Fact]
    public void ClosingALoanKeepsTheFormalAndChangesTransportWithoutChangingTheGraph()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var parameter = new Parameter("value", open, new ParameterModifier(false, false, OwnershipKind.Borrowed));
        var method = new Method("Use", open, [parameter], default);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [Literal(open)], open, method, [open]);
        var graph = FlowGraphBuilder.Build(call);
        var step = Assert.Single(graph.Blocks.SelectMany(block => block.Steps), step => step.Kind == FlowStepKind.Evaluate && step.Node == call);
        var before = new FlowContent(CloneDerivation.Empty, graph);
        var concrete = OwnedStruct("Item");
        var closed = new FlowContent(CloneDerivation.Empty, graph, TypeSubstitution.ForParameters([open], [concrete]));
        var input = Assert.Single(Assert.Single(step.Content(closed).Runs).Inputs);
        Assert.Same(concrete, input.Target);
        Assert.Same(parameter, input.Formal);
        Assert.Equal(InputMode.Lent, input.Mode);
        Assert.Equal(InputMode.Open, step.Content(before).Runs[0].Inputs[0].Mode);
        Assert.Same(closed.Of(call), step.Content(closed));
    }

    [Fact]
    public void EmptySpreadEvaluatesButOnlyADefaultTransfersAndTheCopyFollowsAllReads()
    {
        var copy = new CloneExpression(Node(), Literal(type));
        var spread = new SpreadExpression(Node(), Literal(type), type);
        var method = new Method("Use", type, [new Parameter("a", type), new Parameter("b", type) { HasNativeDefault = true }], default);
        var call = new InvocationExpression(Node(), new MemberAccessExpression(Node(), Literal(type), "Use", type), [copy], type, method, [type, type])
        {
            EmptySpreads = [new EmptySpread(1, spread)],
        };
        var run = Assert.Single(content.Of(call).Runs);
        Assert.Same(copy, run.Inputs[0].Copy);
        Assert.Equal([InputRole.Argument, InputRole.EmptySpread, InputRole.Default], run.Inputs.Select(input => input.Role));
        Assert.Equal([CallPhase.Receiver, CallPhase.Arguments, CallPhase.Read, CallPhase.Read, CallPhase.Transfer, CallPhase.Transfer, CallPhase.Invoke],
            run.Order.Select(action => action.Phase));
        Assert.Equal([-1, -1, 0, 1, 0, 2, -1], run.Order.Select(action => action.Index));
        var source = new SpreadSourceExpression(Node(), spread.Operand);
        Assert.Same(source, content.Of(new SpreadSourceReadExpression(Node(), source)).Source);
        Assert.Same(spread.Operand, content.Of(source).Source);
        Assert.Same(spread.Operand, content.Of(spread).Source);
    }

    [Fact]
    public void ConstructionAndEachInitializerHaveSeparateRunsOnOneReceiver()
    {
        var parameter = new Parameter("item", type);
        var constructor = new Constructor("Box", type, [parameter], default);
        var add = new Method("Add", type, [parameter], default);
        var value = Literal(type);
        var entry = new ObjectInitializerAssignment(Node(), null, value, type, add);
        var creation = new NewExpression(Node(), type, [Literal(type)], constructor, [entry], [type]);
        var graph = FlowGraphBuilder.Build(creation);
        var body = new FlowContent(CloneDerivation.Empty, graph);
        var runs = graph.Entry.Steps.SelectMany(step => step.Content(body).Runs).ToList();
        Assert.Equal([constructor, add], runs.Select(run => run.Member));
        Assert.All(runs, run => Assert.Same(creation, run.Receiver.Source));
        Assert.Same(value, Assert.Single(runs[1].For(parameter)).Source);
        var chain = new Constructor("Box", type, [], default) { ChainKind = ConstructorChainKind.This, ChainedConstructor = constructor };
        chain.ChainArgumentsList.Add(value);
        var delegation = Assert.Single(content.Of(chain).Runs);
        Assert.Equal(RunKind.Delegate, delegation.Kind);
        Assert.Same(value, Assert.Single(delegation.For(parameter)).Source);
    }

    [Fact]
    public void SelectedOperatorsConversionsAndExtensionGettersAreEdgesEvenWithoutBodies()
    {
        var value = Literal(type);
        var op = new Operator(OperatorKind.Plus, type, [new Parameter("a", type), new Parameter("b", type)], default);
        var unary = new Operator(OperatorKind.Minus, type, [new Parameter("a", type)], default);
        var cast = Conversion(type, type, type);
        var selection = new ConversionFunction(cast, type, type);
        var property = new Property("Value", type, default) { Getter = new() };
        var extension = new ExtensionPropertyAccessExpression(Node(), value, property, "Carrier", type);
        var binary = new BinaryExpression(Node(), value, BinaryOperatorKind.Add, Literal(type), type) { Operator = op };
        Assert.Same(op, content.Of(binary).Runs[0].Member);
        Assert.Same(unary, content.Of(new UnaryExpression(Node(), UnaryOperatorKind.Negate, value, type) { Operator = unary }).Runs[0].Member);
        var implicitCast = new ImplicitConversionExpression(Node(), value, type, [selection]);
        var explicitCast = new CastExpression(Node(), value, type, [selection], type);
        Assert.Same(cast, content.Of(implicitCast).Runs[0].Member);
        Assert.Same(cast, content.Of(explicitCast).Runs[0].Member);
        Assert.Same(value, content.Of(extension).Runs[0].Receiver.Source);
        Assert.Same(property, content.Of(extension).Runs[0].Member);
        var local = new LocalVariable("one", type);
        var tuple = new TupleDeconstructionStatement([local], value, [implicitCast]);
        Assert.Same(cast, new FlowStep(FlowStepKind.Introduce, tuple, local).Content(content).Runs[0].Member);
    }

    [Fact]
    public void AccessorsUseTheOriginalHolderAndOnlyTheSelectedHalf()
    {
        var holder = Literal(type);
        var property = new Property("Value", type, default) { Getter = new(), Setter = new() };
        var target = new MemberAccessExpression(Node(), holder, "Value", type, member: new PropertyResult(property, type, []));
        var bare = new PropertyReferenceExpression(Node(), property);
        var value = Literal(type);
        var write = new AssignmentExpression(Node(), target, value, type);
        var set = Assert.Single(content.Of(write).Runs);
        Assert.Same(holder, set.Receiver.Source);
        Assert.Same(value, set.Inputs[0].Source);
        Assert.Equal(RunKind.Set, set.Kind);
        Assert.Equal(ReceiverKind.Self, content.Of(bare).Runs[0].Receiver.Kind);
        Assert.Equal(RunKind.Get, content.Of(target).Runs[0].Kind);
        var compound = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, value, type, null, default);
        Assert.Equal(RunKind.Get, new FlowStep(FlowStepKind.Run, compound).Content(content).Runs[0].Kind);
        Assert.Equal(RunKind.Set, new FlowStep(FlowStepKind.Evaluate, compound).Content(content).Runs[0].Kind);
        Assert.Equal([RunKind.Get, RunKind.Set], content.Of(new ReplaceExpression(Node(), target, value, type)).Runs.Select(run => run.Kind));
        Assert.Equal([RunKind.Get, RunKind.Get, RunKind.Set, RunKind.Set],
            content.Of(new SwapExpression(Node(), target, bare, type)).Runs.Select(run => run.Kind));
    }

    [Fact]
    public void RepeatedObservationStartsWithTheFirstDemandAfterTheGuard()
    {
        var getter = new Property("Read", type, default) { Getter = new() };
        var discard = new CatchAllPattern(Node(), type, null);
        var compare = new ComparisonPattern(Node(), type, ComparisonKind.Equal, Literal(type));
        PropertySubpattern part(Pattern pattern)
        {
            return new PropertySubpattern(Node(), "Read", pattern, type, new PropertyResult(getter, type, []));
        }

        var first = part(discard);
        var second = part(compare);
        var third = part(new TypeTestPattern(Node(), type, null));
        var guard = Literal(type, false);
        var arms = new[] { first, second, third }.Select(sub =>
            new SwitchArm(Node(), new PropertyPattern(Node(), type, [sub]), sub == first ? guard : null, Literal(type))).ToArray();
        var choice = new SwitchExpression(Node(), Literal(type), arms, type);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(choice));
        Assert.Empty(body.Of(first).Runs);
        Assert.Empty(body.Of(arms[0].Pattern).Pattern!.Members);
        Assert.Equal([arms[0].Pattern, guard], body.Of(arms[0]).Pattern!.Tests.AsEnumerable());
        Assert.Same(getter, Assert.Single(body.Of(second).Runs).Member);
        Assert.Same(choice.Scrutinee, body.Of(third).Runs[0].Receiver.Source);
        Assert.Equal([second, third], Assert.Single(body.SharedPaths(arms.Select(arm => arm.Pattern)).Members));
        Assert.Equal(arms, body.Of(choice).Pattern!.Arms.AsEnumerable());
    }

    [Fact]
    public void CountPrecedesDemandedIndicesAndSliceAndBareRestNeedsNothing()
    {
        var count = new Property("Length", type, default) { Getter = new() };
        var index = new Indexer(type, [new Parameter("i", type)], default) { Getter = new() };
        var slice = new Method("Slice", type, [new Parameter("start", type), new Parameter("length", type)], default);
        var read = new CountedIndexer(index, type, count);
        var skip = new ListPatternElement(new CatchAllPattern(Node(), type, null), false, type);
        var take = new ListPatternElement(new TypeTestPattern(Node(), type, null), false, type);
        var middle = new ListPatternElement(new CatchAllPattern(Node(), type, new LocalVariable("rest", type)), true, type);
        var list = new ListPattern(Node(), [skip, middle, take], type) { Reads = read, Slice = new CountedSlice(count, null, slice) };
        var test = new IsPatternExpression(Node(), Literal(type), list, type);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(test));
        Assert.Same(count, Assert.Single(body.Of(list).Runs).Member);
        Assert.Empty(body.Of(skip).Runs);
        Assert.Equal([1, -1], body.Of(list).Pattern!.Elements.Select(item => item.Offset));
        Assert.Same(slice, body.Of(middle).Runs[0].Member);
        Assert.Equal(2, body.Of(middle).Runs[0].Inputs.Length);
        Assert.Same(index, body.Of(take).Runs[0].Member);
        Assert.Equal(InputRole.Generated, body.Of(take).Runs[0].Inputs[0].Role);
        var bare = new ListPattern(Node(), [new ListPatternElement(null, true, null)], type) { Reads = read };
        Assert.Empty(content.Of(bare).Runs);
        Assert.Empty(body.SharedPaths([list, bare]).Counts);
        Assert.Same(count, Assert.Single(body.SharedPaths([list, list]).Counts));
        Assert.False(content.Of(bare).Pattern!.Count);
        var counted = new IndexExpression(Node(), Literal(type), Literal(type), type) { FromEnd = read };
        Assert.Equal([count, index], content.Of(counted).Runs.Select(run => run.Member));
    }

    [Fact]
    public void AFunctionReferenceForwardsEachElementOfTheMiddlePackAndKeepsTheSuffix()
    {
        var pack = new Parameter("middle", new TupleType([type, type])) { IsFlattened = true };
        var last = new Parameter("last", type);
        var method = new Method("Use", type, [pack, last], default);
        var reference = new FunctionReferenceExpression(Node(), Literal(type), method, new FunctionType([type, type, type], type));
        var run = Assert.Single(content.Of(reference).Runs);

        Assert.Equal([0, 1], run.For(pack).Select(input => input.PackIndex!.Value));
        var suffix = Assert.Single(run.For(last));
        Assert.Equal(1, suffix.Ordinal);
        Assert.Null(suffix.PackIndex);
    }

    [Fact]
    public void FunctionFormationIsDeferredAndIndirectInvocationUsesTheSignature()
    {
        var signature = new FunctionType([type], type);
        var method = new Method("Use", type, [new Parameter("item", type)], default);
        var reference = new FunctionReferenceExpression(Node(), Literal(type), method, signature);
        var deferred = Assert.Single(content.Of(reference).Runs);
        Assert.Equal(RunKind.Deferred, deferred.Kind);
        Assert.Equal(InputRole.Forwarded, deferred.Inputs[0].Role);
        var call = new InvocationExpression(Node(), reference, [Literal(type)], type, null, null);
        var indirect = Assert.Single(content.Of(call).Runs);
        Assert.Equal(RunKind.Indirect, indirect.Kind);
        Assert.Same(type, indirect.Inputs[0].Target);
        Assert.Null(indirect.Inputs[0].Formal);
        var caught = new InvocationExpression(Node(), Literal(type), [reference, Literal(type)], type, null, null)
        {
            CatchAdapter = new ClrCatchAdapter(new ResultTypes(new ConstructedType(type, [type, type]), type, type), false),
        };
        var attempt = Assert.Single(content.Of(caught).Runs);
        Assert.Equal(RunKind.Caught, attempt.Kind);
        Assert.Same(reference, attempt.Receiver.Source);
        _ = Assert.Single(attempt.Inputs);
    }

    [Fact]
    public void IterationSeparatesTheCollectionFromTheRepeatedReceiverAndScopeEntry()
    {
        var collection = Literal(type);
        var variable = new LocalVariable("item", type);
        var loop = new ForEachStatement(variable, collection, Block())
        {
            GetEnumerator = new Method("GetEnumerator", type, [], default),
            MoveNext = new Method("MoveNext", type, [], default),
            Current = new Property("Current", type, default) { Getter = new() },
        };
        var runs = content.Of(loop).Runs;
        Assert.Same(collection, runs[0].Receiver.Source);
        Assert.Equal(ReceiverKind.Enumerator, runs[1].Receiver.Kind);
        Assert.Same(loop.Current, new FlowStep(FlowStepKind.Introduce, loop, variable).Content(content).Runs[0].Member);
        var scope = new WithBlockStatement(collection, Block());
        Assert.Same(type, content.Of(scope).ContextKey);
        Assert.Same(collection, content.Of(scope).Source);
    }

    [Fact]
    public void AClosedConstrainedReceiverSelectsTheFillerAndKeepsTheSlot()
    {
        var contract = new AbstractType("Read", "Probe", new Scope(null), null, null);
        var slot = new Method("Get", type, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        type.BaseAbstractTypes.Add(contract);
        var method = new Method("Get", type, [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = type, Body = Block() };
        type.MethodsList.Add(method);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var receiver = new MemberAccessExpression(Node(), Literal(parameter), "Get", type);
        var call = new InvocationExpression(Node(), receiver, [], type, slot, []);
        var graph = FlowGraphBuilder.Build(call);
        var closed = new FlowContent(CloneDerivation.Empty, graph, TypeSubstitution.ForParameters([parameter], [type]));
        var run = Assert.Single(closed.Of(call).Runs);
        Assert.Same(slot, run.Member);
        Assert.Same(method, run.Implementation);
        Assert.Same(slot, new FlowContent(CloneDerivation.Empty, graph).Of(call).Runs[0].Member);
    }

    [Fact]
    public void ADependentReadFollowsItsConvertedCarrierBeforeAnyLaterInput()
    {
        var carrier = Literal(type);
        var slot = new TypeParameter("N", 0, new Scope(null), null);
        var read = new MemberAccessExpression(Node(), carrier, "N", type, member: new TypeResult(slot));
        var inferred = new SlotCapture("N", type, type, read, 0);
        var stated = new SlotCapture("M", type, type, Literal(type), 1);
        var method = new Method("Read", type, [new Parameter("a", type), new Parameter("b", type)], new MemberModifiers { IsStatic = true });
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method),
            [new ImplicitConversionExpression(Node(), carrier, type, []), Literal(type)], type, method, [type, type])
        {
            Captures = [inferred, stated],
            ContextTypes = [type],
        };
        var run = Assert.Single(content.Of(call).Runs);
        Assert.Same(type, Assert.Single(run.Context));
        Assert.Equal(ReceiverKind.None, run.Receiver.Kind);
        Assert.Equal([CallPhase.Arguments, CallPhase.Capture, CallPhase.Read, CallPhase.Capture, CallPhase.Read,
            CallPhase.Transfer, CallPhase.Transfer, CallPhase.Invoke], run.Order.Select(action => action.Phase));
        Assert.Same(stated, run.Order[1].Capture);
        Assert.Same(inferred, run.Order[3].Capture);
        Assert.Equal(0, run.Order[3].Index);
    }

    [Fact]
    public void ReferenceOutputAndReadonlyAreDistinctAndRetainTheWrittenMarkers()
    {
        var method = new Method("Use", type,
            [new Parameter("input", type, new ParameterModifier(true, true, default, ByRefDirection.In)),
            new Parameter("output", type, new ParameterModifier(false, true, default, ByRefDirection.Out)),
            new Parameter("both", type, new ParameterModifier(false, true, default, ByRefDirection.Ref))], default);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method),
            [Literal(type), Literal(type), Literal(type)], type, method, [type, type, type])
        { WrittenRef = [false, true, true] };
        var run = Assert.Single(content.Of(call).Runs);
        Assert.Equal([InputMode.Readonly, InputMode.Output, InputMode.Writable], run.Inputs.Select(input => input.Mode));
        Assert.Equal([false, true, true], run.Inputs.Select(input => input.WrittenRef!.Value));
    }

    [Fact]
    public void RefGetterProvidesAnAddressAndNoSetterEvenWhenTheIndexWasWritten()
    {
        var parameter = new Parameter("index", type);
        var getter = new Indexer(type, [parameter], new MemberModifiers { IsRef = true }) { Getter = new() };
        var index = new IndexExpression(Node(), Literal(type), Literal(type), type) { Indexer = getter, ParameterType = type };
        var assignment = new AssignmentExpression(Node(), index, Literal(type), type);
        var graph = FlowGraphBuilder.Build(assignment);
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var run = Assert.Single(graph.Entry.Steps.SelectMany(step => step.Content(view).Runs));
        Assert.Equal(RunKind.Get, run.Kind);
        Assert.Same(getter, run.Member);
        Assert.Same(index.Index, Assert.Single(run.For(parameter)).Source);
    }

    [Fact]
    public void ACloneAndAnExitDropHaveTheirOwnReceivers()
    {
        var source = Literal(type);
        var copy = new Method("Clone", type, [], default) { DeclaringType = type };
        var drop = new Method("Drop", type, [], default) { DeclaringType = type };
        type.MethodsList.AddRange([copy, drop]);
        var run = Assert.Single(content.Of(new CloneExpression(Node(), source)).Runs);
        Assert.Same(copy, run.Member);
        Assert.Same(source, run.Receiver.Source);
        var loop = new ForEachStatement(new LocalVariable("item", type), source, Block())
        {
            GetEnumerator = new Method("GetEnumerator", type, [], default),
        };
        var release = Assert.Single(new FlowStep(FlowStepKind.End, loop).Content(content).Runs);
        Assert.Same(drop, release.Member);
        Assert.Equal(ReceiverKind.Enumerator, release.Receiver.Kind);
    }

    [Fact]
    public void ConstructionUsesTheConstraintSignatureAndTheClosedDefaultUsesItsOwnBlock()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var argument = Literal(type);
        var parameter = new Parameter("item", type);
        var constructor = new Constructor("Box", type, [parameter], new MemberModifiers { Accessibility = Accessibility.Public });
        type.ConstructorsList.Add(constructor);
        type.DefaultBlock = new DefaultBlock([], new DefaultBlockDeclarationNode());
        var create = new NewExpression(Node(), open, [argument], null, [], [type]);
        var fallback = new DefaultExpression(Node(), open);
        var graph = FlowGraphBuilder.Build(Block(new ExpressionStatement(create), new ExpressionStatement(fallback)));
        var closed = new FlowContent(CloneDerivation.Empty, graph, TypeSubstitution.ForParameters([open], [type]));
        var run = Assert.Single(closed.Of(create).Runs);
        Assert.Same(constructor, run.Member);
        Assert.Same(argument, Assert.Single(run.For(parameter)).Source);
        Assert.Same(type.DefaultBlock, Assert.Single(closed.Of(fallback).Runs).Member);
        Assert.Null(Assert.Single(new FlowContent(CloneDerivation.Empty, graph).Of(create).Runs).Member);
    }

    [Fact]
    public void SpecializationKeepsTheOriginalAndSelectedFormalAndClosesContext()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var original = new Parameter("item", open);
        var source = new Method("Send", open, [original], default);
        var selected = new Parameter("item", type);
        var method = new Method("Send", type, [selected], default) { SourceDeclaration = source };
        method.ContextBindingsList.Add(new ContextBinding(open, "recipient"));
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [Literal(type)], type, method, [type]);
        var view = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(call), TypeSubstitution.ForParameters([open], [type]));
        var run = Assert.Single(view.Of(call).Runs);
        Assert.Same(Assert.Single(run.For(original)), Assert.Single(run.For(selected)));
        Assert.Same(type, Assert.Single(run.Context));
    }

    [Fact]
    public void AFormattingHoleSuppliesTheProjectedReceiverAndGeneratedArguments()
    {
        var contract = new AbstractType("IFormattable", "System", new Scope(null), null, null);
        var method = new Method("ToString", type, [new Parameter("format", type), new Parameter("provider", type)], default)
        {
            DeclaringType = contract,
        };
        contract.MethodsList.Add(method);
        var value = Literal(contract);
        var hole = new InterpolatedStringHole(value);
        var text = new InterpolatedStringExpression(Node(), [hole], type);
        var run = Assert.Single(content.Of(text).Runs);
        Assert.Same(method, run.Member);
        Assert.Same(value, run.Receiver.Source);
        Assert.Equal([InputRole.Generated, InputRole.Generated], run.Inputs.Select(input => input.Role));
        Assert.Same(method, Assert.Single(content.Of(hole).Runs).Member);
    }

    [Fact]
    public void AnAbsoluteSliceSkipsTheCountAndAnOpenEndMeasuresOnceBeforeCalling()
    {
        var count = new Property("Length", type, default) { Getter = new() };
        var slice = new Method("Slice", type, [new Parameter("start", type), new Parameter("length", type)], default);
        var plan = new CountedSlice(count, null, slice);
        var closed = new RangeExpression(Node(), null, Literal(type), type);
        var open = new RangeExpression(Node(), Literal(type), null, type);
        var first = new IndexExpression(Node(), Literal(type), closed, type) { Slice = plan };
        var second = new IndexExpression(Node(), Literal(type), open, type) { Slice = plan };

        Assert.Same(slice, Assert.Single(content.Of(first).Runs).Member);
        Assert.Equal([count, slice], content.Of(second).Runs.Select(run => run.Member));
    }
}