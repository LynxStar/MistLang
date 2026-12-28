using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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