using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SourceUseTests
{
    private readonly ClassType type = Class("Box");

    [Fact]
    public void CompoundRunsTheGetterBeforeTheOperatorAndStoresOnce()
    {
        var target = Target();
        var op = new Operator(OperatorKind.Plus, type, [new Parameter("a", type), new Parameter("b", type)], default);
        var update = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, Literal(type), type, op, IncrementForm.None);
        var use = SourceUse.Of(update);

        var runs = use.Runs(FlowContent.Open()).ToArray();

        Assert.Equal([RunKind.Get, RunKind.Operator, RunKind.Set], runs.Select(run => run.Kind));
        Assert.Equal([target, update, target], runs.Select(run => run.Site));
        Assert.Same(op, runs[1].Member);
        Assert.Same(target, runs[1].Inputs[0].Source);
        Assert.Equal(AccessDirection.ReadWrite, SourceUse.Child(target, update).Access.Direction);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStoreReadsOnlyToAcquireAReturnedReference(bool byReference)
    {
        var target = Target(byReference);
        var assignment = new AssignmentExpression(Node(), target, Literal(type), type);
        var use = SourceUse.Child(target, assignment);
        var expected = byReference ? RunKind.Get : RunKind.Set;

        Assert.False(use.Access.ReadsValue);
        Assert.Equal(byReference, use.Access.Reads);
        Assert.Equal(expected, Assert.Single(SourceUse.Of(assignment).Runs(FlowContent.Open())).Kind);
        var run = Assert.Single(use.Runs(FlowContent.Open()));
        Assert.Equal(expected, run.Kind);
        Assert.Same(run.EntryPoint(run.Member), Assert.Single(use.PotentialCalls(new FlowGraphs())).Callee);
    }

    [Fact]
    public void ASpreadRetainsBothTheWrittenTargetAndItsStorage()
    {
        var target = Target();
        var spread = new SpreadExpression(Node(), target, type);
        var assignment = new AssignmentExpression(Node(), spread, Literal(type), type);
        var use = SourceUse.Of(assignment);
        var accesses = new SourceAccesses();
        accesses.Include(use);

        Assert.Equal(AccessDirection.Write, accesses.Named(spread).Access.Direction);
        Assert.Equal(AccessDirection.Read, accesses.Named(target).Access.Direction);
        Assert.Equal(AccessDirection.Write, accesses.At(target).Access.Direction);
        Assert.Same(target, Assert.Single(use.Runs(FlowContent.Open())).Site);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriteIntoAValueDoesNotReadTheHolderIndependently(bool byValue)
    {
        var held = byValue ? (ConcreteType)Struct("Pair") : type;
        var holder = new FieldReferenceExpression(Node(), new Field("Held", held, default, default));
        var field = new Field("Part", type, default, default);
        var target = new MemberAccessExpression(Node(), holder, field.Name, type, member: new FieldResult(field, held, []));
        var accesses = new SourceAccesses();
        accesses.Include(SourceUse.Of(new AssignmentExpression(Node(), target, Literal(type), type)));

        Assert.Equal(AccessDirection.Read, accesses.At(holder).Access.Direction);
        Assert.Equal(!byValue, accesses.At(holder).Access.ReadsHolder);
    }

    [Fact]
    public void ARejectedParentPreservesItsInputsAndOnlyTheInvocationRuns()
    {
        var method = new Method("Run", type, [], default);
        var value = new FunctionReferenceExpression(Node(), null, method, new FunctionType([], type));
        var call = new InvocationExpression(Node(), value, [], type, null, []);
        var failure = new ErrorExpression(Node(), [call]);
        var content = FlowContent.Open();

        var uses = BodyWalker.DescendantsAndSelf(failure).Select(node => SourceUse.Of(node)).ToArray();

        Assert.Equal([RunKind.Indirect, RunKind.Deferred], uses.SelectMany(use => use.Runs(content)).Select(run => run.Kind));
        Assert.Same(value, uses[2].Deferred);
        Assert.Empty(uses[2].PotentialCalls(new FlowGraphs()));
    }

    [Fact]
    public void ARangeWithTwoAbsoluteBoundsCanNameCountWithoutCallingIt()
    {
        var count = new Property("Count", type, default) { Getter = new PropertyAccessor() };
        var slice = new Method("Slice", type, [new Parameter("start", type), new Parameter("length", type)], default);
        var range = new RangeExpression(Node(), Literal(type, 1), Literal(type, 2), type);
        var index = new IndexExpression(Node(), Literal(type), range, type) { Slice = new CountedSlice(count, null, slice) };
        var use = SourceUse.Of(index);

        Assert.Equal([count.Getter, slice], use.PotentialCalls(new FlowGraphs()).Select(call => call.Callee));
        Assert.Same(slice, Assert.Single(use.Runs(FlowContent.Open())).Member);
    }

    [Fact]
    public void ACoalescingStoreReadsTheOldValueWithoutAnOperator()
    {
        var target = Target();
        var assignment = new AssignmentExpression(Node(), target, Literal(type), type, isCoalescing: true);
        var use = SourceUse.Of(assignment);

        Assert.Same(target, Assert.Single(use.Writes).OldRead);
        Assert.Equal([RunKind.Get, RunKind.Set], use.Runs(FlowContent.Open()).Select(run => run.Kind));
    }

    [Fact]
    public void AStoreFromTheEndStillReadsCountAtTheIndex()
    {
        var count = new Property("Count", type, default) { DeclaringType = type };
        var selected = new Indexer(type, [new Parameter("at", type)], default) { DeclaringType = type };
        var target = new IndexExpression(Node(12), new ThisExpression(Node(), type), Literal(type), type)
        {
            Indexer = selected,
            FromEnd = new CountedIndexer(selected, type, count),
        };
        var store = new AssignmentExpression(Node(), target, Literal(type), type);
        var writers = new Dictionary<object, Expression> { [target] = store };

        var members = SourceUse.MembersIn([store, target], writers);

        Assert.Equal([selected, count], members.Select(use => use.Member));
        Assert.Equal([AccessDirection.Write, AccessDirection.Read], members.Select(use => use.Direction));
        Assert.True(members[0].OnSelf);
        Assert.Same(selected, members[1].ImplicitThrough);
        Assert.All(members, use =>
        {
            Assert.Same(type, use.Receiver);
            Assert.Same(target.Node, use.At);
            Assert.Same(target, Assert.Single(use.About));
        });
    }

    [Fact]
    public void ADiscardStillNamesThePropertyOnTheNarrowedReceiver()
    {
        var narrowed = Class("Derived", type);
        var property = new Property("Item", type, default);
        var part = new PropertySubpattern(Node(15), property.Name, new CatchAllPattern(Node(), type, null), type, new PropertyResult(property, type, []));
        var pattern = new PropertyPattern(Node(), narrowed, [part]);

        var use = Assert.Single(SourceUse.MembersIn([pattern, part]));

        Assert.Null(SourceUse.Of(part).Tested);
        Assert.Same(property, use.Member);
        Assert.Same(narrowed, use.Receiver);
        Assert.Same(type, use.DeclaringAtSite);
        Assert.Same(part.Node, use.At);
        Assert.Equal(AccessDirection.Read, use.Direction);
        Assert.Empty(use.About);
    }

    [Fact]
    public void AnInitializerWriteBelongsToTheNewInstanceEvenWithoutASetter()
    {
        var property = new Property("Item", type, default);
        var member = new PropertyResult(property, type, []);
        var value = new ErrorExpression(Node(), []);
        var entry = new ObjectInitializerAssignment(Node(12), property.Name, value, type, member: member);
        var failed = new ObjectInitializerAssignment(Node(), property.Name, value, type, member: member) { IsTargetFailed = true };
        var creation = new NewExpression(Node(), type, [], null, [failed, entry], null);

        var use = Assert.Single(SourceUse.MembersIn([creation, failed, entry]));

        Assert.Same(property, use.Member);
        Assert.Same(type, use.Receiver);
        Assert.Same(entry.Node, use.At);
        Assert.Equal(AccessDirection.Write, use.Direction);
        Assert.Empty(use.About);
    }

    [Fact]
    public void DiscardedListElementsStillNameEachDeclaredReadOnce()
    {
        var count = new Property("Count", type, default);
        var item = new Indexer(type, [new Parameter("at", type)], default);
        var slice = new Method("Slice", type, [], default);
        var discard = new CatchAllPattern(Node(), type, null);
        var list = new ListPattern(Node(), [new(discard, false, type), new(discard, true, type)], type)
        {
            Reads = new CountedIndexer(item, type, count),
            Slice = new CountedSlice(count, null, slice),
        };

        var members = SourceUse.MembersIn([list]);

        Assert.Equal([count, item, slice], members.Select(use => use.Member));
        Assert.All(members, use =>
        {
            Assert.Same(list.Node, use.At);
            Assert.Same(type, use.Receiver);
            Assert.Same(list, use.ImplicitThrough);
            Assert.Equal(AccessDirection.Read, use.Direction);
            Assert.Empty(use.About);
        });
    }

    private MemberAccessExpression Target(bool byReference = false)
    {
        var property = new Property("P", type, new MemberModifiers { IsRef = byReference })
        {
            DeclaringType = type,
            Getter = new PropertyAccessor(),
            Setter = byReference ? null : new PropertyAccessor(),
        };
        return new MemberAccessExpression(Node(), Literal(type), property.Name, type, member: new PropertyResult(property, type, []));
    }
}