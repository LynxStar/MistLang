using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableCallSeamTests
{
    private readonly UsesFragments u = new();
    private readonly LocalVariable g;
    private readonly LocalVariable e;

    public UsesTableCallSeamTests()
    {
        g = u.Local("g", u.Gauge);
        e = u.Local("e", u.F.Engine);
    }

    [Fact]
    public void AnArgumentFillsTheParameterTheBinderGaveItOnEitherSideOfAValuePack()
    {
        var log = u.Static("Log", u.F.Int32, new Parameter("number", u.F.Int32), new Parameter("args", u.Top) { IsFlattened = true }, UsesFragments.Taking("owned", u.Gauge));
        Expression one()
        {
            return HandBuiltModel.Literal(u.F.Int32, 1L);
        }

        var packed = u.At(UsesFragments.Call(log, null, one(), one(), one(), UsesFragments.Ref(g)));
        var empty = u.At(UsesFragments.Call(log, null, one(), UsesFragments.Ref(g)));

        Assert.Equal(["g:Move"], UsesFragments.Uses(packed));
        Assert.Equal(["g:Move"], UsesFragments.Uses(empty));
        Assert.Empty(UsesFragments.Refused([.. packed, .. empty]));
    }

    [Fact]
    public void EveryArgumentPastTheParametersFillsAFlattenedLastOne()
    {
        var print = u.Method(
            null, "Print", u.F.Int32, ThisTier.None, new MemberModifiers { IsStatic = true, IsClrProjected = true },
            new Parameter("format", u.Text), new Parameter("args", u.Top) { IsFlattened = true });
        var call = UsesFragments.Call(print, null, HandBuiltModel.Literal(u.Text, "{0}{1}"), UsesFragments.Ref(e), UsesFragments.Ref(u.Local("f", u.F.Engine)));

        Assert.Equal(["e:Move", "f:Move"], UsesFragments.Uses(u.At(call)));
    }

    [Fact]
    public void ACallOfAFunctionValueTakesNoOwnedValue()
    {
        var f = u.Local("f", u.Top);
        InvocationExpression invoke(Expression argument, IMistType parameter)
        {
            return new InvocationExpression(HandBuiltModel.Node(), UsesFragments.Ref(f), [argument], u.F.Int32, null, [parameter]);
        }

        var handed = u.At(invoke(UsesFragments.Ref(e), u.F.Engine));

        Assert.Equal([RowReason.Shared], UsesFragments.Refused(handed));
        Assert.Same(u.F.Engine, Assert.IsType<Parameter>(ReportFactFragments.Subject(handed)).Type);
        Assert.Empty(UsesFragments.Uses(handed));
        Assert.Empty(UsesFragments.Refused(u.At(invoke(HandBuiltModel.Literal(u.F.Int32, 1L), u.F.Int32))));
    }

    [Fact]
    public void AwaitingAValueTaskYieldsItsOwnedResultAndAwaitingATaskLeavesItUnproven()
    {
        InvocationExpression awaiting(string task)
        {
            var definition = u.F.Model.Type(task);
            var drop = new Method("Drop", u.F.Engine, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
            var t = u.Local("t", u.F.Model.Interner.GetOrCreateConstructedType(definition, [u.F.Engine]));

            return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), UsesFragments.Ref(t), "Drop", u.F.Engine), [], u.F.Engine, drop, []);
        }

        var fresh = awaiting("ValueTask<>");
        var made = Assert.Single(u.At(fresh));

        Assert.Empty(made.Refused);
        Assert.Equal(new Place(fresh), Assert.Single(made.Starts));
        Assert.Equal([RowReason.ClrResultUnproven], UsesFragments.Refused(u.At(awaiting("Task<>"))));
    }

    [Fact]
    public void ALocalBindsAPendingTaskWhenTheCallItIsDeclaredWithLendsUntilIt()
    {
        var poll = u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen);
        var bound = u.Local("t", u.Pending);
        var lifted = u.Local("l", u.Pending);
        var idle = u.Local("s", u.Pending);
        var view = u.View(HandBuiltModel.Block(
            LendFragments.Declare(bound, UsesFragments.Call(poll, UsesFragments.Ref(g))),
            LendFragments.Declare(lifted, new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(poll, UsesFragments.Ref(g)), u.Pending, isLift: false)),
            LendFragments.Declare(idle, UsesFragments.Call(u.Static("Sleep", u.Pending), null))));

        Assert.True(UsesTable.BindsPendingTask(bound, view));
        Assert.True(UsesTable.BindsPendingTask(lifted, view));
        Assert.False(UsesTable.BindsPendingTask(idle, view));
        Assert.False(UsesTable.BindsPendingTask(g, view));
    }

    [Fact]
    public void ALocalThatBindsAPendingTaskIsNotPassedByReference()
    {
        var t = u.Local("t", u.Pending);
        var s = u.Local("s", u.Pending);
        var bound = LendFragments.Declare(t, UsesFragments.Call(u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen), UsesFragments.Ref(g)));
        var slept = LendFragments.Declare(s, UsesFragments.Call(u.Static("Sleep", u.Pending), null));
        ImmutableArray<Call> passed(string tier, LocalVariable task)
        {
            var call = UsesFragments.Call(u.Static("Fill", u.F.Int32, UsesFragments.Taking(tier, u.Pending)), null, UsesFragments.Ref(task));

            return u.At(call, HandBuiltModel.Block(bound, slept, LendFragments.Run(call)));
        }

        var byRef = passed("ref", t);

        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(byRef));
        _ = Assert.IsType<LocalReferenceExpression>(Assert.Single(Assert.Single(byRef).Refused).At);
        Assert.Equal(new Lending(new Place(g), null), ReportFactFragments.Subject(byRef));
        Assert.Empty(UsesFragments.Uses(byRef));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(passed("out", t)));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(passed("readonly ref", t)));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(passed("borrowed ref", t)));
        Assert.Empty(UsesFragments.Refused(passed("ref", s)));
        Assert.Equal(["s:SlotBorrow"], UsesFragments.Uses(passed("ref", s)));
        Assert.Empty(UsesFragments.Refused(passed("", t)));
        Assert.Equal(["t:Read"], UsesFragments.Uses(passed("", t)));
    }

    [Fact]
    public void ABareCallInsideAnExtensionBlockIsMadeOnTheBlocksReceiver()
    {
        var self = u.Local("self", u.Gauge, Holder.Borrowed);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = self };
        var tune = new Method("Tune", u.F.Int32, [], default) { DeclaringBlock = block };
        var zero = new Method("Zero", u.F.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringBlock = block };
        u.Signs(tune, ThisTier.Borrowed);

        Assert.Equal(["self:Borrow"], UsesFragments.Uses(u.At(UsesFragments.Call(tune, null))));
        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(UsesFragments.Call(tune, UsesFragments.Ref(g)))));
        Assert.Empty(UsesFragments.Uses(u.At(UsesFragments.Call(zero, null))));
        Assert.Empty(UsesFragments.Refused(u.At(UsesFragments.Call(zero, null))));
    }

    [Fact]
    public void ACallWhoseResultNoExpressionStandsForStartsItAtTheRootItNamesAndIsNeverPending()
    {
        var loop = new ForEachStatement(u.Local("each", u.F.Engine), UsesFragments.Ref(u.Local("all", u.Top)), HandBuiltModel.Block());
        var walker = u.Method(u.Gauge, "GetEnumerator", u.F.Engine, ThisTier.Frozen);
        var receiver = new UsesTable.CallReceiver(Stands.Of(new Place(g)), loop.Collection, u.Gauge);
        var view = u.View(loop);

        var made = Assert.Single(UsesTable.CallOf(walker, view.Signatures.Of(walker), receiver, [], loop, view, new UsesTable.CallResult(loop, u.F.Engine)));
        var task = Assert.Single(UsesTable.CallOf(walker, view.Signatures.Of(walker), receiver, [], loop, view, new UsesTable.CallResult(loop, u.Pending)));

        Assert.Equal(new Place(loop), Assert.Single(made.Starts));
        Assert.Empty(task.Refused);
        Assert.Empty(task.Starts);
        Assert.Equal((UseAction.Freeze, null), (Assert.Single(task.Uses).Action, Assert.Single(task.Uses).Until));
    }
}