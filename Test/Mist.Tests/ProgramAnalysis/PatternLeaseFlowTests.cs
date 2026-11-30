using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 10.1 over hand-built bodies: a type pattern lends its scrutinee for the pattern's scope, at a
/// tier inferred within borrowed and granted from the scrutinee's state, so a lender is usable again once that scope ends and
/// is refused once while the lease is live.
/// </summary>
[Trait("Tier", "2")]
public sealed class PatternLeaseFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method look;
    private readonly Method take;
    private readonly Method steal;
    private readonly Method grab;
    private readonly Method peek;
    private readonly Field edge;
    private readonly Field width;
    private readonly Method widen;

    public PatternLeaseFlowTests()
    {
        look = f.Method(f.Engine, "Look", ThisTier.ReadonlyRef);
        take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        steal = Static("Steal", f.Void, Parameter("r", f.Rig, OwnershipKind.Borrowed));
        grab = Static("Grab", f.Model.Type("Boolean"), Parameter("e", f.Engine, OwnershipKind.Owned));
        peek = Static("Peek", f.Int32, Parameter("e", f.Engine, OwnershipKind.Frozen));
        edge = f.Margin.FieldsList.Single(field => field.Name == "Edge");
        width = Hold(f.Margin, "Width", f.Int32);
        widen = f.Method(f.Margin, "Widen", ThisTier.Borrowed);
    }

    [Fact]
    public void ALenderIsUsableOnceThePatternsBranchEnds()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Test(Ref(x), n, Run(CallOn(Ref(n), f.Rev))), Run(CallOn(Ref(x), f.Rev))));
    }

    [Fact]
    public void MovingTheLenderWhileThePatternLeaseIsLiveIsRefusedAsItsReadAndAsItsPass()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);

        var refused = Everything(Declare(x, New(f.Engine)), Test(Ref(x), n, Run(Pass(take, Ref(x, 37))), Run(CallOn(Ref(n), look))));

        Assert.Equal(["MIST0229", "MIST0229"], refused.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(refused, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("a nested pattern lease")]
    [InlineData("a declared copy of the pattern lease")]
    public void MovingTheLenderWhileALeaseOfItsPatternLeaseIsLiveIsRefusedAtTheMove(string shape)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var a = Local("a", f.Engine, infers: true);
        var b = Local("b", f.Engine, infers: true);
        Statement[] inner = [Run(Pass(take, Ref(x, 37))), Run(CallOn(Ref(b), look))];
        var outer = shape == "a nested pattern lease" ? Test(Ref(x), a, Test(Ref(a), b, inner)) : Test(Ref(x), a, [Declare(b, Ref(a)), .. inner]);

        var refused = Everything(Declare(x, New(f.Engine)), outer);

        Assert.Equal(2, refused.Count);
        Assert.All(refused, diagnostic => Assert.Equal(("MIST0229", 37), (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Fact]
    public void ABindingOnlyOnePathMadeLendsNothingAfterTheJoin()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var m = Local("m", f.Engine, infers: true);
        var ok = Local("ok", f.Model.Type("Boolean"));

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Declare(ok, Is(Ref(x), m)), Run(CallOn(Ref(x), f.Rev)), Run(Pass(take, Ref(x)))));
    }

    [Fact]
    public void ACopyOfAPatternVariableIsALeaseOfTheSameLender()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var r = Local("r", f.Engine, infers: true);
        var y = Local("y", f.Engine, infers: true);

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Test(Ref(x), r, Declare(y, Ref(r)), Run(CallOn(Ref(y), look)))));
    }

    [Fact]
    public void AWriteThroughAPatternVariableOfAFrozenValueIsRefusedOnce()
    {
        var c = Bound(Parameter("c", f.Engine, OwnershipKind.Frozen));
        var d = Local("d", f.Engine, infers: true);

        var refused = Assert.Single(Everything(Test(Ref(c), d, Run(Assign(Access(Ref(d), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 4))))));

        Assert.Equal("MIST0570", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void HandingOnAPatternVariableOfAFieldLeaseIsAMoveOutOfTheFieldAndAnUnownedSource()
    {
        var b = Bound(Parameter("b", f.Rig, OwnershipKind.Borrowed));
        var x = Local("x", f.Engine, infers: true);
        var r = Local("r", f.Engine, infers: true);

        var found = Everything(Declare(x, Access(Ref(b), f.First)), Test(Ref(x), r, Run(Pass(take, Ref(r, 37)))));

        Assert.Equal(["MIST0584", "MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        var refused = found[0];
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void APatternVariableIsInferredWithinBorrowed()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Test(Ref(x), n, Run(CallOn(Ref(n), f.Rev))));

        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(n));
    }

    [Theory]
    [InlineData("the lender lent borrowed")]
    [InlineData("the lender called borrowed")]
    [InlineData("a field of the lender written")]
    public void ChangingTheLenderWhileItsPatternVariableIsUsedAfterwardsIsRefused(string change)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        Statement changed = change switch
        {
            "the lender lent borrowed" => Run(Pass(tune, Ref(x, 37))),
            "the lender called borrowed" => Run(CallOn(Ref(x, 37), f.Rev)),
            _ => Run(Assign(Access(Ref(x, 37), f.Rpm), HandBuiltModel.Literal(f.Int32, 4L))),
        };
        Statement[] statements = [Declare(x, New(f.Engine)), Test(Ref(x), n, changed, Run(CallOn(Ref(n), look)))];

        var found = Everything(statements);

        Assert.Equal([("MIST0229", 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(HandBuiltModel.Block(statements)).Of(n));
    }

    [Theory]
    [InlineData("the lender lent borrowed with the variable unused")]
    [InlineData("the lender called borrowed after the variable's last use")]
    public void ALenderChangedWhereItsPatternVariableIsNotUsedAfterwardsKeepsTodaysAnswer(string shape)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        Statement[] inside = shape == "the lender lent borrowed with the variable unused"
            ? [Run(Pass(tune, Ref(x)))]
            : [Run(CallOn(Ref(n), look)), Run(CallOn(Ref(x), f.Rev))];
        Statement[] statements = [Declare(x, New(f.Engine)), Test(Ref(x), n, inside)];

        Assert.Empty(Everything(statements));
        Assert.Equal(ThisTier.ReadonlyRef, LocalOwnership.For(HandBuiltModel.Block(statements)).Of(n));
    }

    [Theory]
    [InlineData("a field of the lender read")]
    [InlineData("the lender lent frozen")]
    [InlineData("the lender lent readonly ref")]
    [InlineData("the lender called readonly")]
    [InlineData("a field of the lender read in the same condition")]
    public void ALenderOnlyReadWhileItsPatternVariableIsUsedAfterwardsIsAdmitted(string use)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var see = Static("See", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var show = Static("Show", f.Void, new Parameter("e", f.Engine, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)));
        var boolean = f.Model.Type("Boolean");
        Expression condition = use == "a field of the lender read in the same condition"
            ? new BinaryExpression(HandBuiltModel.Node(), Is(Ref(x), n), BinaryOperatorKind.LogicalAnd,
                new BinaryExpression(HandBuiltModel.Node(), Access(Ref(x), f.Rpm), BinaryOperatorKind.GreaterThan, HandBuiltModel.Literal(f.Int32, 0L), boolean), boolean)
            : Is(Ref(x), n);
        Statement[] inside = use switch
        {
            "a field of the lender read" => [Run(Access(Ref(x), f.Rpm)), Run(CallOn(Ref(n), look))],
            "the lender lent frozen" => [Run(Pass(see, Ref(x))), Run(CallOn(Ref(n), look))],
            "the lender lent readonly ref" => [Run(Pass(show, Ref(x))), Run(CallOn(Ref(n), look))],
            "the lender called readonly" => [Run(CallOn(Ref(x), look)), Run(CallOn(Ref(n), look))],
            _ => [Run(CallOn(Ref(n), look))],
        };

        Assert.Empty(Everything(Declare(x, New(f.Engine)), new IfStatement(condition, HandBuiltModel.Block(inside), null)));
    }

    [Theory]
    [InlineData("the lender lent borrowed", "MIST0229")]
    [InlineData("a field of the lender written", "MIST0229")]
    [InlineData("a field of the lender read", null)]
    public void AScrutineeBehindAnIdentityBangLeasesAsItsPlainForm(string use, string? expected)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        Statement act = use switch
        {
            "the lender lent borrowed" => Run(Pass(tune, Ref(x, 37))),
            "a field of the lender written" => Run(Assign(Access(Ref(x, 37), f.Rpm), HandBuiltModel.Literal(f.Int32, 4L))),
            _ => Run(Access(Ref(x, 37), f.Rpm)),
        };

        var found = Everything(Declare(x, New(f.Engine)), Test(new ResultIdentityExpression(HandBuiltModel.Node(), Ref(x)), n, act, Run(CallOn(Ref(n), look))));

        Assert.Equal(expected is null ? [] : [(expected, 37)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Theory]
    [InlineData("the root lent borrowed")]
    [InlineData("a field of the root written")]
    public void APatternOverAnInferredViewOfALenderChangedUnderItKeepsTodaysAnswer(string change)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var d = Local("d", f.Engine, infers: true);
        var n = Local("n", f.Engine, infers: true);
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        Statement changed = change == "the root lent borrowed"
            ? Run(Pass(tune, Ref(x)))
            : Run(Assign(Access(Ref(x), f.Rpm), HandBuiltModel.Literal(f.Int32, 4L)));

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Declare(d, Ref(x)), Test(Ref(d), n, Run(CallOn(Ref(n), look)), changed, Run(CallOn(Ref(n), look)))));
    }

    [Fact]
    public void APatternVariableIsLeftWhereItsBranchEndsAndOnTheFailingExit()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var branch = Test(Ref(x), n, Run(CallOn(Ref(n), f.Rev)));
        var loop = new WhileStatement(Is(Ref(x), Local("k", f.Engine, infers: true)), HandBuiltModel.Block(new BreakStatement()));
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(Declare(x, New(f.Engine)), branch, loop));
        var left = graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Leave).Select(step => step.Node).ToList();

        Assert.Equal(2, left.Count(node => ReferenceEquals(node, branch.Condition)));
        Assert.Equal(3, left.Count(node => ReferenceEquals(node, loop.Condition)));
    }

    [Theory]
    [InlineData("a write of its own field")]
    [InlineData("an exchange of its owned field")]
    [InlineData("a call that changes it")]
    public void AChangeToTheCopyAStructPatternVariableHoldsIsOneBackendRefusal(string change)
    {
        var x = Local("x", f.Margin, OwnershipKind.Owned);
        var t = Local("t", f.Margin, infers: true);
        Statement inside = change switch
        {
            "a write of its own field" => Run(Assign(Access(Ref(t), width, 37), HandBuiltModel.Literal(f.Int32, 5L))),
            "an exchange of its owned field" => Declare(Local("old", f.Engine, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(t), edge, 37), New(f.Engine), f.Engine)),
            _ => Run(CallOn(Ref(t, 37), widen, 37)),
        };

        var refused = Assert.Single(Everything(Declare(x, New(f.Margin)), Test(Ref(x), t, inside)));

        Assert.Equal("MIST0582", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void AStructPatternVariableIsABorrowedLeaseThatChangesWhatItsClassFieldsReach()
    {
        var x = Local("x", f.Margin, OwnershipKind.Owned);
        var t = Local("t", f.Margin, infers: true);
        Statement[] statements = [Declare(x, New(f.Margin)), Test(Ref(x), t, Run(CallOn(Access(Ref(t), edge), f.Rev)))];

        Assert.Empty(Everything(statements));
        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(HandBuiltModel.Block(statements)).Of(t));
    }

    [Fact]
    public void ASwitchArmLeaseEndsWithTheSwitchSoItsLenderMovesAfterwards()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var k = Local("k", f.Int32);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, n), null, Pass(peek, Ref(n)));

        Assert.Empty(Everything(Declare(x, New(f.Engine)), Declare(k, new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Int32)), Run(Pass(take, Ref(x)))));
    }

    [Fact]
    public void MovingTheLenderInASwitchArmsGuardIsRefusedAsItsReadAndAsItsPass()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Engine, infers: true);
        var k = Local("k", f.Int32);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, n), Pass(grab, Ref(x, 37)), Pass(peek, Ref(n)));

        var refused = Everything(Declare(x, New(f.Engine)), Declare(k, new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Int32)));

        Assert.Equal(["MIST0229", "MIST0229"], refused.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(refused, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void AFreshValueGivenToAPatternLeaseIsRefusedOnce()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var r = Local("r", f.Engine, infers: true);
        var fresh = new NewExpression(HandBuiltModel.Node(37), f.Engine, [], null, [], []);

        var refused = Assert.Single(Everything(Declare(x, New(f.Engine)), Test(Ref(x), r, Run(Assign(Ref(r), fresh)), Run(CallOn(Ref(r), look)))));

        Assert.Equal("MIST0568", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData("an exchange of the leased field through the outer variable", "MIST0229 MIST0229")]
    [InlineData("the outer variable passed borrowed", "MIST0234")]
    public void ChangingWhatAnInnerPatternLeaseHoldsThroughAnOuterOneIsRefusedOnce(string change, string expected)
    {
        var b = Local("b", f.Rig, OwnershipKind.Owned);
        var c = Local("c", f.Rig, infers: true);
        var t = Local("t", f.Engine, infers: true);
        Statement changed = change == "the outer variable passed borrowed"
            ? Run(Pass(steal, Ref(c, 37)))
            : Declare(Local("old", f.Engine, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(c), f.First, 37), New(f.Engine), f.Engine));

        var refused = Everything(Declare(b, New(f.Rig)), Test(Ref(b), c, Test(Access(Ref(c), f.First), t, changed, Run(CallOn(Ref(t), look)))));

        Assert.Equal(expected.Split(' ').Select(number => (number, 37)), refused.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Fact]
    public void AnExchangeThroughAPatternLeaseWhoseGrantWasRefusedIsNotRefusedAgain()
    {
        var b = Local("b", f.Rig, OwnershipKind.Owned);
        var c = Local("c", f.Rig, infers: true);
        var t = Local("t", f.Engine, infers: true);
        var exchange = Declare(Local("old", f.Engine, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(c), f.First), New(f.Engine), f.Engine));

        var found = Everything(Declare(b, New(f.Rig)), Test(Access(Ref(b), f.First), t, Test(Ref(b, 37), c, exchange), Run(CallOn(Ref(t), look))));

        Assert.Equal(["MIST0234", "MIST0229"], found.Select(diagnostic => diagnostic.Number.Value));
        var refused = found[0];

        Assert.Equal("MIST0234", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void HandingOnAPatternVariableOfAFieldLeaseClonesItWhereTheTypeClones()
    {
        var b = Bound(Parameter("b", f.Rig, OwnershipKind.Borrowed));
        var x = Local("x", f.Engine, infers: true);
        var r = Local("r", f.Engine, infers: true);
        var handed = new CloneExpression(HandBuiltModel.Node(), Ref(r)) { PendingFrom = r };
        Statement[] statements = [Declare(x, Access(Ref(b), f.First)), Test(Ref(x), r, Run(Pass(take, handed)))];

        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        using var entered = Entered();

        Assert.Empty(Everything(statements));
        Assert.False(LocalOwnership.IsElided(handed));
    }

    [Theory]
    [InlineData("this", null)]
    [InlineData("a frozen parameter", "MIST0570")]
    public void APatternLeaseOfAFieldHasTheTierItsHolderIsReachedThrough(string holder, string? expected)
    {
        var h = Bound(Parameter("h", f.Rig, OwnershipKind.Frozen));
        var r = Local("r", f.Engine, infers: true);
        var field = Access(holder == "this" ? This(f.Rig) : Ref(h), f.First);

        using var entered = Entered();

        var found = Everything(Test(field, r, Run(Assign(Access(Ref(r), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 4L)))));

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void LendingThisWholeWhileAPatternLeasesItsFieldIsRefusedOnce()
    {
        var r = Local("r", f.Engine, infers: true);
        using var entered = Entered();

        var refused = Assert.Single(Everything(Test(Access(This(f.Rig), f.First), r, Run(Pass(steal, new ThisExpression(HandBuiltModel.Node(37), f.Rig))), Run(CallOn(Ref(r), look)))));

        Assert.Equal("MIST0234", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Fact]
    public void ASwitchArmThatBindsIsLeftOnItsMatchedAndUnmatchedExits()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("n", f.Engine, infers: true)), null, HandBuiltModel.Literal(f.Int32, 1L));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Int32);

        Assert.Equal(2, Left(Declare(x, New(f.Engine)), Run(choice)).Count(node => ReferenceEquals(node, arm)));
    }

    [Theory]
    [InlineData("condition")]
    [InlineData("iterator")]
    public void AForLoopsPatternVariableIsKeyedByTheClauseThatBindsItNeverTheLoop(string clause)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var k = Local("k", f.Engine, infers: true);
        var loop = clause == "condition"
            ? new ForStatement(null, Is(Ref(x), k), null, HandBuiltModel.Block(new BreakStatement()))
            : new ForStatement(null, null, Is(Ref(x), k), HandBuiltModel.Block(new BreakStatement()));
        var key = clause == "condition" ? (object)loop.Condition! : loop.Iterator!;
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), loop);
        var left = Left(body.Statements.ToArray());

        Assert.Same(key, PatternBindings.Homes(body)[k]);
        Assert.Contains(left, node => ReferenceEquals(node, key));
        Assert.DoesNotContain(left, node => ReferenceEquals(node, loop));
    }

    private IDisposable Entered()
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(f.Types.OfType<DeclaredType>());
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private static List<object?> Left(params Statement[] statements)
    {
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(statements));
        return [.. graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Leave).Select(step => step.Node)];
    }

    private IfStatement Test(Expression scrutinee, LocalVariable binding, params Statement[] inside)
    {
        return new IfStatement(Is(scrutinee, binding), HandBuiltModel.Block(inside), null);
    }

    private IsPatternExpression Is(Expression scrutinee, LocalVariable binding)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding), f.Model.Type("Boolean"));
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private IReadOnlyList<Diagnostic> Everything(params Statement[] statements)
    {
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statements);
        IProgramAnalyzer[] analyzers =
        [
            new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new LeaseWriteAnalyzer(), new ExchangeAnalyzer(), new SlotBorrowAnalyzer(),
            new TierInferenceAnalyzer(),
        ];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types], f.Rig, member))];
    }
}