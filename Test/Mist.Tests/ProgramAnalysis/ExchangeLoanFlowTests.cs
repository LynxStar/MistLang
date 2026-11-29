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
/// <c>ref</c> local lends the location it names, and a lease copy of a root reaches that root's fields, or each root's when
/// it may copy several. Each refusal is the one complaint the ownership flow makes, and the rows over a whole member the one
/// complaint every ownership rule makes.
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

    [Theory]
    [InlineData("swapped")]
    [InlineData("replaced")]
    [InlineData("moved through a pending clone")]
    public void AHolderTakenWholeWhileItsFieldIsLentIsRefusedOnce(string exchange)
    {
        var a = exchange == "moved through a pending clone" ? Local("a", session, infers: true) : Owned("a");
        var b = Owned("b");
        var m = Local("m", session, OwnershipKind.Borrowed);
        Statement exchanged = exchange switch
        {
            "swapped" => Run(Swap(Ref(a, 37), Ref(b))),
            "replaced" => Declare(Local("old", session, OwnershipKind.Owned), Replace(Ref(a, 37), New(session))),
            _ => Declare(b, new CloneExpression(HandBuiltModel.Node(37), Ref(a, 37)) { PendingInto = b, PendingFrom = a }),
        };

        Statement made = exchange == "moved through a pending clone" ? Run(New(session)) : Declare(b, New(session));

        AssertAt37("MIST0234", Flow(Declare(a, New(session)), made, Declare(m, Access(Ref(a), next)), exchanged, Run(Pass(look, Ref(m)))));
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
    [InlineData("a frozen lease of it", 1)]
    [InlineData("a borrowed lease of it", 2)]
    [InlineData("a ref local over it", 1)]
    public void ALentLocationIsNotExchanged(string lent, int reports)
    {
        var h = Owned("h");
        var n = Owned("n");
        var lease = lent switch
        {
            "a ref local over it" => new LocalVariable("r", session) { IsRef = true },
            "a borrowed lease of it" => Local("w", session, OwnershipKind.Borrowed),
            _ => Local("w", session, OwnershipKind.Frozen),
        };

        var found = Flow(Declare(h, New(session)), Declare(n, New(session)), Declare(lease, Access(Ref(h), next)), Run(Swap(Access(Ref(h), next, 37), Ref(n))));

        Assert.Equal(Enumerable.Repeat("MIST0229", reports), found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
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

    [Theory]
    [InlineData(false, true, "MIST0569")]
    [InlineData(false, false, null)]
    [InlineData(true, true, "MIST0229")]
    [InlineData(true, false, "MIST0229")]
    public void ACopyableWriteThroughALeaseCopyMeetsALoanTakenThroughThatCopy(bool frozen, bool usedAfter, string? expected)
    {
        var c = Bound(Tiered("c", session, OwnershipKind.Borrowed));
        var d = Local("d", session, infers: true);
        var s = frozen ? Local("s", session, OwnershipKind.Frozen) : Local("s", session, infers: true);
        var freeze = Static("Freeze", f.Void, Tiered("s", session, OwnershipKind.Frozen));
        Statement[] used = usedAfter ? [Run(Pass(freeze, Ref(s, frozen ? 0 : 37)))] : [];
        var member = Member("F", null, [c.Parameter!],
            [Declare(d, Ref(c)), Declare(s, Access(Ref(d), next)), Run(Assign(Access(Access(Ref(d), next, frozen ? 37 : 0), count), HandBuiltModel.Literal(f.Int32, 3))), .. used]);
        IProgramAnalyzer owner = frozen ? new OwnershipAnalyzer() : new TierInferenceAnalyzer();

        var found = f.Model.Analyze(owner, member.Body!, [.. f.Types, session], session, member);

        if(expected is null)
        {
            Assert.Empty(found);
        }
        else
        {
            AssertAt37(expected, found);
        }
    }

    [Fact]
    public void ACopyableWriteThroughARefLocalIsJudgedAtTheFieldOfTheLocationItNames()
    {
        var c = Bound(Tiered("c", session, OwnershipKind.Borrowed));
        var s = Local("s", session, infers: true);
        var r = new LocalVariable("r", session) { IsRef = true };
        var member = Member("F", null, [c.Parameter!],
            Declare(s, Access(Ref(c), next)), Declare(r, Ref(c)), Run(Assign(Access(Access(Ref(r), next, 37), count), HandBuiltModel.Literal(f.Int32, 3))), Run(Pass(look, Ref(s))));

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

    [Theory]
    [InlineData(false, "exchange")]
    [InlineData(true, "exchange")]
    [InlineData(true, "mutate")]
    public void APinnedLocationIsNotChangedByALaterArgumentEvenThroughALeaseCopy(bool throughCopy, string change)
    {
        var c = Bound(Tiered("c", session, OwnershipKind.Borrowed));
        var d = Local("d", session, infers: true);
        var n = Owned("n");
        var pair = Static("Pair", f.Void, Tiered("a", session, OwnershipKind.Borrowed), Tiered("b", session, OwnershipKind.Owned));
        var mark = Static("Mark", f.Void, Tiered("a", session, OwnershipKind.Borrowed), Tiered("k", f.Int32, OwnershipKind.Unrestricted));
        Expression holder()
        {
            return Ref(throughCopy ? d : c);
        }

        var call = change == "exchange"
            ? Pass(pair, Access(holder(), next), Replace(Access(holder(), next, 37), Ref(n)))
            : Pass(mark, Access(holder(), next), Access(Assign(Access(holder(), next, 37), Ref(n)), count));
        Statement[] copied = throughCopy ? [Declare(d, Ref(c))] : [];

        var refused = Assert.Single(Everything(Member("F", null, [c.Parameter!], [.. copied, Declare(n, New(session)), Run(call)])));

        Assert.Equal("MIST0579", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith($"Cannot {change} 'c.Next'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALeaseCopyOfEitherOfTwoRootsLendsTheFieldOfEach(bool swapped)
    {
        var first = Owned("first");
        var second = Owned("second");
        var d = Local("d", session, infers: true);
        var s = Local("s", session, infers: true);
        var n = Owned("n");
        var chosen = new IfStatement(HandBuiltModel.Literal(f.Int32, 1), HandBuiltModel.Block(Run(Assign(Ref(d), Ref(second)))), null);
        Statement written = swapped ? Run(Swap(Access(Ref(second), next, 37), Ref(n))) : Run(Assign(Access(Ref(second), next, 37), New(session)));

        AssertAt37("MIST0229", Everything(Member("F", null, [],
            Declare(first, New(session)), Declare(second, New(session)), Declare(d, Ref(first)), chosen, Declare(s, Access(Ref(d), next)), Declare(n, New(session)),
            written, Run(Pass(look, Ref(s))))));
    }

    [Theory]
    [InlineData(true, "MIST0229 MIST0229 MIST0229 MIST0569 MIST0576")]
    [InlineData(false, "MIST0229 MIST0229 MIST0569")]
    public void ACopyThatNoTierFitsIsReportedByTheFlowAndByItsTier(bool swapped, string expected)
    {
        var c = Bound(Tiered("c", session, OwnershipKind.Borrowed));
        var v = Bound(Tiered("v", session, OwnershipKind.Owned));
        var d = Local("d", session, infers: true);
        var s = Local("s", session, infers: true);
        var freeze = Static("Freeze", f.Void, Tiered("s", session, OwnershipKind.Frozen));
        Statement written = swapped ? Run(Swap(Access(Ref(d), next), Ref(v))) : Run(Assign(Access(Ref(d), next), Ref(v)));

        var found = Everything(Member("F", null, [c.Parameter!, v.Parameter!],
            Declare(d, Ref(c)), Declare(s, Access(Ref(c), next)), written, Run(Pass(freeze, Ref(s)))));

        Assert.Equal(expected, string.Join(' ', found.Select(diagnostic => diagnostic.Number.Value).Order()));
    }

    [Fact]
    public void AStoreThroughThisUnderAFieldLeaseTakenThroughAnAliasOfThisIsRefused()
    {
        var me = Local("me", session, infers: true);
        var s = Local("s", session, infers: true);
        var freeze = Static("Freeze", f.Void, Tiered("s", session, OwnershipKind.Frozen));

        var member = Member("F", ThisTier.Borrowed, [],
            Declare(me, This(session)), Declare(s, Access(Ref(me), next)), Run(Assign(Access(This(session), next), New(session))), Run(Pass(freeze, Ref(s))));
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(session);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        using var entered = Mist.ProgramAnalysis.Flow.FlowGraphs.Enter(f.Model.Model);

        Assert.Equal(["MIST0229", "MIST0229"], Everything(member).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AFieldOfAMovedThisIsNotExchanged()
    {
        var n = Owned("n");
        var consume = Static("Consume", f.Void, Tiered("s", session, OwnershipKind.Owned));
        var moved = new ThisExpression(HandBuiltModel.Node(37), session);

        AssertAt37("MIST0227", Everything(Member("F", ThisTier.Owned, [],
            Run(Pass(consume, This(session))), Declare(n, New(session)), Run(Swap(Access(moved, next), Ref(n))))));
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