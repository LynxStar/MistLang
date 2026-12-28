using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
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
public sealed class FlowWriteContentTests
{
    private readonly ClassType type = Class("Cell");
    private readonly HandBuiltModel model = new();

    private static LocalReferenceExpression Read(LocalVariable variable)
    {
        return new(Node(), variable);
    }

    private static FlowWrite Only(FlowContent body, object site)
    {
        return Assert.Single(body.Of(site).Writes);
    }

    private static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new(Node(), new MethodReferenceExpression(Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    [Fact]
    public void OutAcquiresTheUninitializedSlotAndFillsItOnlyOnNormalReturn()
    {
        var local = new LocalVariable("value", type);
        var declaration = new LocalDeclarationStatement(local, null);
        var parameter = new Parameter("output", type, new ParameterModifier(false, true, default, ByRefDirection.Out));
        var method = new Method("Try", type, [parameter], default);
        var actual = Read(local);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [actual], type, method, [type]) { WrittenRef = [true] };
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(Block(declaration, new ExpressionStatement(call))));
        Assert.Empty(body.Of(declaration).Writes);
        Assert.True(body.WriteAt(new FlowStep(FlowStepKind.Declare, declaration, local)).Uninitialized);
        Assert.Same(actual, Assert.Single(body.WriteAt(new FlowStep(FlowStepKind.Evaluate, call)).Outputs));
        Assert.Same(local, body.Of(declaration).Place!.Root.Identity);
        var write = Only(body, call);
        Assert.Equal(WriteKind.Argument, write.Kind);
        Assert.Equal(WriteCondition.NormalReturn, write.Condition);
        Assert.False(write.ReadsPayload);
        Assert.Same(body.Of(actual).Place, write.Destination);
        Assert.Same(parameter, write.Input!.Formal);
        Assert.True(write.Input.WrittenRef);
    }

    [Fact]
    public void OutputElementStillEvaluatesReceiverAndIndexInOrder()
    {
        var array = new ConstructedType(model.Type("Array<,>"), [type, type]);
        var source = Read(new LocalVariable("source", array));
        var index = Literal(model.Type("Int32"), 2);
        var target = new IndexExpression(Node(), source, index, type);
        var parameter = new Parameter("output", type, new ParameterModifier(false, true, default, ByRefDirection.Out));
        var call = Call(new Method("Try", type, [parameter], default), target);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(call));
        var fill = Only(body, call);
        Assert.False(fill.ReadsPayload);
        Assert.True(fill.Destination.HasStorage);
        Assert.Equal([source, index], fill.Destination.Parts.Select(part => part.Source));
        Assert.Equal([PartUse.Value, PartUse.Index], fill.Destination.Parts.Select(part => part.Use));
    }

    [Fact]
    public void RefTailAfterTwoPackArgumentsNamesTheCapturedLocal()
    {
        var pack = new Parameter("values", new TupleType([type, type])) { IsFlattened = true };
        var suffix = new Parameter("tail", type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var actual = Read(new LocalVariable("captured", type));
        var call = Call(new Method("Change", type, [pack, suffix], default), Literal(type), Literal(type), actual);
        var nested = new Method("Nested", type, [], default) { Body = Block(new ExpressionStatement(call)) };
        var root = Block(new LocalFunctionStatement(nested, []));
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(root));
        var write = Only(body, call);
        Assert.Same(suffix, write.Input!.Formal);
        Assert.Equal(2, write.Input.Index);
        Assert.Equal(1, write.Input.Ordinal);
        Assert.Same(actual.Local, write.Destination.Root.Identity);
        Assert.Equal(WriteCondition.MayWrite, write.Condition);
        Assert.Same(actual.Local, Assert.Single(UnseenWrites.Of(root, new CompoundAssignments())));
    }

    [Fact]
    public void ReturnedAddressKeepsTheActualSuffixAndDoesNotGuessItsOrigin()
    {
        var pack = new Parameter("values", new TupleType([type, type])) { IsFlattened = true };
        var suffix = new Parameter("tail", type);
        var method = new Method("Refer", type, [pack, suffix], new MemberModifiers { IsRef = true });
        var self = new ThisExpression(Node(), type);
        var fresh = new NewExpression(Node(), type, [], null, [], []);
        var call = Call(method, Literal(type), fresh, self);
        var store = new AssignmentExpression(Node(), call, Literal(type), type);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(store));
        var address = Only(body, store).Destination;
        Assert.Equal(Acquisition.Returned, address.Access);
        Assert.Equal(RootKind.Returned, address.Root.Kind);
        Assert.Same(call, address.Root.Identity);
        Assert.Same(method, address.Member);
        var run = Assert.Single(body.Of(call).Runs);
        Assert.Same(self, Assert.Single(run.For(suffix)).Source);
        Assert.Same(fresh, run.For(pack).Last().Source);
    }

    [Theory]
    [InlineData("None")]
    [InlineData("Prefix")]
    [InlineData("Postfix")]
    public void CompoundInstallsTheOperatorResultBeforeTheNextFieldWrite(string name)
    {
        var form = System.Enum.Parse<IncrementForm>(name);
        var local = new LocalVariable("slot", type);
        var target = Read(local);
        var op = new Operator(OperatorKind.Plus, type, [new Parameter("left", type), new Parameter("right", type)], default);
        var update = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, new ThisExpression(Node(), type), type, op, form);
        var field = new Field("Value", type, default, default) { DeclaringType = type };
        var member = new MemberAccessExpression(Node(), Read(local), field.Name, type, member: new FieldResult(field, type, []));
        var store = new AssignmentExpression(Node(), member, Literal(type), type);
        var fresh = new LocalDeclarationStatement(local, new NewExpression(Node(), type, [], null, [], []));
        var graph = FlowGraphBuilder.Build(Block(fresh, new ExpressionStatement(update), new ExpressionStatement(store)));
        var body = new FlowContent(CloneDerivation.Empty, graph);
        var steps = graph.Entry.Steps.Where(step => step.Node == update).Select(step => step.Content(body)).ToArray();
        Assert.Equal([WritePhase.Acquire, WritePhase.ReadOld], steps[0].Order.Select(action => action.Phase));
        Assert.Empty(steps[0].Writes);
        Assert.Equal([WritePhase.Incoming, WritePhase.Compute, WritePhase.Store], steps[1].Order.Select(action => action.Phase));
        var write = Assert.Single(steps[1].Writes);
        Assert.Same(write, steps[0].Order[0].Write);
        Assert.Same(op, steps[1].Runs[0].Member);
        Assert.Same(target, write.OldRead);
        Assert.Same(update, write.Incoming);
        var early = body.WriteAt(new FlowStep(FlowStepKind.Run, update));
        var late = body.WriteAt(new FlowStep(FlowStepKind.Evaluate, update));
        Assert.Same(target, Assert.Single(early.OldReads).Target);
        Assert.Empty(early.Stores);
        Assert.Empty(late.OldReads);
        Assert.Same(target, late.ComputedTarget);
        Assert.Same(update, Assert.Single(late.Stores).Value);
        Assert.Equal(form == IncrementForm.Postfix ? WriteResult.Old : WriteResult.New, write.Result);
        var path = Only(body, store).Destination;
        Assert.Same(local, path.Root.Identity);
        Assert.Equal([HopKind.Object, HopKind.Field], path.Hops.Select(hop => hop.Kind));
        Assert.Same(field, path.Member);
    }

    [Fact]
    public void ReboundAliasWritesTheParameterCellBeforeItsFieldIsReturned()
    {
        var parameter = new Parameter("first", type);
        var first = new LocalVariable("first", type) { Parameter = parameter };
        var second = new LocalVariable("second", type) { Parameter = new Parameter("second", type) };
        var alias = new LocalVariable("alias", type) { IsRef = true };
        var bind = new LocalDeclarationStatement(alias, Read(second));
        var rebind = new RefRebindStatement(Node(), Read(alias), Read(first));
        var store = new AssignmentExpression(Node(), Read(alias), Read(second), type);
        var field = new Field("Value", type, default, default) { DeclaringType = type };
        var member = new MemberAccessExpression(Node(), Read(first), field.Name, type, member: new FieldResult(field, type, []));
        var returned = new ReturnStatement(member, type, true);
        var graph = FlowGraphBuilder.Build(Block(bind, rebind, new ExpressionStatement(store), returned));
        var body = new FlowContent(CloneDerivation.Empty, graph);
        var writes = graph.Entry.Steps.SelectMany(step => step.Content(body).Writes).ToArray();
        Assert.Equal([WriteKind.RefBind, WriteKind.RefRebind, WriteKind.Assign, WriteKind.Expose], writes.Select(write => write.Kind));
        Assert.Same(second.Parameter, writes[0].Referent!.Root.Identity);
        Assert.Same(parameter, writes[1].Referent!.Root.Identity);
        Assert.Same(first, writes[1].Referent!.Root.Binding);
        Assert.Empty(writes[1].Destination.Hops);
        Assert.Same(alias, writes[2].Destination.Root.Identity);
        Assert.Equal(HopKind.Dereference, Assert.Single(writes[2].Destination.Hops).Kind);
        Assert.Same(parameter, writes[3].Destination.Root.Identity);
        Assert.Same(field, writes[3].Destination.Member);
        Assert.Null(writes[3].Incoming);
    }

    [Fact]
    public void RebindingExposesTheNewGenericLocalBeforeAWidenedValueIsInstalled()
    {
        var unknown = new ConstructedType(type, [UnknownType.Instance]);
        var exact = new ConstructedType(type, [model.Type("Int32")]);
        var exposed = new LocalVariable("box", unknown);
        var alias = new LocalVariable("alias", unknown) { IsRef = true };
        var rebind = new RefRebindStatement(Node(), Read(alias), Read(exposed));
        var converted = new ImplicitConversionExpression(Node(), Literal(exact), unknown, []);
        var store = new AssignmentExpression(Node(), Read(alias), converted, unknown);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(Block(rebind, new ExpressionStatement(store))));
        var redirect = Only(body, rebind);
        Assert.Same(exposed, redirect.Referent!.Root.Identity);
        Assert.Same(alias, redirect.Destination.Root.Identity);
        Assert.Equal(WriteKind.RefRebind, redirect.Kind);
        var write = Only(body, store);
        Assert.Equal(HopKind.Dereference, Assert.Single(write.Destination.Hops).Kind);
        Assert.Same(alias, write.Destination.Root.Identity);
        Assert.Same(converted, write.Conversion);
    }

    [Fact]
    public void AComputedAndALiteralZeroKeepOccurrencesAndShareTheSameIndexKey()
    {
        var number = model.Type("Int32");
        var array = new LocalVariable("values", new ConstructedType(model.Type("Array<,>"), [number, number]));
        var literal = Literal(number, 0);
        var sum = new BinaryExpression(Node(), Literal(number, 0), BinaryOperatorKind.Add, Literal(number, 0), number);
        var left = new IndexExpression(Node(), Read(array), literal, number);
        var right = new IndexExpression(Node(), Read(array), sum, number);
        var take = new ReplaceExpression(Node(), right, new DefaultExpression(Node(), number), number, true);
        var assignment = new AssignmentExpression(Node(), left, take, number);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(assignment));
        var source = Only(body, take);
        var destination = Only(body, assignment);
        Assert.Same(source.Destination, destination.Peer);
        Assert.Same(destination.Destination, source.Peer);
        Assert.Same(array, source.Destination.Root.Identity);
        Assert.Same(array, destination.Destination.Root.Identity);
        Assert.Same(sum, source.Destination.Parts[1].Source);
        Assert.Same(literal, destination.Destination.Parts[1].Source);
        Assert.Equal((Int128)0, source.Destination.Hops[^1].ConstantIndex);
        Assert.Equal(source.Destination.Hops[^1].ConstantIndex, destination.Destination.Hops[^1].ConstantIndex);
        Assert.Equal([WritePhase.Incoming, WritePhase.Acquire, WritePhase.ReadOld, WritePhase.Store], body.Actions(take).Select(action => action.Phase));
        Assert.Equal([WritePhase.Incoming, WritePhase.Acquire, WritePhase.Store], body.Actions(assignment).Select(action => action.Phase));
    }

    [Fact]
    public void TakingFromAnAliasKeepsTheBindingAndItsDereference()
    {
        var original = new LocalVariable("original", type);
        var alias = new LocalVariable("alias", type) { IsRef = true };
        var bind = new LocalDeclarationStatement(alias, Read(original));
        var take = new ReplaceExpression(Node(), Read(alias), new DefaultExpression(Node(), type), type, true);
        var assignment = new AssignmentExpression(Node(), Read(original), take, type);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(Block(bind, new ExpressionStatement(assignment))));
        var address = Only(body, bind);
        var source = Only(body, take);
        Assert.Same(address.Referent!.Root.Identity, Only(body, assignment).Destination.Root.Identity);
        Assert.Same(address.Destination.Root.Identity, source.Destination.Root.Identity);
        Assert.Equal(HopKind.Dereference, Assert.Single(source.Destination.Hops).Kind);
        Assert.Equal(WriteResult.Old, source.Result);
        Assert.Same(take.Value, source.Incoming);
    }

    [Fact]
    public void EachIntroductionHasItsOwnDestinationAndPath()
    {
        var one = new LocalVariable("one", type);
        var discard = new LocalVariable("_", type) { IsDiscard = true };
        var input = Literal(new TupleType([type, type]));
        var conversion = new ImplicitConversionExpression(Node(), new ElementReadExpression(Node(), type), type, []);
        var tuple = new TupleDeconstructionStatement([one, discard], input, [conversion, null]);
        var item = new LocalVariable("each", type) { IsIterationVariable = true };
        var loop = new ForEachStatement(item, Literal(type), Block(), conversion);
        var ambient = new LocalVariable("key", type) { IsContextBound = true };
        var context = new WithBlockStatement(Literal(type), Block(), ambient);
        var capture = new SlotCapture("N", type, type, Literal(type), 0);
        var declaration = new LocalDeclarationStatement(new LocalVariable("value", type), null) { Captures = [capture] };
        var graph = FlowGraphBuilder.Build(Block(declaration, tuple, context, loop));
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var effects = graph.Blocks.SelectMany(block => block.Steps).SelectMany(step => step.Content(view).Writes).ToArray();
        Assert.Equal(5, effects.Length);
        var captured = Assert.Single(effects, write => write.Destination.Root.Kind == RootKind.Capture);
        Assert.Same(capture.Initializer, captured.Incoming);
        var projected = effects.Where(write => write.Site == tuple).ToArray();
        Assert.Equal([one, discard], projected.Select(write => write.Destination.Root.Binding));
        Assert.Equal([new SubjectPath(input, 0), new SubjectPath(input, 1)], projected.Select(write => write.SourcePath));
        Assert.All(projected, write => Assert.Same(input, write.Incoming));
        Assert.Same(conversion, projected[0].Conversion);
        var iteration = Assert.Single(effects, write => write.Site == loop);
        Assert.Equal(WriteCondition.Iteration, iteration.Condition);
        Assert.Same(item, iteration.Destination.Root.Binding);
        Assert.Same(conversion, iteration.Conversion);
        Assert.Equal(RootKind.Context, Assert.Single(effects, write => write.Site == context).Destination.Root.Kind);
        var unnamed = new WithBlockStatement(Literal(type), Block());
        Assert.Same(unnamed, Assert.Single(view.Of(unnamed).Writes).Destination.Root.Identity);
    }

    [Fact]
    public void SuccessfulBindingsHaveSubjectPathsSeparateFromTheirLocalSlots()
    {
        var field = new Field("Items", type, default, default);
        var variable = new LocalVariable("first", type);
        var sub = new TypeTestPattern(Node(), type, variable);
        var element = new ListPatternElement(sub, false, type);
        var list = new ListPattern(Node(), [element], type);
        var member = new PropertySubpattern(Node(), "Items", list, type, new FieldResult(field, type, []));
        var second = new LocalVariable("other", type);
        var tuple = new TuplePattern(Node(), [new PropertyPattern(Node(), type, [member]), new CatchAllPattern(Node(), type, second)], type, null, null);
        var subject = Literal(type);
        var test = new IsPatternExpression(Node(), subject, tuple, type);
        var graph = FlowGraphBuilder.Build(test);
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var steps = graph.Blocks.SelectMany(block => block.Steps).ToArray();
        var writes = steps.SelectMany(step => step.Content(view).Writes).ToArray();
        var items = new SubjectPath(new SubjectPath(subject, 0), field);
        Assert.Equal(items, view.Of(member).ProjectionPath);
        Assert.Equal(new SubjectPath(items, 0), view.Of(element).ProjectionPath);
        Assert.Equal(2, writes.Length);
        Assert.All(writes, write => Assert.Equal(WriteCondition.Match, write.Condition));
        Assert.Equal(view.Of(element).ProjectionPath, Assert.Single(writes, write => write.Destination.Root.Identity == variable).SourcePath);
        Assert.Equal(new SubjectPath(subject, 1), Assert.Single(writes, write => write.Destination.Root.Identity == second).SourcePath);
    }

    [Fact]
    public void InitializersShareTheirAllocationAndSeparateStorageFromCallsAndFailures()
    {
        var field = new Field("Item", type, default, default);
        var property = new Property("Other", type, default) { Setter = new() };
        var value = Literal(type);
        var entry = new ObjectInitializerAssignment(Node(), "Item", value, type, member: new FieldResult(field, type, []));
        var set = new ObjectInitializerAssignment(Node(), "Other", value, type, member: new PropertyResult(property, type, []));
        var add = new ObjectInitializerAssignment(Node(), null, value, type, new Method("Add", type, [new Parameter("value", type)], default));
        var failed = new ObjectInitializerAssignment(Node(), "Missing", value, null) { IsTargetFailed = true };
        var creation = new NewExpression(Node(), type, [], null, [entry, set, add, failed], []);
        var graph = FlowGraphBuilder.Build(creation);
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var writes = graph.Entry.Steps.SelectMany(step => step.Content(view).Writes).ToArray();
        Assert.Equal([field, property], writes.Select(write => write.Destination.Member));
        Assert.All(writes, write => Assert.Same(creation, write.Destination.Root.Identity));
        Assert.Equal(Acquisition.Accessor, writes[1].Destination.Access);
        Assert.Equal(RunKind.Call, Assert.Single(view.Of(add).Runs).Kind);
        Assert.Empty(view.Of(failed).Runs);

        var array = new ArrayLiteralExpression(Node(), type, [value, Literal(type)], type);
        var elements = view.Of(array).Writes;
        Assert.Equal([0, 1], elements.Select(write => write.Destination.Hops[^1].Position!.Value));
        Assert.All(elements, write => Assert.Same(array, write.Destination.Root.Identity));
        Assert.Equal(array.Elements, elements.Select(write => write.Incoming));
    }

    [Fact]
    public void InAndBorrowedStorageKeepTheirOwnPassingConventions()
    {
        var item = OwnedStruct("Gauge");
        var read = new Parameter("read", item, new ParameterModifier(true, true, default, ByRefDirection.In));
        var lent = new Parameter("lent", item, new ParameterModifier(false, false, OwnershipKind.Borrowed));
        var slot = new Parameter("slot", item, new ParameterModifier(false, true, OwnershipKind.Borrowed));
        var method = new Method("Use", type, [read, lent, slot], default);
        var local = Read(new LocalVariable("cell", item));
        var argument = new ImplicitConversionExpression(Node(), local, item, []);
        var call = Call(method, local, Literal(item), argument);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(call));
        var effects = body.Of(call).Writes;
        Assert.Equal([InputMode.Readonly, InputMode.Lent, InputMode.Writable], effects.Select(write => write.Input!.Mode));
        Assert.Equal(WriteCondition.ReadOnly, effects[0].Condition);
        Assert.True(effects[0].ReadsPayload);
        Assert.Equal(Acquisition.Copy, effects[1].Destination.Access);
        Assert.Same(local, effects[2].Destination.Site);
        var deferred = new FunctionReferenceExpression(Node(), null, method, type);
        Assert.Empty(body.Of(deferred).Writes);
        Assert.False(body.Of(deferred).Place!.HasStorage);
    }

    [Fact]
    public void BothOldReadsPrecedeBothStoresAndEachStoreReceivesTheOppositeValue()
    {
        var left = Read(new LocalVariable("a", type));
        var right = Read(new LocalVariable("b", type));
        var swap = new SwapExpression(Node(), left, right, model.Type("Void"));
        var step = new FlowStep(FlowStepKind.Evaluate, swap);
        var body = FlowContent.Open();
        var write = body.WriteAt(step);

        Assert.Equal([WritePhase.Acquire, WritePhase.Acquire, WritePhase.ReadOld, WritePhase.ReadOld,
            WritePhase.Store, WritePhase.Store, WritePhase.TransferState], step.Content(body).Order.Select(action => action.Phase));
        Assert.Equal([left, right], write.OldReads.Select(read => read.OldRead));
        Assert.Equal([(left, right), (right, left)], write.Stores.Select(store => (store.Target, store.Value)));
        Assert.Null(write.ReturnedOld);
    }

    [Fact]
    public void TheReturnedValueAndTheIncomingValueOfAReplaceHaveDifferentSources()
    {
        var slot = Read(new LocalVariable("slot", type));
        var value = Literal(type);
        var replace = new ReplaceExpression(Node(), slot, value, type);
        var write = FlowContent.Open().WriteAt(new FlowStep(FlowStepKind.Evaluate, replace));

        Assert.Same(replace, write.ReturnedOld?.Site);
        Assert.Same(slot, write.ReturnedOld?.Value);
        Assert.Same(value, Assert.Single(write.Stores).Value);
    }

    [Fact]
    public void TheWrittenSpreadSurvivesStorageSelectionEvenWithoutAGraph()
    {
        var slot = Read(new LocalVariable("slot", type));
        var spread = new SpreadExpression(Node(), slot, type);
        var assignment = new AssignmentExpression(Node(), spread, Literal(type), type);
        var site = Assert.Single(FlowContent.Open().Destinations(assignment));
        var graph = FlowGraphBuilder.Build(assignment);
        var step = graph.Entry.Steps.Single(step => step.Kind == FlowStepKind.Evaluate && step.Node == assignment);
        var store = Assert.Single(new FlowContent(CloneDerivation.Empty, graph).WriteAt(step).Stores);

        Assert.Equal(site, store);
        Assert.Same(spread, store.Target);
        Assert.Same(slot, store.Storage);
    }

    [Fact]
    public void RecoveryKeepsCandidateLeavesWithoutAnExecutableStore()
    {
        var left = Read(new LocalVariable("a", type));
        var right = Read(new LocalVariable("b", type));
        var tuple = new TupleType([type, type]);
        var target = new TupleLiteralExpression(Node(), [left, right], [null, null], tuple);
        var source = Literal(tuple);
        var assignment = new AssignmentExpression(Node(), target, source, tuple);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(assignment));
        var answer = body.Of(assignment);
        Assert.Empty(answer.Order);
        Assert.Empty(body.WriteAt(new FlowStep(FlowStepKind.Evaluate, assignment)).Stores);
        Assert.Same(target, Assert.Single(body.Destinations(assignment)).Target);
        Assert.Equal([left, right], answer.Writes.Select(write => write.Destination.Site));
        Assert.All(answer.Writes, write =>
        {
            Assert.Equal(WriteCondition.Recovery, write.Condition);
            Assert.Same(source, write.SourcePath);
        });
    }
}