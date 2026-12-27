using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowPlaceContentTests
{
    private readonly ClassType type = Class("Item");
    private readonly FlowContent content = new(CloneDerivation.Empty, FlowGraphBuilder.Build(Block()));

    [Fact]
    public void PlainAndCoalescingAssignmentsReadDifferentValuesOnDifferentPaths()
    {
        var local = new LocalVariable("slot", type);
        var target = new LocalReferenceExpression(Node(), local);
        var value = Literal(type);
        var plain = new AssignmentExpression(Node(), target, value, type);
        var write = Assert.Single(content.Of(plain).Writes);
        Assert.Same(value, write.Incoming);
        Assert.Null(write.OldRead);
        Assert.Equal(WriteResult.New, write.Result);
        Assert.Equal([WritePhase.Acquire, WritePhase.Incoming, WritePhase.Store], content.Actions(plain).Select(action => action.Phase));

        var fill = new AssignmentExpression(Node(), target, value, type, true);
        var graph = FlowGraphBuilder.Build(fill);
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var actions = view.Actions(fill).ToArray();
        Assert.Equal([WritePhase.Acquire, WritePhase.ReadOld, WritePhase.Incoming, WritePhase.Store], actions.Select(action => action.Phase));
        Assert.Equal([WriteCondition.Reached, WriteCondition.Reached, WriteCondition.Absent, WriteCondition.Absent], actions.Select(action => action.Condition));
        var filled = actions[^1].Write;
        Assert.Same(target, filled.OldRead);
        Assert.Equal(WriteResult.PresentOrNew, filled.Result);
        var block = Assert.Single(graph.Blocks, block => block.Steps.Any(step => step.Content(view).Writes.Contains(filled)));
        Assert.Contains(block.Steps, step => step.Kind == FlowStepKind.AssumePresence && !step.Holds && step.Node == target);
    }

    [Fact]
    public void SwapReadsBothAcquiredSlotsBeforeEitherCrossedStore()
    {
        var left = new LocalReferenceExpression(Node(), new LocalVariable("first", type));
        var right = new LocalReferenceExpression(Node(), new LocalVariable("second", type));
        var swap = new SwapExpression(Node(), left, right, type);
        var answer = content.Of(swap);
        Assert.Equal([WritePhase.Acquire, WritePhase.Acquire, WritePhase.ReadOld, WritePhase.ReadOld, WritePhase.Store, WritePhase.Store, WritePhase.TransferState],
            answer.Order.Select(action => action.Phase));
        Assert.Equal([left, right, left, right, left, right], answer.Order.Take(6).Select(action => action.Write.Destination.Site));
        Assert.Same(answer.Writes[1].Destination, answer.Writes[0].Peer);
        Assert.Same(answer.Writes[0].Destination, answer.Writes[1].Peer);
        Assert.Equal([right, left], answer.Writes.Select(write => write.Incoming));
        Assert.All(answer.Writes, write => Assert.Equal(WriteResult.None, write.Result));
        Assert.False(answer.Place!.HasStorage);
    }

    [Fact]
    public void ReplaceThroughAutomaticStorageKeepsOneReceiverAndYieldsOld()
    {
        var property = new Property("Value", type, default) { DeclaringType = type, Getter = new() { IsAuto = true }, Setter = new() { IsAuto = true } };
        var receiver = new NewExpression(Node(), type, [], null, [], []);
        var target = new MemberAccessExpression(Node(), receiver, property.Name, type, member: new PropertyResult(property, type, []));
        var replace = new ReplaceExpression(Node(), target, Literal(type), type);
        var write = Assert.Single(content.Of(replace).Writes);
        Assert.Equal(WriteKind.Replace, write.Kind);
        Assert.True(write.UsesBacking);
        Assert.Empty(content.Of(replace).Runs);
        Assert.Equal(RunKind.Get, Assert.Single(content.Of(target).Runs).Kind);
        Assert.Equal(WriteResult.Old, write.Result);
        Assert.Same(target, write.OldRead);
        Assert.Same(receiver, write.Destination.Root.Identity);
        Assert.Same(receiver, Assert.Single(write.Destination.Parts).Source);
        Assert.Same(property, write.Destination.Member);
        Assert.False(content.Of(replace).Place!.HasStorage);
    }

    [Fact]
    public void ReturnedAccessorsAndSettersHaveDifferentEndpoints()
    {
        var owner = new ThisExpression(Node(), type);
        var property = new Property("Ref", type, new MemberModifiers { IsRef = true }) { Getter = new(), DeclaringType = type };
        var reference = new PropertyReferenceExpression(Node(), property);
        var assignment = new AssignmentExpression(Node(), reference, Literal(type), type);
        var graph = FlowGraphBuilder.Build(assignment);
        var view = new FlowContent(CloneDerivation.Empty, graph);
        var answer = view.Of(assignment);
        Assert.Equal(Acquisition.Returned, Assert.Single(answer.Writes).Destination.Access);
        Assert.Equal(RunKind.Get, Assert.Single(graph.Entry.Steps.SelectMany(step => step.Content(view).Runs)).Kind);
        Assert.Null(view.PlaceOf(reference).ReceiverSlot);

        var setter = new Property("Other", type, default) { Setter = new(), DeclaringType = type };
        var target = new MemberAccessExpression(Node(), owner, setter.Name, type, isConditional: true, member: new PropertyResult(setter, type, []));
        var store = content.Of(new AssignmentExpression(Node(), target, Literal(type), type));
        Assert.Equal(RunKind.Set, Assert.Single(store.Runs).Kind);
        Assert.Equal(WriteCondition.Present, Assert.Single(store.Writes).Condition);
        Assert.Equal(Acquisition.Accessor, content.PlaceOf(target).Access);
        Assert.Same(setter, content.PlaceOf(target).ReceiverSlot);
        var extension = new ExtensionPropertyAccessExpression(Node(), owner, setter, "Carrier", type);
        Assert.Equal(Acquisition.Accessor, content.PlaceOf(extension).Access);
        Assert.Same(owner, Assert.Single(content.PlaceOf(extension).Parts).Source);
        Assert.Equal(Acquisition.Backing, content.PlaceOf(new BackingFieldReferenceExpression(Node(), setter)).Access);
    }

    [Fact]
    public void NestedMembersRetainRootIdentityAndCanonicalTupleAndPackPositions()
    {
        var shape = new TupleType([type, type]);
        var named = new NamedTupleType(shape, ["first", "second"]);
        var field = new Field("Pair", named, default, new MemberModifiers { IsStatic = true }) { DeclaringType = type };
        var root = new FieldReferenceExpression(Node(), field);
        var alias = named.Fields[^1];
        var access = new MemberAccessExpression(Node(), root, alias.Name, type, member: new FieldResult(alias, named, []));
        var path = content.PlaceOf(access);
        Assert.Equal(RootKind.Static, path.Root.Kind);
        Assert.Same(field, path.Root.Identity);
        Assert.Same(shape.PositionalFields[1], path.Member);
        Assert.Equal(1, path.Hops[^1].Position);
        Assert.Equal(PartUse.Storage, Assert.Single(path.Parts).Use);
        var component = new Field("Part", type, default, default) { StorageSource = field, StorageElementIndex = 1 };
        var projected = content.PlaceOf(new FieldReferenceExpression(Node(), component));
        Assert.Equal([HopKind.Field, HopKind.Pack], projected.Hops.Select(hop => hop.Kind));
        Assert.Same(field, projected.Hops[0].Member);
        Assert.Equal(1, projected.Hops[1].Position);
    }

    [Fact]
    public void OneBodyCanReadTheSameRootAsObjectOrValueStorage()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var local = new LocalVariable("value", open);
        var source = new LocalReferenceExpression(Node(), local);
        var field = new Field("Part", type, default, default);
        var access = new MemberAccessExpression(Node(), source, field.Name, type, member: new FieldResult(field, open, []));
        var graph = FlowGraphBuilder.Build(access);
        var value = Struct("Cell");
        var byValue = new FlowContent(CloneDerivation.Empty, graph, TypeSubstitution.ForParameters([open], [value]));
        var byObject = new FlowContent(CloneDerivation.Empty, graph, TypeSubstitution.ForParameters([open], [type]));
        var first = byValue.PlaceOf(access);
        var second = byObject.PlaceOf(access);
        Assert.Same(value, first.Root.Type);
        Assert.Same(type, second.Root.Type);
        Assert.Equal(PartUse.Storage, first.Parts[0].Use);
        Assert.Equal(PartUse.Value, second.Parts[0].Use);
        Assert.Same(open, content.PlaceOf(access).Root.Type);
        Assert.False(content.PlaceOf(new ThisExpression(Node(), value)).FixedValue);
        Assert.True(content.PlaceOf(new ThisExpression(Node(), type)).FixedValue);
    }

    [Fact]
    public void NarrowingAndSelectionRetainGuardsAndEachPlaceOccurrence()
    {
        var optional = new UnionType([type, new HandBuiltModel().Type("Void")]);
        var local = new LocalVariable("value", optional);
        var narrowed = new LocalReferenceExpression(Node(), local, type);
        var test = Literal(type);
        var first = new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), Literal(type, true), narrowed);
        var other = new LocalReferenceExpression(Node(), new LocalVariable("other", type));
        var last = new SwitchArm(Node(), new CatchAllPattern(Node(), type, null), null, other);
        var selection = new SwitchExpression(Node(), test, [first, last], type);
        var body = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(selection));
        var selected = body.Of(selection).Place!;
        Assert.True(selected.HasStorage);
        Assert.Same(test, selected.Parts[0].Source);
        Assert.Same(first.Guard, selected.Alternatives[0].Arm!.Guard);
        Assert.Equal(HopKind.Payload, selected.Alternatives[0].Place.Hops[^1].Kind);
        Assert.Same(body.PlaceOf(other), selected.Alternatives[1].Place);
        Assert.Same(body.PlaceOf(narrowed), new FlowStep(FlowStepKind.Select, first).Content(body).Place);
        var fallback = new CoalesceExpression(Node(), new LocalReferenceExpression(Node(), local), Literal(type), type);
        var choice = body.PlaceOf(fallback);
        Assert.False(choice.HasStorage);
        Assert.Equal([true, false], choice.Alternatives.Select(alternative => alternative.Present!.Value));
    }

    [Fact]
    public void IndexShapesPreserveFromEndAndDistinguishSlicesAndReturnedReferences()
    {
        var model = new HandBuiltModel();
        var array = new ConstructedType(model.Type("Array<,>"), [type, type]);
        var receiver = Literal(array);
        var offset = Literal(model.Type("Int32"), 2);
        var end = new UnaryExpression(Node(), UnaryOperatorKind.FromEnd, offset, offset.Type);
        var element = content.PlaceOf(new IndexExpression(Node(), receiver, end, type));
        Assert.True(element.Hops[^1].FromEnd);
        Assert.Equal((Int128)2, element.Hops[^1].ConstantIndex);
        var slice = new IndexExpression(Node(), receiver, Literal(model.Type("Range")), array);
        Assert.False(content.PlaceOf(slice).HasStorage);
        var accessor = new Indexer(type, [new Parameter("i", type)], new MemberModifiers { IsRef = true, ReturnsReadonlyRef = true }) { Getter = new() };
        var index = new IndexExpression(Node(), Literal(type), offset, type) { Indexer = accessor };
        var result = content.PlaceOf(index);
        Assert.Equal(Acquisition.Returned, result.Access);
        Assert.True(result.IsReadonlyReference);
        Assert.Same(accessor, result.Member);
        Assert.Equal(HopKind.Dereference, result.Hops[^1].Kind);
    }
}