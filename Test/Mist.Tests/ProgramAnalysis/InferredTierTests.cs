using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 13 over hand-built bodies: an untiered local of an owned value type takes owned, borrowed,
/// frozen or readonly ref, in that order, from what its value grants and its uses need, never a shared reference; a
/// pending clone is made only where the local it fills is owned and its source is a lease; and a local no tier fits is
/// refused once.
/// </summary>
[Trait("Tier", "2")]
public sealed class InferredTierTests
{
    private readonly OwnedSlotFragments f = new();

    public InferredTierTests()
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
    }

    [Fact]
    public void AConstructionWithNoDemandIsOwnedAndLendsItsOwnedField()
    {
        var rig = Local("rig", f.Rig, infers: true);
        var body = HandBuiltModel.Block(Declare(rig, New(f.Rig)), Run(CallOn(Access(Ref(rig), f.First), f.Rev)));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(rig));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ACopyOfABorrowedParameterLendsAndIsNotCloned()
    {
        var p = Lease("p", OwnershipKind.Borrowed);
        var x = Local("x", f.Engine, infers: true);
        var clone = Into(x, Ref(p));
        var body = HandBuiltModel.Block(Declare(x, clone), Run(CallOn(Ref(x), f.Rev)));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Borrowed, locals.Of(x));
        Assert.True(locals.IsLoan(x));
        Assert.False(locals.Applies(clone));
        Assert.Empty(Diagnose(body));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Owned)]
    public void ALeaseCopyCutShortByALaterReadOfItsLenderIsRefusedOnceAndNotCloned(OwnershipKind lender)
    {
        var p = lender == OwnershipKind.Owned ? Local("p", f.Engine, OwnershipKind.Owned) : Lease("p", lender);
        var x = Local("x", f.Engine, infers: true);
        var clone = Into(x, Ref(p));
        var look = Static("Look", f.Void, Declared("e", OwnershipKind.Frozen));
        Statement[] opening = lender == OwnershipKind.Owned ? [Declare(p, New(f.Engine))] : [];
        var body = HandBuiltModel.Block([.. opening, Declare(x, clone), Run(CallOn(Ref(x), f.Rev, 37)), Run(Pass(look, Ref(p)))]);

        var found = Diagnose(body);
        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
        Assert.False(LocalOwnership.For(body).Applies(clone));
    }

    [Fact]
    public void AConsumingUseOfALeaseCopyOfALinearValueIsReportedOnce()
    {
        var p = Bound(Declared("p", OwnershipKind.Borrowed, type: f.Ticket));
        var u = Local("u", f.Ticket, infers: true);
        var burn = Static("Burn", f.Void, Declared("t", OwnershipKind.Owned, type: f.Ticket));
        var body = HandBuiltModel.Block(Declare(u, Ref(p)), Run(Pass(burn, Ref(u, 37))));

        var found = Diagnose(body);
        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ALocalOfALocalFunctionIsInferredOverThatFunctionsOwnUses()
    {
        var e = Local("e", f.Engine, infers: true);
        var x = Local("x", f.Engine, infers: true);
        var look = Static("Look", f.Void, Declared("e", OwnershipKind.Frozen));
        var inner = new Method("Two", f.Void, [], default)
        {
            Body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Declare(x, Into(x, Ref(e), from: e)), Run(Pass(look, Ref(x))), Run(Pass(look, Ref(e)))),
        };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(inner, []));

        Assert.NotEqual(ThisTier.Owned, LocalOwnership.For(body).Of(x));
        Assert.Empty(Diagnose(body));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, "returned")]
    [InlineData(OwnershipKind.Frozen, "returned")]
    [InlineData(OwnershipKind.Borrowed, "swapped")]
    public void ALeaseCopyAUseThatNeedsOwnershipIsOwnedByItsClone(OwnershipKind lent, string use)
    {
        var p = Lease("p", lent);
        var spare = Local("spare", f.Engine, OwnershipKind.Owned);
        var x = Local("x", f.Engine, infers: true);
        var clone = Into(x, Ref(p));
        Statement used = use == "returned" ? new ReturnStatement(Ref(x), f.Engine) : Run(new SwapExpression(HandBuiltModel.Node(), Ref(x), Ref(spare), f.Void));
        var body = HandBuiltModel.Block(Declare(spare, New(f.Engine)), Declare(x, clone), used);

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Owned, locals.Of(x));
        Assert.True(locals.Applies(clone));
        Assert.Empty(Diagnose(body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyOfAFrozenLeaseThatAUseWouldChangeIsRefusedOnceAndNotCloned(bool chained)
    {
        var p = Lease("p", OwnershipKind.Frozen);
        var s = Local("s", f.Engine, infers: true);
        var t = Local("t", f.Engine, infers: true);
        var first = Into(s, Ref(p));
        var second = Into(t, Ref(s), from: s);
        Statement[] copies = chained ? [Declare(s, first), Declare(t, second)] : [Declare(s, first)];
        var body = HandBuiltModel.Block([.. copies, Run(CallOn(Ref(chained ? t : s), f.Rev, 37))]);

        var found = Diagnose(body);
        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
        var locals = LocalOwnership.For(body);
        Assert.False(locals.Applies(first));
        Assert.False(locals.Applies(second));
    }

    [Fact]
    public void AChainOfCopiesOfThisWrittenAtItsEndMakesTheMemberNeedBorrowed()
    {
        var t = Local("t", f.Engine, infers: true);
        var a = Local("a", f.Engine, infers: true);
        var first = Into(t, This(f.Engine));
        var second = Into(a, Ref(t), from: t);
        var shift = f.Body(f.Engine, "Shift", null, Declare(t, first), Declare(a, second), Run(Assign(Access(Ref(a), f.Rpm), HandBuiltModel.Literal(f.Int32, 8L))));

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(shift));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ThisTier.Frozen)]
    public void AChainOfCopiesOfThisLendsItAndAMemberDeclaredTooLowIsRefusedOnlyThere(ThisTier? declared)
    {
        var t = Local("t", f.Engine, infers: true);
        var a = Local("a", f.Engine, infers: true);
        var first = new CloneExpression(HandBuiltModel.Node(), This(f.Engine)) { PendingInto = t, PendingSelf = true };
        var second = Into(a, Ref(t), from: t);
        var shift = new Method("Shift", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Engine,
            DeclaredThisTier = declared,
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(41),
            Body = HandBuiltModel.Block(Declare(t, first), Declare(a, second), Run(Assign(Access(Ref(a), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 8L)))),
        };
        f.Engine.MethodsList.Add(shift);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(f.Engine);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        var locals = LocalOwnership.For(shift.Body!);
        Assert.False(locals.Applies(first));
        Assert.False(locals.Applies(second));
        var found = new[] { new TierInferenceAnalyzer(), new LeaseWriteAnalyzer(), (IProgramAnalyzer)new TierAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, shift.Body!, owner: f.Engine, member: shift)).Select(diagnostic => diagnostic.Number.Value);
        Assert.Equal(declared is null ? [] : ["MIST0232"], found);
    }

    [Fact]
    public void AChainOfCopiesOfALeaseThatIsReturnedClonesOnce()
    {
        var p = Lease("p", OwnershipKind.Borrowed);
        var t = Local("t", f.Engine, infers: true);
        var a = Local("a", f.Engine, infers: true);
        var first = Into(t, Ref(p));
        var second = Into(a, Ref(t), from: t);
        var body = HandBuiltModel.Block(Declare(t, first), Declare(a, second), new ReturnStatement(Ref(a), f.Engine));

        var locals = LocalOwnership.For(body);
        Assert.Equal(1, new[] { first, second }.Count(locals.Applies));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ACopyOfAnOwnedLocalNotUsedAgainIsAMoveAndNotAClone()
    {
        var y = Local("y", f.Engine, infers: true);
        var x = Local("x", f.Engine, infers: true);
        var clone = Into(x, Ref(y), from: y);
        var body = HandBuiltModel.Block(Declare(y, New(f.Engine)), Declare(x, clone), new ReturnStatement(Ref(x), f.Engine));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Owned, locals.Of(y));
        Assert.Equal(ThisTier.Owned, locals.Of(x));
        Assert.False(locals.Applies(clone));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void AFreshLocalHandedToAnOwnerMovesAndIsRefusedOnceAfterwards()
    {
        var x = Local("x", f.Engine, infers: true);
        var handed = new CloneExpression(HandBuiltModel.Node(), Ref(x)) { PendingFrom = x };
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Run(Pass(Keep(), handed)), Run(CallOn(Ref(x), f.Rev)));

        var locals = LocalOwnership.For(body);
        Assert.False(locals.Applies(handed));
        Assert.Equal(["MIST0227"], Diagnose(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ALeaseLocalReadAfterItIsHandedToAnOwnerStaysALeaseAndTheHandOffIsCloned()
    {
        var p = Lease("p", OwnershipKind.Borrowed);
        var y = Local("y", f.Engine, infers: true);
        var handed = new CloneExpression(HandBuiltModel.Node(), Ref(y)) { PendingFrom = y };
        var body = HandBuiltModel.Block(Declare(y, Into(y, Ref(p))), Run(Pass(Keep(), handed)), Run(CallOn(Ref(y), f.Rev)));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Borrowed, locals.Of(y));
        Assert.True(locals.Applies(handed));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ASlotBorrowOfACopyWhoseSourceIsUsedLaterFitsNoTier()
    {
        var o = Bound(Declared("o", OwnershipKind.Owned));
        var x = Local("x", f.Engine, infers: true);
        var rotate = Static("Rotate", f.Void, Declared("s", OwnershipKind.Borrowed, isRef: true));
        var body = HandBuiltModel.Block(Declare(x, Ref(o)), Run(Pass(rotate, Ref(x, 37))), Run(CallOn(Ref(o), f.Rev)));

        var found = Diagnose(body);
        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ADeconstructionTargetOfAFreshElementOwnsIt()
    {
        var n = Local("n", f.Int32, infers: true);
        var t = Local("t", f.Ticket, infers: true);
        var burn = Static("Burn", f.Void, Declared("t", OwnershipKind.Owned, type: f.Ticket));
        var split = new TupleDeconstructionStatement([n, t], Literal(Tuple(f.Int32, f.Ticket), HandBuiltModel.Literal(f.Int32, 3L), New(f.Ticket)));
        var body = HandBuiltModel.Block(split, Run(Pass(burn, Ref(t))));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(t));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void AReadOfANonCopyableOwnedStructWhoseLenderChangesUnderItReadsTheLendersLocation()
    {
        var widen = f.Method(f.Margin, "Widen", ThisTier.Borrowed);
        var a = Local("a", f.Margin, OwnershipKind.Owned);
        var view = Local("view", f.Margin, infers: true);
        var peek = Static("Peek", f.Void, new Parameter("m", f.Margin, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) });
        var body = HandBuiltModel.Block(Declare(a, New(f.Margin)), Declare(view, Ref(a)), Run(CallOn(Ref(a), widen)), Run(Pass(peek, Ref(view))));

        Assert.Empty(f.Model.Analyze(new TierInferenceAnalyzer(), body));
        Assert.Equal(StructLease.ReadonlyLocation, StructLeases.Of(view, LocalOwnership.For(body)));
    }

    [Fact]
    public void AReadThatCannotHoldItsLendersLocationFitsNoTierWhenTheLenderChanges()
    {
        var widen = f.Method(f.Margin, "Widen", ThisTier.Borrowed);
        var a = Local("a", f.Margin, OwnershipKind.Owned);
        var view = Local("view", f.Margin, infers: true);
        var peek = Static("Peek", f.Void, new Parameter("m", f.Margin, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) });
        var body = HandBuiltModel.Block(Declare(a, New(f.Margin)), Declare(view, null), Run(Assign(Ref(view), Ref(a))), Run(CallOn(Ref(a), widen)), Run(Pass(peek, Ref(view))));

        var refusal = Assert.Single(f.Model.Analyze(new TierInferenceAnalyzer(), body));
        Assert.Equal("MIST0569", refusal.Number.Value);
        Assert.Contains("struct", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANonCopyableOwnedStructIsNeverAnInferredBorrow()
    {
        var a = Local("a", f.Margin, OwnershipKind.Owned);
        var view = Local("view", f.Margin, infers: true);
        var peek = Static("Peek", f.Void, Declared("m", OwnershipKind.Frozen, type: f.Margin));
        var body = HandBuiltModel.Block(Declare(a, New(f.Margin)), Declare(view, Ref(a)), Run(Pass(peek, Ref(view))), Run(Pass(peek, Ref(a))));

        Assert.Equal(ThisTier.Frozen, LocalOwnership.For(body).Of(view));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberThatLendsThisThroughALocalNeedsThatTier(bool pendingClone)
    {
        var me = Local("me", f.Engine, infers: true);
        var value = pendingClone ? Into(me, This(f.Engine)) : (Expression)This(f.Engine);
        var tune = f.Body(f.Engine, "Tune", null, Declare(me, value), Run(CallOn(Ref(me), f.Rev)));

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(tune));
    }

    [Theory]
    [InlineData("member inferred owned", ThisTier.Owned)]
    [InlineData("member that only reads", ThisTier.ReadonlyRef)]
    public void ThisProvidesWhatTheMemberBodyNeeds(string member, ThisTier provided)
    {
        var retire = f.Method(f.Engine, "Retire", ThisTier.Owned);
        var method = member == "member inferred owned" ? f.Body(f.Engine, "Finish", null, Run(CallOn(This(f.Engine), retire))) : f.Body(f.Engine, "Look", null);

        Assert.Equal(provided, ThisTiers.Source(method, null, new ThisTiers()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMoveOfThisAMemberCannotMakeDemandsNoTierOfIt(bool dotNet)
    {
        var keep = dotNet
            ? new Method("Keep", f.Void, [new Parameter("o", f.Model.Type("Object"))], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = HandBuiltModel.Class("Registry") }
            : Static("Hold", f.Void, Declared("g", OwnershipKind.Owned));
        var dispose = f.Body(f.Engine, "Dispose", null, Run(Pass(keep, This(f.Engine))));

        Assert.Equal(ThisTier.None, new ThisTiers().Inferred(dispose));
    }

    [Theory]
    [InlineData("lends this to a borrowed parameter", false)]
    [InlineData("reads through an alias of this", false)]
    [InlineData("changes this through an alias the binder may clone", false)]
    [InlineData("hands a clone of this to an owned parameter", false)]
    [InlineData("hands this to a parameter the hand-out rule refuses", false)]
    [InlineData("hands this to an owned parameter", false)]
    [InlineData("hands an alias of this to an owned parameter", false)]
    [InlineData("runs a member with no body on this", true)]
    public void AConstructionRetainsThisOnlyWhereItsConstructorHandsItOutUnrefused(string constructor, bool retains)
    {
        var engine = Class("Gauge", new MemberModifiers { IsOwned = true });
        var me = Local("me", engine, infers: true);
        var bump = f.Body(engine, "Bump", ThisTier.Borrowed);
        var lend = Static("Inspect", f.Void, Declared("g", OwnershipKind.Borrowed, type: engine));
        var keep = Static("Hold", f.Void, Declared("g", OwnershipKind.Owned, type: engine));
        var stash = Static("Stash", f.Void, Declared("g", OwnershipKind.Unrestricted, type: f.Counter));
        var statements = constructor switch
        {
            "lends this to a borrowed parameter" => new Statement[] { Run(Pass(lend, This(engine))) },
            "reads through an alias of this" => [Declare(me, This(engine)), Run(Pass(lend, Ref(me)))],
            "changes this through an alias the binder may clone" => [Declare(me, Into(me, This(engine))), Run(CallOn(Ref(me), bump))],
            "hands a clone of this to an owned parameter" => [Run(Pass(keep, new CloneExpression(HandBuiltModel.Node(), This(engine))))],
            "hands this to a parameter the hand-out rule refuses" => [Run(Pass(stash, This(engine)))],
            "hands this to an owned parameter" => [Run(Pass(keep, This(engine)))],
            "runs a member with no body on this" => [Run(CallOn(This(engine), f.Method(engine, "Peek", ThisTier.ReadonlyRef)))],
            _ => [Declare(me, Into(me, This(engine))), Run(Pass(keep, new CloneExpression(HandBuiltModel.Node(), Ref(me)) { PendingFrom = me }))],
        };
        var make = new Constructor("Gauge", f.Void, [], DeclarationFragments.Public) { DeclaringType = engine, Body = HandBuiltModel.Block(statements) };
        engine.ConstructorsList.Add(make);

        Assert.Equal(retains, LocalOwnership.Retains(new NewExpression(HandBuiltModel.Node(), engine, [], make, [], [])));
    }

    [Fact]
    public void AValueAWithScopeOwnsIsReleasedAtItsEnd()
    {
        var conn = Class("Conn", new MemberModifiers { IsOwned = true });
        var drop = f.Body(conn, "Drop", null);
        var use = f.Method(conn, "Use", ThisTier.ReadonlyRef);
        var c = Local("c", conn, infers: true);
        var body = HandBuiltModel.Block(Declare(c, New(conn)), new WithBlockStatement(Ref(c), HandBuiltModel.Block()), Run(CallOn(Ref(c), use)));

        Assert.NotNull(drop);
        Assert.Equal(["MIST0227"], f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AFreshLocalStoredInAnOwnedFieldAndThenReturnedIsRefusedOnceAsMoved()
    {
        var keeper = Class("Keeper", new MemberModifiers { IsOwned = true });
        var last = Hold(keeper, "Last", f.Engine);
        var b = Local("b", f.Engine, infers: true);
        var stored = Assign(Access(This(keeper), last), new CloneExpression(HandBuiltModel.Node(), Ref(b)) { PendingFrom = b });
        var body = HandBuiltModel.Block(Declare(b, New(f.Engine)), Run(stored), new ReturnStatement(Ref(b, 37), f.Engine));

        var found = Diagnose(body);
        Assert.Equal("MIST0227", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [InlineData("the lender")]
    [InlineData("the copy")]
    public void AnInferredLeaseOfAnOwnedTupleIsTakenApartIntoAClonePerOwnedElement(string readLater)
    {
        var (body, split, u) = TupleCopy(readLater, cloned: true);

        Assert.True(LocalOwnership.For(body).IsLoan(u));
        Assert.Same(split.LeaseSplit, LocalOwnership.Taken(split));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void AnInferredOwnerOfAnOwnedTupleIsConsumedByItsDeconstruction()
    {
        var (body, split, u) = TupleCopy(readLater: null, cloned: true);

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(u));
        Assert.Same(split.Initializer, LocalOwnership.Taken(split));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void AnInferredLeaseOfAnOwnedTupleWhoseElementCannotBeClonedIsRefusedOnce()
    {
        var (body, split, _) = TupleCopy(readLater: "the lender", cloned: false);

        Assert.Same(split.Initializer, LocalOwnership.Taken(split));
        Assert.Equal("MIST0569", Assert.Single(Diagnose(body)).Number.Value);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new TierInferenceAnalyzer(), body)];
    }

    private (Block Body, TupleDeconstructionStatement Split, LocalVariable Copy) TupleCopy(string? readLater, bool cloned)
    {
        var pair = Tuple(f.Engine, f.Int32);
        var t = Local("t", pair, infers: true);
        var u = Local("u", pair, infers: true);
        var a = Local("a", f.Engine, infers: true);
        var n = Local("n", f.Int32, infers: true);
        var first = new MemberAccessExpression(HandBuiltModel.Node(), Ref(u), "Item1", f.Engine);
        var second = new MemberAccessExpression(HandBuiltModel.Node(), Ref(u), "Item2", f.Int32);
        var split = new TupleDeconstructionStatement([a, n], Ref(u))
        {
            LeaseSplit = cloned ? Literal(pair, new CloneExpression(first.Node, first) { PendingFrom = u }, second) : null,
        };
        var peek = Static("Peek", f.Void, Declared("p", OwnershipKind.Frozen, type: pair));
        Statement[] after = readLater switch
        {
            "the lender" => [Run(Pass(peek, Ref(t)))],
            "the copy" => [Run(Pass(peek, Ref(u)))],
            _ => [],
        };
        var body = HandBuiltModel.Block(
            [Declare(t, Literal(pair, New(f.Engine), HandBuiltModel.Literal(f.Int32, 2))), Declare(u, Into(u, Ref(t), from: t)), split, Run(CallOn(Ref(a), f.Rev)), .. after]);
        FlowGraphs.Shared.Register(body);
        return (body, split, u);
    }

    private LocalVariable Lease(string name, OwnershipKind tier)
    {
        return Bound(Declared(name, tier));
    }

    private Parameter Declared(string name, OwnershipKind ownership, bool isRef = false, ProgramModel.Contracts.Types.IMistType? type = null)
    {
        return new Parameter(name, type ?? f.Engine, new ParameterModifier(false, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private Method Keep()
    {
        return Static("Keep", f.Void, Declared("e", OwnershipKind.Owned));
    }

    private static CloneExpression Into(LocalVariable into, Expression source, LocalVariable? from = null)
    {
        return new CloneExpression(source.Node, source) { PendingInto = into, PendingFrom = from };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}