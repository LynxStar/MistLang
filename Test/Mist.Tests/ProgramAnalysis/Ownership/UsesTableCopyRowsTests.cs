using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableCopyRowsTests
{
    private static readonly MemberModifiers Static = new() { IsStatic = true };

    private readonly UsesFragments u = new();

    [Fact]
    public void ACloneExpressionOverALeaseNameIsACloneCallItLeavesToItsTaker()
    {
        var clone = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Engine, Holder.Borrowed)));

        var stands = u.Operand(clone);
        var copying = Assert.Single(stands.First);

        Assert.True(UsesTable.IsCloneCall(clone, u.View(clone)));
        Assert.Equal((StandsAs.Temporary, new Place(clone)), (stands.As, Assert.Single(stands.Places)));
        Assert.Equal(["b:LiveView"], UsesFragments.Uses(copying));
        Assert.Equal(new Place(clone), Assert.Single(copying.Starts));
        Assert.Empty(u.At(clone));
    }

    [Fact]
    public void ACloneCallUsesItsSourceAtTheLevelOfTheCloneTheTypeDeclares()
    {
        u.Signs(CloneFragments.Clone(u.F.Engine), ThisTier.Frozen);
        var clone = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Engine, Holder.Frozen)));

        Assert.Equal(["b:Freeze"], UsesFragments.Uses(Assert.Single(u.Operand(clone).First)));
    }

    [Fact]
    public void ACloneExpressionOverAnOwnerIsItsSourceUnlessItFillsABorrowedParameter()
    {
        var k = u.Local("k", u.Blade);
        var moved = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(k));
        var lent = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(k));
        var look = UsesFragments.Call(u.Static("Look", u.F.Int32, UsesFragments.Taking("borrowed", u.Blade)), null, lent);

        Assert.False(UsesTable.IsCloneCall(moved, u.View(moved)));
        Assert.Equal("Places k", u.Stood(moved));
        Assert.True(UsesTable.IsCloneCall(lent, u.View(look)));
        Assert.Equal([["k:LiveView"], ["tmp:Borrow"]], u.At(look).Select(UsesFragments.Uses));
    }

    [Fact]
    public void ATestRunsTheCloneItsOperandLeftToItAndHandsTheOperandOnWithNoneLeftToRun()
    {
        CloneExpression copied(string name)
        {
            return new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local(name, u.F.Dog, Holder.Borrowed)));
        }

        var compared = new BinaryExpression(HandBuiltModel.Node(), copied("b"), BinaryOperatorKind.Equal, UsesFragments.Ref(u.Local("d", u.F.Dog)), u.F.Int32);
        var narrowed = new AsExpression(HandBuiltModel.Node(), copied("a"), u.F.Dog, AsConversionKind.Narrowing, null, u.F.Dog);
        var widened = new AsExpression(HandBuiltModel.Node(), copied("w"), u.F.Animal, AsConversionKind.Widening, null, u.F.Animal);
        var absent = new CastExpression(HandBuiltModel.Node(), copied("c"), u.F.Dog, [], u.F.Dog) { IsConditional = true };

        Assert.Equal([["b:LiveView"], ["tmp:Read", "d:Read"]], u.At(compared).Select(UsesFragments.Uses));
        Assert.Equal([["a:LiveView"], ["tmp:Read"]], u.At(narrowed).Select(UsesFragments.Uses));
        Assert.Empty(u.Operand(narrowed).First);
        Assert.Empty(u.At(widened));
        _ = Assert.Single(u.Operand(widened).First);
        Assert.Equal([["c:LiveView"], ["tmp:Read"]], u.At(absent).Select(UsesFragments.Uses));
        Assert.Empty(u.Operand(absent).First);
    }

    [Fact]
    public void AConditionalCastThroughADeclaredConversionRunsItsOperandsCloneOnceBeforeTheTest()
    {
        var measure = new CastOperator(u.F.Int32, UsesFragments.Taking("owned", u.F.Engine), true, Static) { DeclaringType = u.F.Engine };
        var copied = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Engine, Holder.Borrowed)));
        var cast = new CastExpression(HandBuiltModel.Node(), copied, u.F.Int32, [new ConversionFunction(measure, u.F.Engine, u.F.Int32)], u.F.Int32) { IsConditional = true };

        Assert.Equal([["b:LiveView"], ["tmp:Read"], ["tmp:Move"]], u.At(cast).Select(UsesFragments.Uses));
    }

    [Fact]
    public void AConditionalCastThroughACopyingConversionRunsItsOperandsCloneThenTheTestThenTheCopy()
    {
        var motor = HandBuiltModel.Newtype("Motor", u.F.Engine);
        var speed = HandBuiltModel.Newtype("Speed", u.F.Int32);
        var toMotor = new CastOperator(motor, new Parameter("value", u.F.Engine), false, Static) { CopiesClone = true };
        var toSpeed = new CastOperator(speed, new Parameter("value", u.F.Int32), false, Static) { CopiesClone = true };
        CloneExpression copied(string name)
        {
            return new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local(name, u.F.Engine, Holder.Borrowed)));
        }

        var cast = new CastExpression(HandBuiltModel.Node(), copied("b"), motor, [new ConversionFunction(toMotor, u.F.Engine, motor)], motor) { IsConditional = true };
        var read = OwnedSlotFragments.Access(copied("r"), u.F.Rpm);
        var measured = new CastExpression(HandBuiltModel.Node(), read, speed, [new ConversionFunction(toSpeed, u.F.Int32, speed)], speed) { IsConditional = true };

        var made = u.At(cast);

        Assert.Equal([["b:LiveView"], ["tmp:Read"], ["tmp:LiveView"]], made.Select(UsesFragments.Uses));
        Assert.Equal(new Place(cast), Assert.Single(made[^1].Starts));
        Assert.Equal([["r:LiveView"]], u.At(measured).Select(UsesFragments.Uses));
    }

    [Fact]
    public void AConversionWithNoFunctionIsItsOperand()
    {
        var widened = new ImplicitConversionExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("d", u.F.Dog)), u.F.Animal, []);

        var copied = new ImplicitConversionExpression(
            HandBuiltModel.Node(), new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Dog, Holder.Borrowed))), u.F.Animal, []);

        Assert.Equal("Places d", u.Stood(widened));
        Assert.Empty(u.At(widened));
        Assert.Empty(u.At(copied));
        _ = Assert.Single(u.Operand(copied).First);
    }

    [Fact]
    public void AnOwnedValueConvertedToAnOrdinaryTypeIsRefusedUnlessDotNetTakesIt()
    {
        var shared = new ImplicitConversionExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("e", u.F.Engine)), u.Top, []);
        var passed = new ImplicitConversionExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("f", u.F.Engine)), u.Top, []);
        var sink = UsesFragments.Call(u.Method(null, "Sink", u.F.Int32, ThisTier.None, Static with { IsClrProjected = true }, new Parameter("p", u.Top)), null, passed);

        var tested = new CastExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("t", u.F.Engine)), u.Top, [], u.Top) { IsConditional = true };

        Assert.Equal([RowReason.Shared], UsesFragments.Refused(u.At(shared)));
        Assert.Same(u.Top, ReportFactFragments.Subject(u.At(shared)));
        Assert.Equal("Nothing", u.Stood(shared));
        Assert.Equal([RowReason.Shared], UsesFragments.Refused(u.At(tested)));
        Assert.Equal(["t:Read"], UsesFragments.Uses(u.At(tested)));
        Assert.Equal("Nothing", u.Stood(tested));
        Assert.Empty(u.At(passed, sink));
        Assert.Equal(["f:Move"], UsesFragments.Uses(u.At(sink)));
    }

    [Fact]
    public void ADeclaredConversionIsACallThatTakesItsOperandByTheParametersTier()
    {
        var measure = new CastOperator(u.F.Int32, UsesFragments.Taking("frozen", u.F.Engine), true, Static) { DeclaringType = u.F.Engine };
        var e = UsesFragments.Ref(u.Local("e", u.F.Engine));
        var implicitly = new ImplicitConversionExpression(HandBuiltModel.Node(), e, u.F.Int32, [new ConversionFunction(measure, u.F.Engine, u.F.Int32)]);
        var written = new CastExpression(HandBuiltModel.Node(), e, u.F.Int32, [new ConversionFunction(measure, u.F.Engine, u.F.Int32)], u.F.Int32);

        Assert.Equal("Copy", u.Stood(implicitly));
        Assert.Equal(["e:Freeze"], UsesFragments.Uses(u.At(implicitly)));
        Assert.Equal(["e:Freeze"], UsesFragments.Uses(u.At(written)));
    }

    [Fact]
    public void ANewtypeConversionCopiesAClassAndMovesAStructItOwns()
    {
        var motor = HandBuiltModel.Newtype("Motor", u.F.Engine);
        var edge = HandBuiltModel.Newtype("Edge", u.Blade);
        var toMotor = new CastOperator(motor, new Parameter("value", u.F.Engine), false, Static) { CopiesClone = true };
        var toEdge = new CastOperator(edge, new Parameter("value", u.Blade), false, Static) { CopiesClone = true };
        CastExpression cast(string name, Holder tier, bool isStruct)
        {
            var operand = UsesFragments.Ref(u.Local(name, isStruct ? u.Blade : u.F.Engine, tier));

            return isStruct
                ? new CastExpression(HandBuiltModel.Node(), operand, edge, [new ConversionFunction(toEdge, u.Blade, edge)], edge)
                : new CastExpression(HandBuiltModel.Node(), operand, motor, [new ConversionFunction(toMotor, u.F.Engine, motor)], motor);
        }

        var copied = cast("e", Holder.Owner, isStruct: false);
        var made = Assert.Single(u.At(copied));

        Assert.Equal("Temporary tmp", u.Stood(copied));
        Assert.Equal(["e:LiveView"], UsesFragments.Uses(made));
        var moved = cast("k", Holder.Owner, isStruct: true);

        Assert.Equal(new Place(copied), Assert.Single(made.Starts));
        Assert.Equal(["k:Move"], UsesFragments.Uses(u.At(moved)));
        Assert.Equal(new Place(moved), Assert.Single(Assert.Single(u.At(moved)).Starts));
        Assert.Equal(["b:LiveView"], UsesFragments.Uses(u.At(cast("b", Holder.Borrowed, isStruct: true))));
    }

    [Fact]
    public void ATestedConversionReadsItsOperandAndStaysItsOperand()
    {
        var a = UsesFragments.Ref(u.Local("a", u.F.Animal));
        var conditional = new CastExpression(HandBuiltModel.Node(), a, u.F.Dog, [], u.F.Dog) { IsConditional = true };
        var narrowed = new AsExpression(HandBuiltModel.Node(), a, u.F.Dog, AsConversionKind.Narrowing, null, u.F.Dog);
        var widened = new AsExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("d", u.F.Dog)), u.F.Animal, AsConversionKind.Widening, null, u.F.Animal);

        Assert.Equal(["a:Read"], UsesFragments.Uses(u.At(conditional)));
        Assert.Equal("Places a", u.Stood(conditional));
        Assert.Equal(["a:Read"], UsesFragments.Uses(u.At(narrowed)));
        Assert.Equal("Places a", u.Stood(narrowed));
        Assert.Empty(u.At(widened));
        Assert.Equal("Places d", u.Stood(widened));
    }

    [Fact]
    public void AnAsOrAConversionWithNoFunctionThatYieldsACopyableValueIsACopyAndReadsItsOperand()
    {
        var interner = u.F.Model.Interner;
        var either = interner.GetOrCreateUnionType([u.F.Engine, u.F.Int32]);
        var maybe = interner.GetOrCreateUnionType([u.F.Int32, u.F.Model.Type("Void")]);
        var x = u.Local("x", either);
        var number = new AsExpression(HandBuiltModel.Node(), UsesFragments.Ref(x), u.F.Int32, AsConversionKind.UnionExtraction, u.F.Int32, maybe);
        var log = UsesFragments.Call(u.Static("Log", u.F.Int32, new Parameter("n", maybe)), null, number);
        var cast = new CastExpression(HandBuiltModel.Node(), UsesFragments.Ref(x), u.F.Int32, [], u.F.Int32);
        var engine = new AsExpression(HandBuiltModel.Node(), UsesFragments.Ref(x), u.F.Engine, AsConversionKind.UnionExtraction, u.F.Engine, u.F.Engine);

        Assert.Equal("Places x", u.Stood(UsesFragments.Ref(x)));
        Assert.Equal("Copy", u.Stood(number, log));
        Assert.Equal(["x:Read"], UsesFragments.Uses(u.At(number, log)));
        Assert.Empty(Assert.Single(u.At(log)).Refused);
        Assert.Empty(UsesFragments.Uses(u.At(log)));
        Assert.Equal("Copy", u.Stood(cast));
        Assert.Equal(["x:Read"], UsesFragments.Uses(u.At(cast)));
        Assert.Equal("Places x", u.Stood(engine));
        Assert.Equal(["x:Read"], UsesFragments.Uses(u.At(engine)));
    }

    [Fact]
    public void WhatHoldsAPendingTaskIsTheLocalItIsBoundToOrTheBlockItsStatementIsIn()
    {
        var poll = u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen);
        var g = u.Local("g", u.Gauge);
        var t = u.Local("t", u.Pending);
        var count = UsesFragments.Call(u.Static("Count", u.F.Int32), null);
        var awaited = UsesFragments.Call(poll, UsesFragments.Ref(g));
        var bound = UsesFragments.Call(poll, UsesFragments.Ref(g));
        var dropped = UsesFragments.Call(poll, UsesFragments.Ref(g));
        var passed = UsesFragments.Call(poll, UsesFragments.Ref(g));
        var lifted = UsesFragments.Call(poll, UsesFragments.Ref(g));
        var block = HandBuiltModel.Block(LendFragments.Run(dropped));

        Assert.Same(count, UsesTable.HoldOf(count, u.View(count)));
        Assert.Same(awaited, UsesTable.HoldOf(awaited, u.View(u.Await(awaited))));
        Assert.Same(t, UsesTable.HoldOf(bound, u.View(LendFragments.Declare(t, bound))));
        Assert.Same(block, UsesTable.HoldOf(dropped, u.View(block)));
        Assert.Same(t, UsesTable.HoldOf(lifted, u.View(LendFragments.Declare(t, new AsyncExpression(HandBuiltModel.Node(), lifted, u.Pending, isLift: false)))));
        Assert.Null(UsesTable.HoldOf(passed, u.View(UsesFragments.Call(u.Static("Keep", u.F.Int32, new Parameter("p", u.Pending)), null, passed))));
    }

    [Fact]
    public void APendingCallsGrantsLastUntilWhatHoldsItsTask()
    {
        var poll = u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen);
        var g = u.Local("g", u.Gauge);
        var t = u.Local("t", u.Pending);
        var bound = UsesFragments.Call(poll, UsesFragments.Ref(g));
        var awaited = UsesFragments.Call(poll, UsesFragments.Ref(g));
        var inPlace = UsesFragments.Call(u.Method(u.Meter, "Settle", u.Pending, ThisTier.Borrowed), OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats));
        var watched = UsesFragments.Call(u.Method(u.Meter, "Watch", u.Pending, ThisTier.ReadonlyRef), OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats));

        var held = Assert.Single(Assert.Single(u.At(bound, LendFragments.Declare(t, bound))).Uses);
        var ended = Assert.Single(Assert.Single(u.At(awaited, u.Await(awaited))).Uses);
        var lent = Assert.Single(Assert.Single(u.At(inPlace, LendFragments.Declare(t, inPlace))).Uses);
        var viewed = Assert.Single(Assert.Single(u.At(watched, LendFragments.Declare(t, watched))).Uses);

        Assert.Equal(UseAction.Freeze, held.Action);
        Assert.Same(t, held.Until);
        Assert.Equal(UseAction.Freeze, ended.Action);
        Assert.Null(ended.Until);
        Assert.Equal(("g.Stats", UseAction.Borrow), (UsesFragments.Name(lent.Place), lent.Action));
        Assert.Same(t, lent.Until);
        Assert.Equal(("g.Stats", UseAction.LiveView), (UsesFragments.Name(viewed.Place), viewed.Action));
        Assert.Same(t, viewed.Until);
    }

    [Fact]
    public void APendingCallThatLendsAndIsHeldByNothingIsRefused()
    {
        var keep = u.Static("Keep", u.F.Int32, new Parameter("p", u.Pending));
        var g = u.Local("g", u.Gauge);
        var lending = UsesFragments.Call(u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen), UsesFragments.Ref(g));
        var idle = UsesFragments.Call(u.Static("Sleep", u.Pending), null);

        var escaped = u.At(lending, UsesFragments.Call(keep, null, lending));

        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(escaped));
        Assert.Equal(new Lending(new Place(g), null), ReportFactFragments.Subject(escaped));
        Assert.Equal(["g:Freeze"], UsesFragments.Uses(escaped));
        Assert.Empty(UsesFragments.Refused(u.At(idle, UsesFragments.Call(keep, null, idle))));
    }

    [Fact]
    public void AnAwaitEndsTheGrantsHeldForTheLocalItNames()
    {
        var t = u.Local("t", u.Pending);

        var awaited = Assert.Single(u.At(u.Await(UsesFragments.Ref(t))));

        Assert.Same(t, Assert.Single(awaited.Releases));
        Assert.Empty(awaited.Uses);
    }
}