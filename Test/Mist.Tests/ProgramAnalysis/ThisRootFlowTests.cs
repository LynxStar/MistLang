using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <c>this</c> and a lease are roots of flow state at their tier (ownership-v3 Requirement 7): a member that takes
/// <c>this</c> owned may move it once, a member that moves its receiver consumes it at the call whether its tier is written
/// or inferred, a bare call is a call on <c>this</c>, a setter is a receiver use at a setter's tier, and an operand already
/// passed to a call cannot be ended or replaced while the call's later operands are evaluated.
/// </summary>
[Trait("Tier", "2")]
public sealed class ThisRootFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method take;
    private readonly Method consume;

    public ThisRootFlowTests()
    {
        take = Static("Take", f.Void, Tiered("t", f.Ticket, OwnershipKind.Owned));
        consume = f.Body(f.Ticket, "Consume", ThisTier.Owned, Run(Pass(take, This(f.Ticket))));
    }

    [Fact]
    public void AnOwnedMemberMovesThisOnce()
    {
        var twice = f.Body(f.Ticket, "Twice", ThisTier.Owned, Run(Pass(take, This(f.Ticket))), Run(Pass(take, ThisAt(f.Ticket, 37))));
        var once = f.Body(f.Ticket, "Once", ThisTier.Owned, Run(Pass(take, This(f.Ticket))));

        AssertMovedAt37(Diagnose(twice));
        Assert.Empty(Diagnose(once));
    }

    [Fact]
    public void ThisIsNotReadAfterItMoves()
    {
        var field = f.Body(f.Ticket, "Field", ThisTier.Owned, Run(Pass(take, This(f.Ticket))), Declare(Local("n", f.Int32), new FieldReferenceExpression(HandBuiltModel.Node(37), f.Id)));
        var path = f.Body(f.Ticket, "Path", ThisTier.Owned, Run(Pass(take, This(f.Ticket))), Declare(Local("n", f.Int32), Access(ThisAt(f.Ticket, 37), f.Id)));
        var before = f.Body(f.Ticket, "Before", ThisTier.Owned, Declare(Local("n", f.Int32), Access(This(f.Ticket), f.Id)), Run(Pass(take, This(f.Ticket))));

        AssertMovedAt37(Diagnose(field));
        AssertMovedAt37(Diagnose(path));
        Assert.Empty(Diagnose(before));
    }

    [Fact]
    public void ABareCallOfAnOwnedMemberMovesThis()
    {
        var bump = f.Method(f.Ticket, "Bump", ThisTier.Borrowed);
        var moved = f.Body(f.Ticket, "Moved", ThisTier.Owned, Run(Call(consume)), Run(CallAt(bump, 37)));
        var kept = f.Body(f.Ticket, "Kept", ThisTier.Owned, Run(Call(bump)), Run(Call(consume)));

        AssertMovedAt37(Diagnose(moved));
        Assert.Empty(Diagnose(kept));
    }

    [Fact]
    public void AMemberWhoseInferredTierIsOwnedConsumesItsReceiver()
    {
        var bump = f.Method(f.Ticket, "Bump", ThisTier.Borrowed);
        var give = f.Body(f.Ticket, "Give", null, Run(Call(consume)));
        var lend = f.Body(f.Ticket, "Lend", null, Run(Call(bump)));
        var g = Local("g", f.Ticket);
        var h = Local("h", f.Ticket);

        var moved = HandBuiltModel.Block(Declare(g, New(f.Ticket)), Run(CallOn(Ref(g), give)), Run(CallOn(Ref(g, 37), bump, 37)));
        var lent = HandBuiltModel.Block(Declare(h, New(f.Ticket)), Run(CallOn(Ref(h), lend)), Run(CallOn(Ref(h), give)));

        Assert.Equal(ThisTier.Owned, new ThisTiers().Required(give));
        AssertMovedAt37(Diagnose(moved, member: null));
        Assert.Empty(Diagnose(lent, member: null));
    }

    [Fact]
    public void ABareCallIsJudgedAgainstWhatThisProvides()
    {
        var constructor = new Constructor("Ticket", f.Ticket, [], DeclarationFragments.Public) { DeclaringType = f.Ticket, Body = HandBuiltModel.Block(Run(CallAt(consume, 37))) };
        var owned = f.Body(f.Ticket, "Owned", ThisTier.Owned, Run(Call(consume)));

        var refused = Assert.Single(Tiers(constructor.Body!, constructor));
        Assert.Equal("MIST0231", refused.Number.Value);
        Assert.Contains("provides borrowed access", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Tiers(owned.Body!, owned));
    }

    [Fact]
    public void AMemberWrittenWithOwnedMovesAClonableThisInsteadOfCloningIt()
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        var sink = Static("Sink", f.Void, Tiered("e", f.Engine, OwnershipKind.Owned));
        var twice = f.Body(f.Engine, "Twice", ThisTier.Owned, Run(Pass(sink, Pending(This(f.Engine)))), Run(Pass(sink, Pending(ThisAt(f.Engine, 37)))));
        var lent = f.Body(f.Engine, "Lent", ThisTier.Borrowed, Run(Pass(sink, Pending(This(f.Engine)))), Run(Pass(sink, Pending(This(f.Engine)))));
        var inferred = f.Body(f.Engine, "Inferred", null, Run(Pass(sink, Pending(This(f.Engine)))), Run(Call(f.Method(f.Engine, "Burn", ThisTier.Owned))));
        using var entered = Entered(f.Engine);

        AssertMovedAt37(Diagnose(twice));
        Assert.Empty(Diagnose(lent));
        Assert.Equal(ThisTier.Owned, new ThisTiers().Required(inferred));
        Assert.Empty(Diagnose(inferred));
    }

    [Fact]
    public void ACallOfALocalFunctionThatHandsThisOnMovesThis()
    {
        Method go()
        {
            return new Method("Go", f.Void, [], default) { Body = HandBuiltModel.Block(Run(Pass(take, This(f.Ticket)))) };
        }

        var first = go();
        var second = go();
        var twice = f.Body(f.Ticket, "Twice", ThisTier.Owned, new LocalFunctionStatement(first, []), Run(Call(first)), Run(CallAt(first, 37)));
        var once = f.Body(f.Ticket, "Once", ThisTier.Owned, new LocalFunctionStatement(second, []), Run(Call(second)));

        AssertMovedAt37(Diagnose(twice));
        Assert.Empty(Diagnose(once));
    }

    [Fact]
    public void ABareCallOfALocalFunctionIsOnThisOnlyWhereItsBodyReachesThis()
    {
        var reaching = new Method("Local", f.Void, [], default) { Body = HandBuiltModel.Block(Run(CallOn(This(f.Engine), f.Rev))) };
        var unreaching = new Method("Pure", f.Void, [], default) { Body = HandBuiltModel.Block() };

        Assert.True(CallOperands.OnThis(Call(reaching)));
        Assert.False(CallOperands.OnThis(Call(unreaching)));
    }

    [Theory]
    [InlineData("a bare field")]
    [InlineData("a path through this")]
    public void AConsumingCallOnAnOwnedFieldIsOneMoveOutOfIt(string receiver)
    {
        var burn = f.Method(f.Engine, "Burn", ThisTier.Owned);
        Expression field = receiver == "a bare field" ? new FieldReferenceExpression(HandBuiltModel.Node(), f.First) : Access(This(f.Rig), f.First);
        var consumes = f.Body(f.Rig, "M", null, Run(CallOn(field, burn, 37)));
        var lends = f.Body(f.Rig, "N", null, Run(CallOn(new FieldReferenceExpression(HandBuiltModel.Node(), f.First), f.Rev)));
        using var entered = Entered(f.Rig, f.Engine);

        var found = Tiers(consumes.Body!, consumes).Concat(f.Model.Analyze(new SlotMoveAnalyzer(), consumes.Body!, member: consumes)).ToList();
        Assert.Equal(["MIST0231", "MIST0584"], found.Select(diagnostic => diagnostic.Number.Value).Order());
        var refused = Assert.Single(found, diagnostic => diagnostic.Number.Value == "MIST0584");
        Assert.Contains("Cannot consume", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Tiers(lends.Body!, lends).Concat(f.Model.Analyze(new SlotMoveAnalyzer(), lends.Body!, member: lends)));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, "mutate")]
    [InlineData(OwnershipKind.Borrowed, "access")]
    public void ABareFieldIsAUseOfThisWhileThisIsLent(OwnershipKind lease, string verb)
    {
        var look = Static("Look", f.Void, Tiered("e", f.Engine, OwnershipKind.Frozen));
        var me = Local("me", f.Engine, lease);
        var rpm = new FieldReferenceExpression(HandBuiltModel.Node(37), f.Rpm);
        Statement use = lease == OwnershipKind.Frozen ? Run(Assign(rpm, HandBuiltModel.Literal(f.Int32, 5L))) : Declare(Local("n", f.Int32), rpm);
        Statement later = lease == OwnershipKind.Frozen ? Run(Pass(look, Ref(me))) : Run(CallOn(Ref(me), f.Rev));
        var member = f.Body(f.Engine, "M", ThisTier.Borrowed, Declare(me, This(f.Engine)), use, later);

        var refused = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), member.Body!, member: member));

        Assert.Equal("MIST0229", refused.Number.Value);
        Assert.Contains($"Cannot {verb} 'this'", refused.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void TheImplicitReceiverOfABareCallIsUsedAtTheCallSoAnArgumentThatMovesThisLeavesItMoved()
    {
        var bump = f.Method(f.Ticket, "Bump", ThisTier.Borrowed, Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var takeCount = Static("TakeCount", f.Int32, Tiered("t", f.Ticket, OwnershipKind.Owned));
        var call = new InvocationExpression(HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(37), bump), [Pass(takeCount, This(f.Ticket))], f.Void, bump, [f.Int32]);
        var member = f.Body(f.Ticket, "M", ThisTier.Owned, Run(call));

        AssertMovedAt37(Diagnose(member));
    }

    [Fact]
    public void ABorrowedLinearThisIsNotMovedSoHandingItOnTwiceIsRefusedAsAHandOutOnly()
    {
        var member = f.Body(f.Ticket, "M", ThisTier.Borrowed, Run(Pass(take, This(f.Ticket))), Run(Pass(take, This(f.Ticket))));

        var found = Diagnose(member).Select(diagnostic => diagnostic.Number.Value).ToList();

        Assert.Contains("MIST0264", found);
        Assert.DoesNotContain("MIST0227", found);
    }

    [Fact]
    public void AnOperandIsNotMovedWhileALaterArgumentIsEvaluated()
    {
        var look = Static("Look", f.Int32, Tiered("e", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var takeRig = Static("TakeRig", f.Int32, Tiered("r", f.Rig, OwnershipKind.Owned));
        var r = Local("r", f.Rig);
        var body = HandBuiltModel.Block(Declare(r, New(f.Rig)), Run(Pass(look, Access(Ref(r), f.First), Pass(takeRig, Ref(r, 37)))));

        AssertPinnedAt37(Flow(body));
    }

    [Fact]
    public void AHolderOfAnOperandIsNotBorrowedWhileALaterArgumentIsEvaluated()
    {
        var look = Static("Look", f.Int32, Tiered("e", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var tune = f.Method(f.Rig, "Tune", ThisTier.Borrowed);
        var revise = Static("Revise", f.Int32, Tiered("e", f.Engine, OwnershipKind.Borrowed));
        var r = Local("r", f.Rig);
        var s = Local("s", f.Rig);
        var refused = HandBuiltModel.Block(Declare(r, New(f.Rig)), Run(Pass(look, Access(Ref(r), f.First), Returning(CallOn(Ref(r, 37), tune), f.Int32))));
        var sibling = HandBuiltModel.Block(Declare(s, New(f.Rig)), Run(Pass(look, Access(Ref(s), f.First), Pass(revise, Access(Ref(s), f.Second)))));

        AssertPinnedAt37(Flow(refused));
        Assert.Empty(Flow(sibling));
    }

    [Fact]
    public void ACopiedStructIsNotChangedInPlaceWhileALaterArgumentIsEvaluated()
    {
        var widen = f.Method(f.Margin, "Widen", ThisTier.Borrowed);
        var lookMargin = Static("LookMargin", f.Int32, Tiered("m", f.Margin, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var tune = f.Method(f.Rig, "Tune", ThisTier.Borrowed);
        var lookRig = Static("LookRig", f.Int32, Tiered("r", f.Rig, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var m = Local("m", f.Margin, OwnershipKind.Owned);
        var r = Local("r", f.Rig);
        var copied = HandBuiltModel.Block(Declare(m, New(f.Margin)), Run(Pass(lookMargin, Ref(m), Returning(CallOn(Ref(m, 37), widen), f.Int32))));
        var lent = HandBuiltModel.Block(Declare(r, New(f.Rig)), Run(Pass(lookRig, Ref(r), Returning(CallOn(Ref(r), tune), f.Int32))));

        AssertPinnedAt37(Flow(copied));
        Assert.Empty(Flow(lent));
    }

    [Fact]
    public void ALeasePassedTwiceAsBorrowedIsRefusedOnceInTheCall()
    {
        var mix = Static("Mix", f.Void, Tiered("a", f.Engine, OwnershipKind.Borrowed), Tiered("b", f.Engine, OwnershipKind.Borrowed));
        var b = Bound(Parameter("b", f.Engine, OwnershipKind.Borrowed));
        var c = Bound(Parameter("c", f.Engine, OwnershipKind.Borrowed));
        var twice = HandBuiltModel.Block(Run(Pass(mix, Ref(b), Ref(b, 37))));
        var two = HandBuiltModel.Block(Run(Pass(mix, Ref(b), Ref(c))));

        var refused = Assert.Single(Flow(twice));
        Assert.Equal("MIST0229", refused.Number.Value);
        Assert.Empty(Flow(two));
    }

    [Fact]
    public void ThisLentFrozenIsNotChangedWhileTheLeaseLives()
    {
        var rev = f.Method(f.Rig, "Bump", ThisTier.Borrowed);
        var me = Local("me", f.Rig, OwnershipKind.Frozen);
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(me, This(f.Rig)), Run(CallOn(ThisAt(f.Rig, 37), rev, 37)));

        var refused = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), member.Body!, member: member));
        Assert.Equal("MIST0229", refused.Number.Value);
    }

    private static void AssertMovedAt37(IReadOnlyList<Diagnostic> found)
    {
        var moved = Assert.Single(found);
        Assert.Equal("MIST0227", moved.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(moved.Location).Offset);
    }

    private static void AssertPinnedAt37(IReadOnlyList<Diagnostic> found)
    {
        var pinned = Assert.Single(found);
        Assert.Equal("MIST0579", pinned.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(pinned.Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Method member)
    {
        return Diagnose(member.Body!, member);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body, object? member)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body, member: member), .. Tiers(body, member)];
    }

    private IReadOnlyList<Diagnostic> Tiers(Block body, object? member)
    {
        return f.Model.Analyze(new TierAnalyzer(), body, member: member);
    }

    private IReadOnlyList<Diagnostic> Flow(Block body)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), body);
    }

    private IDisposable Entered(params DeclaredType[] types)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(types);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private static CloneExpression Pending(Expression source)
    {
        return new CloneExpression(source.Node, source) { PendingSelf = true };
    }

    private static ThisExpression ThisAt(IMistType type, int offset)
    {
        return new ThisExpression(HandBuiltModel.Node(offset), type);
    }

    private static InvocationExpression CallAt(Method method, int offset)
    {
        return new InvocationExpression(HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(offset), method), [], method.ReturnType, method, []);
    }

    private static InvocationExpression Returning(InvocationExpression call, IMistType type)
    {
        return new InvocationExpression(call.Node, call.Receiver, call.Arguments, type, call.Method, []);
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}