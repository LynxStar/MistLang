using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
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
/// The flow of an exchange of an owned value (ownership-v3 Requirement 8.7) and of a <c>ref</c> local's loan (9.4) over
/// hand-built bodies: an exchanged location must be Live, a swap moves neither operand and a replace moves its value, a
/// <c>ref</c> local lends the location it names, and a lease copy of a root reaches that root's fields. Each refusal is the
/// one complaint every ownership rule makes.
/// </summary>
[Trait("Tier", "2")]
public sealed class ExchangeLoanFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly Field next;
    private readonly Field count;
    private readonly Method keep;
    private readonly Method look;

    public ExchangeLoanFlowTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        next = Hold(session, "Next", session);
        count = Hold(session, "Count", f.Int32);
        keep = Static("Keep", f.Void, Tiered("s", session, OwnershipKind.Owned));
        look = Static("Look", f.Void, new Parameter("s", session, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));
    }

    [Fact]
    public void AMovedLocationIsNotExchanged()
    {
        var a = Owned("a");
        var b = Owned("b");

        AssertAt37("MIST0227", Flow(Declare(a, New(session)), Declare(b, New(session)), Run(Pass(keep, Ref(a))), Run(Swap(Ref(a, 37), Ref(b)))));
    }

    [Fact]
    public void ASwapMovesNeitherOperand()
    {
        var a = Owned("a");
        var b = Owned("b");

        Assert.Empty(Flow(Declare(a, New(session)), Declare(b, New(session)), Run(Swap(Ref(a), Ref(b))), Run(Pass(keep, Ref(a))), Run(Pass(keep, Ref(b)))));
    }

    [Fact]
    public void AReplaceMovesItsValue()
    {
        var h = Owned("h");
        var v = Owned("v");
        var old = Owned("old");

        AssertAt37("MIST0227", Flow(
            Declare(h, New(session)), Declare(v, New(session)), Declare(old, Replace(Access(Ref(h), next), Ref(v))), Run(Pass(keep, Ref(v, 37)))));
    }

    [Theory]
    [InlineData("a frozen lease of it")]
    [InlineData("a ref local over it")]
    public void ALentLocationIsNotExchanged(string lent)
    {
        var h = Owned("h");
        var n = Owned("n");
        var lease = lent == "a ref local over it" ? new LocalVariable("r", session) { IsRef = true } : Local("w", session, OwnershipKind.Frozen);

        AssertAt37("MIST0229", Flow(
            Declare(h, New(session)), Declare(n, New(session)), Declare(lease, Access(Ref(h), next)), Run(Swap(Access(Ref(h), next, 37), Ref(n)))));
    }

    [Fact]
    public void ALocationIsExchangedThroughItsOwnRefLocal()
    {
        var h = Owned("h");
        var r = new LocalVariable("r", session) { IsRef = true };

        Assert.Empty(Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), next)), Declare(Owned("old"), Replace(Ref(r), New(session)))));
    }

    [Fact]
    public void AnInstalledLocationIsNotExchanged()
    {
        var h = Owned("h");
        var installed = new WithBlockStatement(Ref(h), HandBuiltModel.Block(Declare(Owned("old"), Replace(Ref(h, 37), New(session)))));

        AssertAt37("MIST0479", Flow(Declare(h, New(session)), installed));
    }

    [Fact]
    public void ARefLocalBelowAPlaceIsBrokenByWritingThatPlaceButNotByWritingItsLocation()
    {
        var h = Owned("h");
        var r = new LocalVariable("r", f.Int32) { IsRef = true };
        var three = HandBuiltModel.Literal(f.Int32, 3);
        Statement[] declared = [Declare(h, New(session)), Declare(r, Access(Access(Ref(h), next), count))];

        AssertAt37("MIST0229", Flow([.. declared, Run(Assign(Access(Ref(h), next, 37), New(session)))]));
        Assert.Empty(Flow([.. declared, Run(Assign(Access(Access(Ref(h), next), count), three)), Run(Assign(Ref(r), three))]));
    }

    [Fact]
    public void ALeaseCopyOfAParameterReachesItsFieldsSoAStoreThereIsRefusedOnce()
    {
        var c = Bound(Tiered("c", session, OwnershipKind.Borrowed));
        var d = Local("d", session, infers: true);
        var s = Local("s", session, infers: true);
        var member = Member("F", null, [c.Parameter!],
            Declare(d, Ref(c)), Declare(s, Access(Ref(d), next)), Run(Assign(Access(Ref(c), next, 37), New(session))), Run(Pass(look, Ref(s))));

        AssertAt37("MIST0229", Everything(member));
    }

    [Fact]
    public void ALocalASwapFillsOwnsWhatItIsGiven()
    {
        var n = Local("n", session, infers: true);
        var member = new Method("Give", session, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = session,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(Declare(n, New(session)), Run(Swap(Access(This(session), next), Ref(n))), new ReturnStatement(Ref(n), session)),
        };
        session.MethodsList.Add(member);

        Assert.Empty(Everything(member));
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

    private IReadOnlyList<Diagnostic> Everything(Method member)
    {
        IProgramAnalyzer[] analyzers =
            [new ExchangeAnalyzer(), new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new TierAnalyzer(), new HandOutAnalyzer(), new TierInferenceAnalyzer(), new LeaseWriteAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, session], session, member))];
    }

    private Method Member(string name, ThisTier? tier, Parameter[] parameters, params Statement[] statements)
    {
        var method = new Method(name, f.Void, [.. parameters], DeclarationFragments.Public)
        {
            DeclaringType = session,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(statements),
        };
        session.MethodsList.Add(method);
        return method;
    }

    private LocalVariable Owned(string name)
    {
        return Local(name, session, OwnershipKind.Owned);
    }

    private SwapExpression Swap(Expression left, Expression right)
    {
        return new SwapExpression(HandBuiltModel.Node(), left, right, f.Void);
    }

    private static ReplaceExpression Replace(Expression slot, Expression value)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, value, slot.Type);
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