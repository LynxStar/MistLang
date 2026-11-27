using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    [Theory]
    [InlineData(OwnershipKind.Frozen, "MIST0231")]
    [InlineData(OwnershipKind.Borrowed, null)]
    public void ASetterIsAReceiverUseAtBorrowed(OwnershipKind lease, string? refused)
    {
        var q = Settable(f.Engine);
        var e = Bound(Parameter("e", f.Engine, lease));
        var body = HandBuiltModel.Block(Run(Assign(SetAt(Ref(e), q), HandBuiltModel.Literal(f.Int32, 7L))));

        Assert.Equal(refused is null ? [] : [refused], Tiers(body, null).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AMemberThatSetsAPropertyOfThisNeedsBorrowed()
    {
        var q = Settable(f.Engine);
        var sets = f.Body(f.Engine, "SetQ", null, Run(Assign(SetAt(This(f.Engine), q), HandBuiltModel.Literal(f.Int32, 7L))));
        var reads = f.Body(f.Engine, "ReadQ", null, Declare(Local("n", f.Int32), SetAt(This(f.Engine), q)));

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Required(sets));
        Assert.Equal(ThisTier.None, new ThisTiers().Required(reads));
    }

    [Theory]
    [InlineData("an owned class", "MIST0210")]
    [InlineData("an ordinary class", null)]
    public void AnExtensionReceiverIsAssignedOnlyWhereThisWouldBe(string receiver, string? refused)
    {
        var type = receiver == "an owned class" ? (IMistType)f.Ticket : f.Counter;
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = type, Receiver = new LocalVariable("self", type) };
        var member = new Method("Re", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = receiver == "an owned class" ? ThisTier.Owned : null,
            Body = HandBuiltModel.Block(Run(Assign(Ref(block.Receiver!), New(type)))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);

        var found = f.Model.Analyze(new PositionAnalyzer(), member.Body, member: member).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(refused is null ? [] : [refused], found);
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

    private Property Settable(ConcreteType holder)
    {
        var property = new Property("Q", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        holder.PropertiesList.Add(property);
        return property;
    }

    private MemberAccessExpression SetAt(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(37), receiver, property.Name, f.Int32, member: new PropertyResult(property, receiver.Type, []));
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