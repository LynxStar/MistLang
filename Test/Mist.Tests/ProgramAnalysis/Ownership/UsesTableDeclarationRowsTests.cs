using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableDeclarationRowsTests
{
    private readonly StatementUsesFragments s = new();
    private readonly UsesFragments u;
    private readonly LocalVariable e;
    private readonly LocalVariable g;

    public UsesTableDeclarationRowsTests()
    {
        u = s.U;
        e = u.Local("e", u.F.Engine);
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void AnOwnerMovesTheValueItIsDeclaredFromAndATemporaryOfItsInitializerEndsThere()
    {
        var named = s.Declared(StatementUsesFragments.Declare(u.Local("a", u.F.Engine), UsesFragments.Ref(e)));
        var fresh = s.Declared(StatementUsesFragments.Declare(u.Local("b", u.F.Engine), UsesFragments.New(u.F.Engine, null, [])));
        var lent = s.Declared(StatementUsesFragments.Declare(
            u.Local("n", u.F.Int32), UsesFragments.Call(s.Sink("frozen"), null, UsesFragments.New(u.F.Engine, null, []))));

        Assert.Equal([["e:Move", "+a"]], StatementUsesFragments.Told(named));
        Assert.Equal([["tmp:Move", "+b"], ["tmp:End"]], StatementUsesFragments.Told(fresh));
        Assert.Equal([["+n"], ["tmp:End"]], StatementUsesFragments.Told(lent));
    }

    [Fact]
    public void AnOwnerDeclaredFromALeaseNameTakesTheCloneTheCheckDecidedOnAndFromAnOwnerMovesIt()
    {
        var b = u.Local("b", u.F.Engine, Holder.Borrowed);
        var cloned = s.Declared(StatementUsesFragments.Declare(u.Local("a", u.F.Engine), new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(b))));
        var moved = s.Declared(StatementUsesFragments.Declare(u.Local("c", u.F.Engine), new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(e))));

        Assert.Equal([["b:LiveView", "+tmp"], ["tmp:Move", "+a"], ["tmp:End"]], StatementUsesFragments.Told(cloned));
        Assert.Equal([["e:Move", "+c"]], StatementUsesFragments.Told(moved));
    }

    [Fact]
    public void ALeaseLocalMayBeDeclaredFromAValueAScopeHoldsUnderNoName()
    {
        var lease = u.Local("f", u.F.Engine, Holder.Frozen);
        var declared = StatementUsesFragments.Declare(lease, UsesFragments.Ref(e));
        var scope = new WithBlockStatement(UsesFragments.Ref(e), HandBuiltModel.Block(declared), null);

        var made = Assert.Single(s.Declared(declared, scope));
        var lent = Assert.Single(made.Uses);

        Assert.Equal((new Place(new Installed(scope, Holder.Borrowed)), UseAction.Freeze, lease), (lent.Place, lent.Action, lent.Until));
        Assert.Empty(made.Refused);
    }

    [Fact]
    public void ALeaseLocalIsGrantedItsSourceUntilTheNamesScopeEnds()
    {
        void granted(Holder tier, UseAction action)
        {
            var lease = u.Local("f", u.F.Engine, tier);
            var made = Assert.Single(s.Declared(StatementUsesFragments.Declare(lease, UsesFragments.Ref(e))));
            var use = Assert.Single(made.Uses);

            Assert.Equal((new Place(e), action, lease), (use.Place, use.Action, use.Until));
            Assert.Equal(new Place(lease), Assert.Single(made.Starts));
        }

        var held = u.Local("h", u.F.Engine, Holder.Frozen);
        var ofThis = Assert.Single(s.Declared(StatementUsesFragments.Declare(held, new FieldReferenceExpression(HandBuiltModel.Node(), u.Inner))));

        granted(Holder.Borrowed, UseAction.Borrow);
        granted(Holder.Frozen, UseAction.Freeze);
        granted(Holder.ReadonlyRef, UseAction.LiveView);
        Assert.Equal(["this.Inner:Freeze", "+h"], StatementUsesFragments.Told(ofThis));
        Assert.Same(held, Assert.Single(ofThis.Uses).Until);
    }

    [Fact]
    public void ALeaseOfAClassTypeIsNotDeclaredFromAValueNothingOwns()
    {
        var make = UsesFragments.Call(u.Static("Make", u.Gauge), null);
        var fresh = s.Declared(StatementUsesFragments.Declare(u.Local("f", u.F.Engine, Holder.Frozen), UsesFragments.New(u.F.Engine, null, [])));
        var inside = s.Declared(StatementUsesFragments.Declare(u.Local("i", u.F.Engine, Holder.Borrowed), OwnedSlotFragments.Access(make, u.Inner)));
        var bare = s.Declared(StatementUsesFragments.Declare(u.Local("b", u.F.Engine, Holder.Frozen)));
        var absent = s.Declared(StatementUsesFragments.Declare(
            u.Local("v", u.F.Engine, Holder.Frozen), new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, u.F.Engine)));
        var unassigned = s.Declared(StatementUsesFragments.Declare(u.Local("o", u.F.Engine)));

        Assert.Equal([RowReason.LeaseOfUnownedValue], UsesFragments.Refused(fresh));
        Assert.Equal([RowReason.LeaseOfUnownedValue], UsesFragments.Refused(inside));
        Assert.Equal([RowReason.LeaseOfUnownedValue], UsesFragments.Refused(bare));
        Assert.Equal(["f", "i", "b"], new[] { fresh, inside, bare }.Select(refused => Assert.IsType<LocalVariable>(ReportFactFragments.Subject(refused)).Name));
        Assert.Equal([["+f", "!LeaseOfUnownedValue"], ["tmp:End"]], StatementUsesFragments.Told(fresh));
        Assert.Equal([["+v", "!LeaseOfUnownedValue"]], StatementUsesFragments.Told(absent));
        Assert.Empty(UsesFragments.Refused(unassigned));
        Assert.Equal([["+o"]], StatementUsesFragments.Told(unassigned));
    }

    [Fact]
    public void AStructLoanHoldsItsSourceUntilTheNameEnds()
    {
        var k = u.Local("k", u.Blade);
        var borrowed = u.Local("b", u.Blade, Holder.Borrowed);
        var lent = Assert.Single(s.Declared(StatementUsesFragments.Declare(borrowed, UsesFragments.Ref(k))));
        var taken = s.Declared(StatementUsesFragments.Declare(u.Local("c", u.Blade, Holder.Borrowed), UsesFragments.New(u.Blade, null, [])));
        var frozen = u.Local("f", u.Blade, Holder.Frozen);
        var viewed = Assert.Single(s.Declared(StatementUsesFragments.Declare(frozen, UsesFragments.Ref(k))));

        Assert.Equal(["k:Borrow", "+b"], StatementUsesFragments.Told(lent));
        Assert.Same(borrowed, Assert.Single(lent.Uses).Until);
        Assert.Equal([["tmp:Move", "+c"], ["tmp:End"]], StatementUsesFragments.Told(taken));
        Assert.Equal(["k:Freeze", "+f"], StatementUsesFragments.Told(viewed));
        Assert.Same(frozen, Assert.Single(viewed.Uses).Until);
    }

    [Fact]
    public void AnOwnedValueDeclaredIntoAnOrdinaryTypeIsRefusedAndMakesNoUse()
    {
        var shared = s.Declared(StatementUsesFragments.Declare(u.Local("o", u.Top), UsesFragments.Ref(e)));

        Assert.Equal([RowReason.Shared], UsesFragments.Refused(shared));
        Assert.Equal("o", Assert.IsType<LocalVariable>(ReportFactFragments.Subject(shared)).Name);
        Assert.Empty(UsesFragments.Uses(shared));
    }

    [Fact]
    public void ARefLocalNamesNoLocationOfAnOwnedValueAndAReadonlyRefViewsACopyableField()
    {
        var field = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V);
        var viewing = s.Alias("v", u.F.Int32, isReadonly: true);
        var viewed = StatementUsesFragments.Declare(viewing, field);
        var made = Assert.Single(s.Declared(viewed));

        var whole = s.Declared(StatementUsesFragments.Declare(s.Alias("r", u.F.Engine, isReadonly: false), UsesFragments.Ref(e)));
        var part = s.Declared(StatementUsesFragments.Declare(s.Alias("w", u.F.Int32, isReadonly: false), OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V)));
        var lease = s.Declared(StatementUsesFragments.Declare(s.Alias("l", u.F.Engine, isReadonly: true, Holder.ReadonlyRef), UsesFragments.Ref(e)));

        Assert.Equal([RowReason.OwnedLocationAliasedByRef], UsesFragments.Refused(whole));
        Assert.Equal([RowReason.OwnedLocationAliasedByRef], UsesFragments.Refused(part));
        Assert.Equal("r", Assert.IsType<LocalVariable>(ReportFactFragments.Subject(whole)).Name);
        Assert.Empty(UsesFragments.Uses([.. whole, .. part]));
        Assert.Equal(["g.V:LiveView", "+v"], StatementUsesFragments.Told(made));
        Assert.Same(viewing, Assert.Single(made.Uses).Until);
        Assert.Empty(s.At(FlowStepKind.Evaluate, field, viewed));
        Assert.Equal([["e:LiveView", "+l"]], StatementUsesFragments.Told(lease));
    }

    [Fact]
    public void ALocalThatBindsAPendingTaskIsViewedUntilItsAwaitInACallAfterTheOneThatStartsIt()
    {
        var poll = u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen);
        var t = u.Local("t", u.Pending);
        var bound = StatementUsesFragments.Declare(t, UsesFragments.Call(poll, UsesFragments.Ref(g)));
        var idle = StatementUsesFragments.Declare(u.Local("s", u.Pending), UsesFragments.Call(u.Static("Sleep", u.Pending), null));
        var aliased = StatementUsesFragments.Declare(s.Alias("r", u.Pending, isReadonly: true), UsesFragments.Ref(t));
        var copied = StatementUsesFragments.Declare(u.Local("c", u.Pending), UsesFragments.Ref(t));
        var body = HandBuiltModel.Block(bound, idle, aliased, copied);

        var held = s.Declared(bound, body);

        Assert.Equal([["+t"], ["t:LiveView"]], StatementUsesFragments.Told(held));
        Assert.Same(t, Assert.Single(held[1].Uses).Until);
        Assert.Equal([["+s"]], StatementUsesFragments.Told(s.Declared(idle, body)));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(s.Declared(aliased, body)));
        Assert.Equal(new Lending(new Place(g), null), ReportFactFragments.Subject(s.Declared(aliased, body)));
        Assert.Equal([["t:Read", "+c"]], StatementUsesFragments.Told(s.Declared(copied, body)));
    }

    [Fact]
    public void ADeconstructionFromAnOwnerMovesTheWholeTupleOnItsFirstStepAndEachNameStartsLive()
    {
        var p = u.Local("p", s.Pair);
        var a = u.Local("a", u.F.Engine);
        var n = u.Local("n", u.F.Int32);
        var taken = new TupleDeconstructionStatement([a, n], UsesFragments.Ref(p));
        var made = new TupleDeconstructionStatement([a, n], UsesFragments.Call(u.Static("MakePair", s.Pair), null));

        Assert.Equal([["p:Move"], ["+a"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, taken, variable: a)));
        Assert.Equal([["+n"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, taken, variable: n)));
        Assert.Equal([["tmp:Move"], ["+a"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, made, variable: a)));
        Assert.Equal([["+n"], ["tmp:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, made, variable: n)));
    }

    [Fact]
    public void ADeconstructionFromALeaseDeclaresEachNameFromItsElementAtTheNamesTier()
    {
        var p = u.Local("p", s.Pair, Holder.Borrowed);
        var f = u.Local("f", u.F.Engine, Holder.Frozen);
        var n = u.Local("n", u.F.Int32);
        var lent = new TupleDeconstructionStatement([f, n], UsesFragments.Ref(p));
        var owning = new TupleDeconstructionStatement([u.Local("a", u.F.Engine), n], UsesFragments.Ref(p));
        var slot = u.Local("slot", s.Pair, Holder.BorrowedRef);
        var slotted = new TupleDeconstructionStatement([f, n], UsesFragments.Ref(slot));
        var o = u.Local("o", u.Top);
        var plain = new TupleDeconstructionStatement([f, o], UsesFragments.Ref(u.Local("mixed", OwnedSlotFragments.Tuple(u.F.Engine, u.Top), Holder.Borrowed)));

        var first = Assert.Single(s.At(FlowStepKind.Introduce, lent, variable: f));

        Assert.Equal(["p.0:Freeze", "+f"], StatementUsesFragments.Told(first));
        Assert.Same(f, Assert.Single(first.Uses).Until);
        Assert.Equal([["p.1:Read"], ["+n"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, lent, variable: n)));
        Assert.Equal([["p.0:Move", "+a"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, owning, variable: owning.Targets[0])));
        Assert.Equal([["slot.0:Freeze", "+f"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, slotted, variable: f)));
        Assert.Equal([["slot.1:Read"], ["+n"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, slotted, variable: n)));
        Assert.True(s.Walk(HandBuiltModel.Block(slotted), slot).IsClean);
        Assert.Equal([["mixed.1:Read"], ["+o"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, plain, variable: o)));
    }

    [Fact]
    public void AnElementConversionIsACallMadeOnTheFirstStepBeforeTheTupleIsMoved()
    {
        var both = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Engine);
        var measure = new CastOperator(u.F.Int32, UsesFragments.Taking("frozen", u.F.Engine), true, new MemberModifiers { IsStatic = true }) { DeclaringType = u.F.Engine };
        var conversion = new ImplicitConversionExpression(
            HandBuiltModel.Node(), new ElementReadExpression(HandBuiltModel.Node(), u.F.Engine), u.F.Int32, [new ConversionFunction(measure, u.F.Engine, u.F.Int32)]);
        var a = u.Local("a", u.F.Engine);
        var m = u.Local("m", u.F.Int32);
        var taken = new TupleDeconstructionStatement([a, m], UsesFragments.Ref(u.Local("p", both)), [null, conversion]);

        Assert.Equal([["p.1:Freeze"], ["p:Move"], ["+a"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, taken, variable: a)));
        Assert.Equal([["+m"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, taken, variable: m)));
    }

    [Fact]
    public void AReturnMovesItsValueAndEndsTheTemporariesOfItsOwnExpression()
    {
        var named = s.At(FlowStepKind.Evaluate, new ReturnStatement(UsesFragments.Ref(e), u.F.Engine));
        var fresh = s.At(FlowStepKind.Evaluate, new ReturnStatement(UsesFragments.New(u.F.Engine, null, []), u.F.Engine));
        var counted = s.At(FlowStepKind.Evaluate, new ReturnStatement(UsesFragments.Call(s.Sink("frozen"), null, UsesFragments.New(u.F.Engine, null, [])), u.F.Int32));

        Assert.Equal([["e:Move"]], StatementUsesFragments.Told(named));
        Assert.Equal([["tmp:Move"], ["tmp:End"]], StatementUsesFragments.Told(fresh));
        Assert.Equal([[], ["tmp:End"]], StatementUsesFragments.Told(counted));
        Assert.Empty(s.At(FlowStepKind.Evaluate, new ReturnStatement(null, null)));
        Assert.Empty(s.At(FlowStepKind.Evaluate, new BreakStatement()));
    }

    [Fact]
    public void AReturnByReferenceNamesNoLocationOfAnOwnedValueAndAnOrdinaryReturnTypeTakesNone()
    {
        var field = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V);
        var part = new ReturnStatement(field, u.F.Int32, isRef: true);
        var whole = s.At(FlowStepKind.Evaluate, new ReturnStatement(UsesFragments.Ref(e), u.F.Engine, isRef: true));
        var shared = s.At(FlowStepKind.Evaluate, new ReturnStatement(UsesFragments.Ref(e), u.Top));

        Assert.Equal([RowReason.OwnedLocationAliasedByRef], UsesFragments.Refused(whole));
        Assert.Same(u.F.Engine, ReportFactFragments.Subject(whole));
        Assert.Equal([RowReason.OwnedLocationAliasedByRef], UsesFragments.Refused(s.At(FlowStepKind.Evaluate, part)));
        Assert.Empty(s.At(FlowStepKind.Evaluate, field, part));
        Assert.Equal([RowReason.Shared], UsesFragments.Refused(shared));
        Assert.Empty(UsesFragments.Uses([.. whole, .. shared]));
    }

    [Fact]
    public void ATaskLocalThatIsReturnedIsMovedAndOneThatHoldsAGrantIsNotReturnedByReference()
    {
        var t = u.Local("t", u.Pending);
        var bound = StatementUsesFragments.Declare(t, UsesFragments.Call(u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen), UsesFragments.Ref(g)));
        var plain = new ReturnStatement(UsesFragments.Ref(t), u.Pending);
        var aliased = new ReturnStatement(UsesFragments.Ref(t), u.Pending, isRef: true);

        Assert.Equal([["t:Move"]], StatementUsesFragments.Told(s.At(FlowStepKind.Evaluate, plain, HandBuiltModel.Block(bound, plain))));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(s.At(FlowStepKind.Evaluate, aliased, HandBuiltModel.Block(bound, aliased))));
        Assert.Equal(new Lending(new Place(g), null), ReportFactFragments.Subject(s.At(FlowStepKind.Evaluate, aliased, HandBuiltModel.Block(bound, aliased))));
        Assert.True(Assert.Single(s.Walk(HandBuiltModel.Block(StatementUsesFragments.Declare(g, UsesFragments.New(u.Gauge, null, [])), bound, plain)).Uses).Lent.HasValue);
    }

    [Fact]
    public void AFailingPropagationInsideAStatementThatHasAnEndStepEndsNothingAtItsReturn()
    {
        var results = new ResultModel();
        var failing = results.Propagate(UsesFragments.Ref(new LocalVariable("r", results.Result(results.Integer, results.Text))), null);

        Assert.Equal([[]], StatementUsesFragments.Told(s.At(FlowStepKind.Evaluate, failing.FailureReturn, StatementUsesFragments.Run(failing))));
    }

    [Fact]
    public void AForEachCallsGetEnumeratorOnItsCollectionThenMoveNextAndCurrentOnTheEnumeratorEachRound()
    {
        var each = u.Local("each", u.F.Engine);
        var loop = s.Loop(each, UsesFragments.Ref(g), HandBuiltModel.Block());

        var started = Assert.Single(s.At(FlowStepKind.Run, loop));
        var round = s.At(FlowStepKind.Introduce, loop, variable: each);

        Assert.Equal(["g:Freeze", "+enumerator"], StatementUsesFragments.Told(started));
        Assert.Equal(new Place(loop), Assert.Single(started.Starts));
        Assert.Equal([["enumerator:Borrow"], ["enumerator:LiveView", "+item"], ["item:Move", "+each"], ["item:End"]], StatementUsesFragments.Told(round));
        Assert.Equal(new Place(loop.Body), Assert.Single(round[1].Starts));
    }

    [Fact]
    public void TheLoopVariableIsDeclaredFromTheItemItsConversionYields()
    {
        var each = u.Local("each", u.F.Engine);
        var read = new ElementReadExpression(HandBuiltModel.Node(), u.F.Engine);
        var loop = s.Loop(each, UsesFragments.Ref(g), HandBuiltModel.Block(), new ImplicitConversionExpression(HandBuiltModel.Node(), read, u.F.Engine, []));
        var lease = s.Loop(u.Local("f", u.F.Engine, Holder.Frozen), UsesFragments.Ref(g), HandBuiltModel.Block());

        var round = s.At(FlowStepKind.Introduce, loop, variable: each);

        Assert.Equal([["enumerator:Borrow"], ["enumerator:LiveView", "+read"], ["read:Move", "+each"], ["read:End"]], StatementUsesFragments.Told(round));
        Assert.Equal(new Place(read), Assert.Single(round[1].Starts));
        Assert.Equal([RowReason.LeaseOfUnownedValue], UsesFragments.Refused(s.At(FlowStepKind.Introduce, lease, variable: lease.Variable)));
    }

    [Fact]
    public void ALoopOverASequenceTheTargetSuppliesCallsNothing()
    {
        var n = u.Local("n", u.F.Int32);
        var o = u.Local("o", u.Top);
        var loop = new ForEachStatement(n, UsesFragments.Ref(u.Local("all", u.Top)), HandBuiltModel.Block());
        var plain = new ForEachStatement(o, UsesFragments.Ref(u.Local("each", u.Top)), HandBuiltModel.Block());

        Assert.Empty(s.At(FlowStepKind.Run, loop));
        Assert.Equal([["+n"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, loop, variable: n)));
        Assert.Equal([["+o"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, plain, variable: o)));
    }
}