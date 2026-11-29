using Mist.Common.Diagnostics;
using Mist.Generated;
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
/// A slot borrow lends a Live location (ownership-v3 Requirement 7.3 and 7.4): not one moved out of, leased, installed or
/// holding a leased or moved field, through a bare <c>ref</c> local naming it too, and for the call nothing else may touch
/// it. A <c>borrowed ref</c> parameter is relent at every tier, and lending a copyable field is a write its holder allows.
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotBorrowFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly Field next;
    private readonly Field other;
    private readonly Field count;
    private readonly Method rotate;
    private readonly Method bump;

    public SlotBorrowFlowTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        next = Hold(session, "Next", session);
        other = Hold(session, "Other", session);
        count = Hold(session, "Count", f.Int32);
        rotate = Static("Rotate", f.Void, Slot("s", session));
        bump = Static("Bump", f.Void, Slot("n", f.Int32));
    }

    [Fact]
    public void AFrozenOwnerLendsNoSlot()
    {
        var o = Owned("o");
        var v = Local("v", session, OwnershipKind.Frozen);

        AssertAt37("MIST0229", Flow(Declare(o, New(session)), Declare(v, Ref(o)), Run(Lend(rotate, Ref(o, 37)))));
    }

    [Fact]
    public void AMovedOwnerLendsNoSlot()
    {
        var o = Owned("o");
        var take = Static("Take", f.Void, Tiered("t", session, OwnershipKind.Owned));

        AssertAt37("MIST0227", Flow(Declare(o, New(session)), Run(Pass(take, Ref(o))), Run(Lend(rotate, Ref(o, 37)))));
    }

    [Fact]
    public void AHolderWhoseFieldIsLentForTheCallIsNotMovedIntoIt()
    {
        var o = Owned("o");
        var take = Static("Take", f.Void, Slot("s", session), Tiered("o", session, OwnershipKind.Owned));

        AssertAt37("MIST0234", Flow(Declare(o, New(session)), Run(Lend(take, Access(Ref(o), next), Ref(o, 37)))));
    }

    [Fact]
    public void AnInferredHolderWhoseFieldIsLentIsNotBorrowedByTheSameCall()
    {
        var b = Local("b", session, infers: true);
        var peek = Static("Peek", f.Void, Slot("s", session), Tiered("o", session, OwnershipKind.Borrowed));

        AssertAt37("MIST0234", Flow(Declare(b, New(session)), Run(Lend(peek, Access(Ref(b), next), Ref(b, 37)))));
    }

    [Fact]
    public void ASlotLentForTheCallIsNotBorrowedByALaterArgument()
    {
        var s = Owned("s");
        var mix = Static("Mix", f.Void, Slot("a", session), Tiered("b", session, OwnershipKind.Borrowed));

        AssertAt37("MIST0229", Flow(Declare(s, New(session)), Run(Lend(mix, Ref(s), Ref(s, 37)))));
    }

    [Theory]
    [InlineData("the lent slot", "MIST0229 MIST0227")]
    [InlineData("another value", "MIST0227")]
    public void AMoveTheCallsOwnSlotLendRefusesStillMoves(string moved, string expected)
    {
        var s = Owned("s");
        var t = Owned("t");
        var two = Static("Two", f.Void, Slot("a", session), Tiered("b", session, OwnershipKind.Owned));
        var mover = moved == "the lent slot" ? s : t;
        var at = moved == "the lent slot" ? 37 : 0;
        var read = Run(Lend(Static("Look", f.Void, Tiered("l", session, OwnershipKind.Frozen)), Ref(mover, 37 - at)));

        var found = Flow(Declare(s, New(session)), Declare(t, New(session)), Run(Lend(two, Ref(s), Ref(mover, at))), read);

        Assert.Equal(expected.Split(' '), found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void AHolderOfALentFieldIsNotLentByANestedCall()
    {
        var o = Owned("o");
        var g = Static("G", f.Int32, Slot("s", session));
        var outer = Static("F", f.Void, Slot("s", session), Tiered("n", f.Int32, OwnershipKind.Unrestricted));

        AssertAt37("MIST0579", Flow(Declare(o, New(session)), Run(Lend(outer, Access(Ref(o), next), Lend(g, Ref(o, 37))))));
    }

    [Fact]
    public void ALeaseTakenThroughARefLocalIsALeaseOfTheLocationItNames()
    {
        var h = Owned("h");
        var r = new LocalVariable("r", session) { IsRef = true };
        var v = Local("v", session, OwnershipKind.Frozen);
        var lent = Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), next)), Declare(v, Ref(r)), Run(Lend(rotate, Ref(r, 37))));
        var free = Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), next)), Run(Lend(rotate, Access(Ref(h), next))), Run(Lend(rotate, Ref(r))));

        AssertAt37("MIST0229", lent);
        Assert.Empty(free);
    }

    [Fact]
    public void AFieldOfAnInstalledValueIsNotLentAsTheHoldersSlot()
    {
        var p = Owned("p");
        var installed = new WithBlockStatement(Access(Ref(p), next), HandBuiltModel.Block(Run(Lend(rotate, Ref(p, 37)))));

        AssertAt37("MIST0479", Flow(Declare(p, New(session)), installed));
    }

    [Fact]
    public void ACopyableFieldIsLentAsAWriteItsHolderMustAllow()
    {
        var o = Owned("o");
        var v = Local("v", session, OwnershipKind.Frozen);
        var w = Local("w", session, OwnershipKind.Frozen);

        AssertAt37("MIST0229", Flow(Declare(o, New(session)), Declare(v, Ref(o)), Run(Lend(bump, Access(Ref(o, 37), count)))));
        Assert.Empty(Flow(Declare(o, New(session)), Declare(w, Access(Ref(o), next)), Run(Lend(bump, Access(Ref(o), count)))));
    }

    [Fact]
    public void ACopyableFieldOfAHolderFrozenForTheCallIsNotLentToIt()
    {
        var o = Owned("o");
        var look = Static("Look", f.Void, Tiered("c", session, OwnershipKind.Frozen), Slot("n", f.Int32));

        AssertAt37("MIST0229", Flow(Declare(o, New(session)), Run(Lend(look, Ref(o), Access(Ref(o, 37), count)))));
    }

    [Fact]
    public void AFrozenAliasOfThisForbidsLendingAFieldOfThis()
    {
        var me = Local("me", session, OwnershipKind.Frozen);
        var member = f.Body(session, "Tick", null, Declare(me, This(session)), Run(Lend(bump, Access(new ThisExpression(HandBuiltModel.Node(37), session), count))));

        AssertAt37("MIST0229", f.Model.Analyze(new OwnershipAnalyzer(), member.Body!, member: member));
    }

    [Fact]
    public void ABorrowedRefParameterIsRelentAtEveryTier()
    {
        var s = Bound(Slot("s", session));
        var peek = Static("Peek", f.Void, Tiered("b", session, OwnershipKind.Borrowed));
        var look = Static("Look", f.Void, Tiered("c", session, OwnershipKind.Frozen));
        var view = Static("View", f.Void, new Parameter("v", session, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));

        Assert.Empty(Flow(Run(Lend(rotate, Ref(s))), Run(Pass(peek, Ref(s))), Run(Pass(look, Ref(s))), Run(Pass(view, Ref(s))), Run(Lend(rotate, Access(Ref(s), next)))));
    }

    [Fact]
    public void AnUnclonableSlotLeaseMovedIntoAnOwnedParameterIsOneMoveOutOfTheSlot()
    {
        var t = Bound(Slot("t", f.Ticket));
        var keep = Static("Keep", f.Void, Tiered("k", f.Ticket, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Run(Pass(keep, Ref(t, 37))));

        var found = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body).Concat(f.Model.Analyze(new SlotMoveAnalyzer(), body)));

        Assert.Equal("MIST0584", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void SiblingFieldsAreLentByOneCall()
    {
        var x = Owned("x");
        var two = Static("Two", f.Void, Slot("a", session), Slot("b", session));

        Assert.Empty(Flow(Declare(x, New(session)), Run(Lend(two, Access(Ref(x), next), Access(Ref(x), other)))));
    }

    [Fact]
    public void ALentSlotIsLiveAgainAfterTheCall()
    {
        var o = Owned("o");
        var v = Local("v", session, OwnershipKind.Frozen);

        Assert.Empty(Flow(Declare(o, New(session)), Run(Lend(rotate, Ref(o))), Run(Lend(rotate, Ref(o))), Declare(v, Ref(o))));
    }

    private static void AssertAt37(string number, IReadOnlyList<Diagnostic> found)
    {
        var refused = Assert.Single(found);
        Assert.Equal(number, refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Flow(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private LocalVariable Owned(string name)
    {
        return Local(name, session, OwnershipKind.Owned);
    }

    private static Parameter Slot(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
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

    private static InvocationExpression Lend(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            WrittenRef = [.. method.ParametersList.Select(parameter => parameter.Modifier.IsRef)],
        };
    }
}