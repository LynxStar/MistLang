using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableEndsTests
{
    private readonly StatementUsesFragments s = new();
    private readonly UsesFragments u;
    private readonly LocalVariable g;

    public UsesTableEndsTests()
    {
        u = s.U;
        g = u.Local("g", u.Gauge);
    }

    private NewExpression Fresh()
    {
        return UsesFragments.New(u.F.Engine, null, []);
    }

    private ExpressionStatement Sunk(Expression value, string tier = "owned", IMistType? type = null)
    {
        return StatementUsesFragments.Run(UsesFragments.Call(s.Sink(tier, type), null, value));
    }

    [Fact]
    public void LeavingABlockEndsItsDiscardedTasksAndThenWhatItDeclaredInReverseOrder()
    {
        var a = u.Local("a", u.F.Engine);
        var f = u.Local("f", u.F.Engine, Holder.Frozen);
        var n = u.Local("n", u.F.Int32);
        var block = HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, Fresh()),
            StatementUsesFragments.Declare(f, UsesFragments.Ref(a)),
            new TupleDeconstructionStatement([n, u.Local("m", u.F.Int32)], UsesFragments.Ref(u.Local("pair", u.Top))));

        var left = s.At(FlowStepKind.Leave, block);

        Assert.Equal([["~Block"], ["~m"], ["~n"], ["~f"], ["~a", "a:End"]], StatementUsesFragments.Told(left));
        Assert.Same(block.Statements[0], Assert.Single(left[4].Uses).At);
    }

    [Fact]
    public void TheBodysOwnedParametersEndAfterItsLocalsInReverseOrder()
    {
        var first = u.Local("first", u.F.Engine);
        var lent = u.Local("lent", u.F.Engine, Holder.Borrowed);
        var last = u.Local("last", u.F.Engine);
        var body = HandBuiltModel.Block(StatementUsesFragments.Declare(u.Local("a", u.F.Engine), Fresh()));
        var inner = HandBuiltModel.Block();
        var outer = HandBuiltModel.Block(inner);

        Assert.Equal(
            [["~Block"], ["~a", "a:End"], ["~last", "last:End"], ["~first", "first:End"]],
            StatementUsesFragments.Told(s.At(FlowStepKind.Leave, body, null, null, first, lent, last)));
        Assert.Equal([["~Block"]], StatementUsesFragments.Told(s.At(FlowStepKind.Leave, inner, outer, null, first)));
    }

    [Fact]
    public void ABorrowedNameOfAStructEndsTheCopyItHoldsAndATaskLocalIsAwaited()
    {
        var b = u.Local("b", u.Blade, Holder.Borrowed);
        var t = u.Local("t", u.Pending);
        var block = HandBuiltModel.Block(
            StatementUsesFragments.Declare(b, UsesFragments.Ref(u.Local("k", u.Blade))),
            StatementUsesFragments.Declare(t, UsesFragments.Call(u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen), UsesFragments.Ref(g))));

        var left = s.At(FlowStepKind.Leave, block);

        Assert.Equal([["~Block"], ["~t"], ["~b", "b:End"]], StatementUsesFragments.Told(left));
        Assert.Equal(Holder.Owner, Assert.Single(left[2].Uses).Holder);
    }

    [Fact]
    public void AForLeavesTheScopeOfItsInitializerAndAForEachBodyEndsTheLoopVariableEachRound()
    {
        var i = u.Local("i", u.F.Engine);
        var each = u.Local("each", u.F.Engine);
        var counted = new ForStatement(StatementUsesFragments.Declare(i, Fresh()), null, null, HandBuiltModel.Block());
        var loop = s.Loop(each, UsesFragments.Ref(g), HandBuiltModel.Block());

        Assert.Equal([["~i", "i:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.Leave, counted)));
        Assert.Empty(s.At(FlowStepKind.End, counted));
        Assert.Equal([["~Block"], ["~each", "each:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.Leave, loop.Body, loop)));
    }

    [Fact]
    public void TheLoopVariableOfAForEachEndsAfterEverythingItsBodyDeclared()
    {
        var each = u.Local("each", u.F.Engine);
        var loop = s.Loop(each, UsesFragments.Ref(g), HandBuiltModel.Block(
            StatementUsesFragments.Declare(u.Local("f", u.F.Engine, Holder.Frozen), UsesFragments.Ref(each))));

        Assert.Equal([["~Block"], ["~f"], ["~each", "each:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.Leave, loop.Body, loop)));
        Assert.True(s.Walk(HandBuiltModel.Block(loop), g).IsClean);
    }

    [Fact]
    public void AStatementEndsEveryTemporaryOfItsExpressionLatestFirst()
    {
        var both = u.Static("Both", u.F.Int32, UsesFragments.Taking("frozen", u.F.Engine), UsesFragments.Taking("owned", u.F.Engine));
        var looked = Fresh();
        var sunk = Fresh();
        var statement = StatementUsesFragments.Run(UsesFragments.Call(both, null, looked, sunk));

        var ended = s.At(FlowStepKind.End, statement);

        Assert.Equal([new Place(sunk), new Place(looked)], ended.Select(call => Assert.Single(call.Uses).Place));
        Assert.All(ended, call => Assert.Equal(UseAction.End, call.Uses[0].Action));
        Assert.Same(sunk, ended[0].Uses[0].At);
    }

    [Fact]
    public void AConditionEndsItsTemporariesAndItsStatementEndsTheNamesItsPatternsBound()
    {
        var owner = u.Local("n", u.F.Engine);
        var lease = u.Local("f", u.F.Engine, Holder.Frozen);
        var check = UsesFragments.Call(s.Sink("frozen"), null, Fresh());
        IsPatternExpression bound(LocalVariable name)
        {
            return new IsPatternExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), new TypeTestPattern(HandBuiltModel.Node(), name.Type, name), u.F.Int32);
        }

        var tested = new IfStatement(check, HandBuiltModel.Block(), null);
        var looped = new WhileStatement(check, HandBuiltModel.Block());
        var counted = new ForStatement(null, check, null, HandBuiltModel.Block());
        var owning = new IfStatement(bound(owner), HandBuiltModel.Block(), null, conditionBinds: true);
        var leasing = new WhileStatement(bound(lease), HandBuiltModel.Block(), conditionBinds: true);
        var stepping = new ForStatement(null, bound(owner), null, HandBuiltModel.Block());
        var viewing = new ForStatement(null, bound(lease), null, HandBuiltModel.Block());

        Assert.Equal([["tmp:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, check, tested)));
        Assert.Equal([["tmp:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, check, looped)));
        Assert.Equal([["tmp:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, check, counted)));
        Assert.Empty(s.At(FlowStepKind.End, tested));
        Assert.Equal([["~n", "n:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, owning)));
        Assert.Equal([["~f"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, leasing)));
        Assert.Equal([["~n", "n:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, stepping)));
        Assert.Equal([["~f"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, viewing)));
    }

    [Fact]
    public void AConditionOrAGuardEndsNoNameItsPatternBoundAndReleasesNothing()
    {
        IsPatternExpression bound()
        {
            return new IsPatternExpression(
                HandBuiltModel.Node(), UsesFragments.Ref(g), new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, u.Local("f", u.F.Engine, Holder.Frozen)), u.F.Int32);
        }

        var tested = bound();
        var counted = bound();
        var guarded = bound();
        var test = new IfStatement(tested, HandBuiltModel.Block(), null, conditionBinds: true);
        var loop = new ForStatement(null, counted, null, HandBuiltModel.Block());
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), u.F.Int32, null), guarded, HandBuiltModel.Literal(u.F.Int32, 1L));

        Assert.Empty(s.At(FlowStepKind.End, tested, test));
        Assert.Empty(s.At(FlowStepKind.End, counted, loop));
        Assert.Empty(s.At(FlowStepKind.End, guarded, arm));
    }

    [Fact]
    public void TheEndAtALoopsExitEndsTheNameItsConditionBoundOnThePathABreakDidNotAlreadyEndItOn()
    {
        var c = u.Local("c", u.F.Int32);
        var e = u.Local("e", u.F.Engine);
        var kept = u.Local("kept", u.F.Engine);
        IsPatternExpression bound(LocalVariable from, LocalVariable name, bool moves)
        {
            return new IsPatternExpression(
                HandBuiltModel.Node(), UsesFragments.Ref(from), new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, name) { MovesScrutinee = moves }, u.F.Int32);
        }

        BinaryExpression both(Expression left)
        {
            return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalAnd, UsesFragments.Ref(c), u.F.Int32);
        }

        var n = u.Local("n", u.F.Engine);
        var lending = new WhileStatement(both(bound(e, u.Local("f", u.F.Engine, Holder.Frozen), moves: false)), HandBuiltModel.Block(new BreakStatement()), conditionBinds: true);
        var owning = new WhileStatement(both(bound(kept, n, moves: true)), HandBuiltModel.Block(Sunk(UsesFragments.Ref(n)), new BreakStatement()), conditionBinds: true);

        Assert.True(s.Walk(HandBuiltModel.Block(lending, Sunk(UsesFragments.Ref(e))), e).IsClean);
        Assert.True(s.Walk(HandBuiltModel.Block(owning), kept).IsClean);
    }

    [Fact]
    public void AnExpressionThatIsAMembersWholeBodyIsReturnedBeforeItsTemporariesAndItsParametersEnd()
    {
        var p = u.Local("p", u.F.Engine);
        var lease = u.Local("l", u.F.Engine, Holder.Frozen);
        var named = UsesFragments.Ref(p);
        var made = UsesFragments.Call(u.Static("Make", u.F.Engine), null);
        var field = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), u.Gauge), u.Inner);

        Assert.Equal([["~p", "p:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, named, null, null, p)));

        s.Returns = new BodyResult(u.F.Engine, IsRef: false);

        Assert.Equal([["p:Move"], ["~p", "p:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, named, null, null, p)));
        Assert.Equal([["tmp:Move"], ["tmp:End"], ["~p", "p:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, made, null, null, p)));
        Assert.True(s.Walk(named, p).IsClean);
        Assert.True(s.Walk(made, p).IsClean);

        var kept = Assert.Single(s.Walk(UsesFragments.Ref(lease)).Uses);
        var refused = Assert.Single(s.Walk(field).Uses);

        Assert.Equal((UseAction.Move, Holder.Frozen), (kept.Use.Action, kept.Holder));
        Assert.Equal((field, UseAction.Move, Holder.Borrowed), (refused.Use.At, refused.Use.Action, refused.Holder));

        s.Returns = new BodyResult(u.Top, IsRef: false);

        Assert.Equal([["!Shared"], ["~p", "p:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, named, null, null, p)));

        s.Returns = new BodyResult(u.F.Engine, IsRef: true);

        Assert.Equal([["!OwnedLocationAliasedByRef"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, field)));
    }

    [Fact]
    public void ARootExpressionEndsItsTemporariesAndThenTheOwnedParametersWhereItIsTheBody()
    {
        var p = u.Local("p", u.F.Engine);
        var body = UsesFragments.Call(s.Sink("frozen"), null, Fresh());
        var step = UsesFragments.Call(s.Sink("frozen"), null, Fresh());
        var loop = new ForStatement(null, null, step, HandBuiltModel.Block());

        Assert.Equal([["tmp:End"], ["~p", "p:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, body, null, null, p)));
        Assert.Equal([["tmp:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, step, loop, null, p)));
    }

    [Fact]
    public void AForEachEndsItsEnumeratorAndTheTemporariesOfItsCollectionWhereTheLoopExits()
    {
        var made = UsesFragments.Call(u.Static("Make", u.Gauge), null);
        var loop = s.Loop(u.Local("each", u.F.Engine), made, HandBuiltModel.Block());
        var supplied = new ForEachStatement(u.Local("n", u.F.Int32), UsesFragments.Ref(u.Local("all", u.Top)), HandBuiltModel.Block());

        var ended = s.At(FlowStepKind.End, loop);

        Assert.Equal([["enumerator:End"], ["tmp:End"]], StatementUsesFragments.Told(ended));
        Assert.Equal([new Place(loop), new Place(made)], ended.Select(call => call.Uses[0].Place));
        Assert.Empty(s.At(FlowStepKind.End, supplied));
    }

    [Fact]
    public void ALeaseNamesGrantEndsBeforeTheValueItWasLentFromEnds()
    {
        var a = u.Local("a", u.F.Engine);
        var body = HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, Fresh()),
            StatementUsesFragments.Declare(u.Local("f", u.F.Engine, Holder.Frozen), UsesFragments.Ref(a)));

        Assert.True(s.Walk(body).IsClean);
    }

    [Fact]
    public void AValueIsNotMovedWhileANameDeclaredFromItHoldsALease()
    {
        var a = u.Local("a", u.F.Engine);
        var taken = UsesFragments.Ref(a);
        var body = HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, Fresh()),
            StatementUsesFragments.Declare(u.Local("f", u.F.Engine, Holder.Frozen), UsesFragments.Ref(a)),
            Sunk(taken));

        var walked = s.Walk(body);

        Assert.Same(taken, Assert.Single(walked.Uses).Use.At);
        Assert.Empty(walked.Exit.Grants);
    }

    [Fact]
    public void AnEarlyReturnEndsEveryScopeItLeavesInnermostFirst()
    {
        var a = u.Local("a", u.F.Engine);
        var inner = HandBuiltModel.Block(
            StatementUsesFragments.Declare(u.Local("f", u.F.Engine, Holder.Borrowed), UsesFragments.Ref(a)),
            new ReturnStatement(null, null));
        var body = HandBuiltModel.Block(StatementUsesFragments.Declare(a, Fresh()), inner, Sunk(UsesFragments.Ref(a)));

        Assert.True(s.Walk(body, u.Local("p", u.F.Engine)).IsClean);
    }

    [Fact]
    public void ATemporaryStillLentWhereItsStatementEndsIsRefusedThereAndOneMovedIntoACallLeavesNoMark()
    {
        var poll = u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Borrowed);
        var lent = UsesFragments.New(u.Gauge, null, []);

        var held = s.Walk(HandBuiltModel.Block(StatementUsesFragments.Run(UsesFragments.Call(poll, lent))));
        var refused = Assert.Single(held.Uses);

        Assert.Equal((UseAction.End, new Place(lent)), (refused.Use.Action, refused.Use.Place));
        Assert.True(refused.Lent.HasValue);
        Assert.Empty(held.Exit.Grants);
        Assert.True(s.Walk(HandBuiltModel.Block(Sunk(Fresh()))).IsClean);
    }

    [Fact]
    public void ALoopBodyThatDeclaresAndMovesALocalEachRoundIsNotRefused()
    {
        var c = u.Local("c", u.F.Int32);
        var a = u.Local("a", u.F.Engine);
        var kept = u.Local("kept", u.F.Engine);
        var again = UsesFragments.Ref(kept);
        var each = new WhileStatement(UsesFragments.Ref(c), HandBuiltModel.Block(StatementUsesFragments.Declare(a, Fresh()), Sunk(UsesFragments.Ref(a))));
        var once = new WhileStatement(UsesFragments.Ref(c), HandBuiltModel.Block(Sunk(again)));

        Assert.True(s.Walk(HandBuiltModel.Block(each)).IsClean);
        Assert.Same(again, Assert.Single(s.Walk(HandBuiltModel.Block(StatementUsesFragments.Declare(kept, Fresh()), once)).Uses).Use.At);
    }

    [Fact]
    public void ABreakLeavesTheLoopsBodyEndingALeaseNamesGrantBeforeTheValueItWasLentFrom()
    {
        var c = u.Local("c", u.F.Int32);
        var a = u.Local("a", u.F.Engine);
        var loop = new WhileStatement(UsesFragments.Ref(c), HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, Fresh()),
            StatementUsesFragments.Declare(u.Local("f", u.F.Engine, Holder.Frozen), UsesFragments.Ref(a)),
            new BreakStatement()));

        Assert.True(s.Walk(HandBuiltModel.Block(loop)).IsClean);
    }

    [Fact]
    public void AParameterMovedOnOnePathEndsWhereTheBodyExitsWithoutARefusal()
    {
        var p = u.Local("p", u.F.Engine);
        var c = u.Local("c", u.F.Int32);
        var body = HandBuiltModel.Block(new IfStatement(UsesFragments.Ref(c), HandBuiltModel.Block(Sunk(UsesFragments.Ref(p))), null));

        Assert.True(s.Walk(body, p).IsClean);
    }

    [Fact]
    public void ATaskIsAwaitedBeforeTheValueItHoldsAGrantFromEnds()
    {
        var poll = u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Borrowed);
        var bound = HandBuiltModel.Block(
            StatementUsesFragments.Declare(g, UsesFragments.New(u.Gauge, null, [])),
            StatementUsesFragments.Declare(u.Local("t", u.Pending), UsesFragments.Call(poll, UsesFragments.Ref(g))));
        var discarded = HandBuiltModel.Block(
            StatementUsesFragments.Declare(g, UsesFragments.New(u.Gauge, null, [])),
            StatementUsesFragments.Run(UsesFragments.Call(poll, UsesFragments.Ref(g))));

        Assert.True(s.Walk(bound).IsClean);
        Assert.True(s.Walk(discarded).IsClean);
    }

    [Fact]
    public void ALeaseOfAStructDeclaredFromATemporaryIsRefusedWhereTheTemporaryEnds()
    {
        var fresh = UsesFragments.New(u.Blade, null, []);
        var body = HandBuiltModel.Block(StatementUsesFragments.Declare(u.Local("f", u.Blade, Holder.Frozen), fresh));

        var refused = Assert.Single(s.Walk(body).Uses);

        Assert.Equal((UseAction.End, new Place(fresh)), (refused.Use.Action, refused.Use.Place));
        Assert.True(refused.Lent.HasValue);
    }

    [Fact]
    public void AForEachLeavesNoMarkOfAnItemOrOfALoopVariableItsBodyMovedAndABreakOutOfOneIsNotRefused()
    {
        var each = u.Local("each", u.F.Engine);
        var loop = s.Loop(each, UsesFragments.Ref(g), HandBuiltModel.Block(Sunk(UsesFragments.Ref(each))));
        var kept = s.Loop(u.Local("item", u.F.Engine), UsesFragments.Ref(g), HandBuiltModel.Block(new BreakStatement()));

        Assert.True(s.Walk(HandBuiltModel.Block(StatementUsesFragments.Declare(g, UsesFragments.New(u.Gauge, null, [])), loop)).IsClean);
        Assert.True(s.Walk(HandBuiltModel.Block(kept), g).IsClean);
    }

    [Fact]
    public void ADeconstructedTupleIsMovedAndEachNameEndsWithItsScope()
    {
        var p = u.Local("p", s.Pair);
        var a = u.Local("a", u.F.Engine);
        var again = UsesFragments.Ref(p);
        var made = new TupleDeconstructionStatement([a, u.Local("n", u.F.Int32)], UsesFragments.Call(u.Static("MakePair", s.Pair), null));
        var taken = new TupleDeconstructionStatement([u.Local("b", u.F.Engine), u.Local("m", u.F.Int32)], UsesFragments.Ref(p));

        Assert.True(s.Walk(HandBuiltModel.Block(made, Sunk(UsesFragments.Ref(a)))).IsClean);
        Assert.Equal(new Place(p), Assert.Single(s.Walk(HandBuiltModel.Block(taken, Sunk(again, "frozen", s.Pair)), p).Uses).Moved);
    }
}