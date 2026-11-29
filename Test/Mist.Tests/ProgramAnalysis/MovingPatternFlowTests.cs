using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 10.3 over hand-built bodies: a moving binding reserves its holder where it binds, takes it where
/// its region is entered or where it is first handed off, and gives it back on a test's failing exit (10.6 for arms).
/// </summary>
[Trait("Tier", "2")]
public sealed class MovingPatternFlowTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AHolderTestedAgainWithoutARefillIsUsedAfterItsMove()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);

        AssertOnly("MIST0227", f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), new WhileStatement(f.Moving(Ref(x), f.Local("t")), HandBuiltModel.Block()))));
    }

    [Fact]
    public void AHolderRefilledInTheLoopBodyCanBeTestedAgain()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(x, f.New(1)), new WhileStatement(f.Moving(Ref(x), f.Local("t")), HandBuiltModel.Block(Run(Assign(x, f.New(2))))));

        Assert.Empty(f.AnalyzeMoves(body));
    }

    [Fact]
    public void ATestNoBranchGuardsTakesTheHolderAsItMatches()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var ok = f.Local("ok", f.Boolean);

        AssertOnly("MIST0227", f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(ok, f.Moving(Ref(x), f.Local("t"))), Run(f.Call(f.Take, Ref(x))))));
    }

    [Fact]
    public void AHolderUsedBeforeTheBranchIsEnteredIsReservedForTheBinding()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var condition = f.Both(f.Moving(Ref(x), f.Local("t")), f.Call(f.Peek, Ref(x)));

        AssertOnly("MIST0227", f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), When(condition, HandBuiltModel.Block()))));
    }

    [Fact]
    public void ALaterTestThatFailsLeavesTheHolderOwning()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var condition = f.Both(f.Moving(Ref(x), f.Local("t")), f.Condition());
        var body = HandBuiltModel.Block(Declare(x, f.New(1)), When(condition, HandBuiltModel.Block(), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(x))))));

        Assert.Empty(f.AnalyzeMoves(body));
    }

    [Fact]
    public void AHandOffBeforeTheBranchTakesTheHolderOnEveryExit()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var t = f.Local("t");
        var condition = f.Both(f.Moving(Ref(x), t), f.Call(f.Take, Ref(t)));
        var body = HandBuiltModel.Block(Declare(x, f.New(1)), When(condition, HandBuiltModel.Block(), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(x))))));

        AssertOnly("MIST0227", f.AnalyzeMoves(body));
    }

    [Fact]
    public void AHolderLentWhereTheBindingBindsIsRefusedOnce()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var lent = f.Local("lent", f.Token, OwnershipKind.Frozen);
        var body = HandBuiltModel.Block(Declare(x, f.New(1)), Declare(lent, Ref(x)), When(f.Moving(Ref(x), f.Local("t")), HandBuiltModel.Block()), Run(f.Call(f.Peek, Ref(lent))));

        AssertOnly("MIST0229", f.AnalyzeMoves(body));
    }

    [Fact]
    public void ABindingWhoseMoveWasRefusedHoldsNoLoanOfItsHolder()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var lent = f.Local("lent", f.Token, OwnershipKind.Frozen);
        var t = f.Local("t");
        var body = HandBuiltModel.Block(
            Declare(x, f.New(1)), Declare(lent, Ref(x)), When(f.Moving(Ref(x), t), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t))))), Run(f.Call(f.Peek, Ref(lent))));

        Assert.Equal(["MIST0229", "MIST0229"], f.AnalyzeMoves(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ALeaseOfAHolderAlreadyMovedLendsNothingTheMoveTook()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var t = f.Local("t");
        var condition = f.Both(f.Moving(Ref(x), t), f.Lending(Ref(x), f.Local("w")));

        AssertOnly("MIST0227", f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), When(condition, HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t))))))));
    }

    [Theory]
    [InlineData("the arm's binding", "MIST0593")]
    [InlineData("the tested value", "MIST0593")]
    [InlineData("the arm's binding before a catch-all", null)]
    public void AGuardThatEndsAValueALaterArmTestsIsRefusedOnce(string ended, string? expected)
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var t = f.Local("t");
        var first = ended == "the tested value"
            ? new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, null), f.Call(f.Take, Ref(x)), HandBuiltModel.Literal(f.Int32, 1))
            : new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, t) { MovesScrutinee = true }, f.Call(f.Take, Ref(t)), HandBuiltModel.Literal(f.Int32, 1));
        Pattern later = ended == "the arm's binding before a catch-all"
            ? new CatchAllPattern(HandBuiltModel.Node(), f.Token, null)
            : new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("u"));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [first, new SwitchArm(HandBuiltModel.Node(), later, null, HandBuiltModel.Literal(f.Int32, 2))], f.Int32);

        var found = f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("r", f.Int32), choice)));

        if(expected is null)
        {
            Assert.Empty(found);
        }
        else
        {
            AssertOnly(expected, found);
        }
    }

    [Theory]
    [InlineData("a write of the tested value")]
    [InlineData("an exchange of the tested value")]
    [InlineData("a slot borrow of the tested value")]
    [InlineData("a borrow of the tested field's holder")]
    [InlineData("a call that writes the tested field")]
    public void AGuardThatChangesTheTestedValueIsRefusedOnce(string change)
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var renew = Static("Renew", new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed), f.Token);
        var burn = Static("Burn", new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Owned), f.Token);
        var clear = Static("Clear", new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed), f.Holder);
        var reset = new Method("Reset", f.Boolean, [], default) { DeclaringType = f.Holder, Body = HandBuiltModel.Block(Run(Store(f.First, f.New(9))), Return(HandBuiltModel.Literal(f.Boolean, false))) };
        f.Holder.MethodsList.Add(reset);
        var field = change is "a borrow of the tested field's holder" or "a call that writes the tested field";
        Expression guard = change switch
        {
            "a write of the tested value" => new IsPatternExpression(HandBuiltModel.Node(), Assign(x, f.New(2)), new TypeTestPattern(HandBuiltModel.Node(), f.Token, null), f.Boolean),
            "an exchange of the tested value" => f.Call(burn, new ReplaceExpression(HandBuiltModel.Node(), Ref(x), f.New(2), f.Token)),
            "a slot borrow of the tested value" => f.Call(renew, Ref(x)),
            "a borrow of the tested field's holder" => f.Call(clear, Ref(h)),
            _ => new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(h), "Reset", f.Boolean), [], f.Boolean, reset, []),
        };
        Expression tested = field ? new MemberAccessExpression(HandBuiltModel.Node(), Ref(h), "First", f.Token, member: new FieldResult(f.First, f.Holder, [])) : Ref(x);
        var first = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, null), guard, HandBuiltModel.Literal(f.Int32, 1));
        var later = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("u")), null, HandBuiltModel.Literal(f.Int32, 2));
        var choice = new SwitchExpression(HandBuiltModel.Node(), tested, [first, later], f.Int32);

        AssertOnly("MIST0593", f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(h, Fresh(f.Holder)), Declare(f.Local("r", f.Int32), choice))));
    }

    [Fact]
    public void AHolderUsedAfterABranchItsBindingNeverEnteredIsStillMovedWhereTheTestMatched()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);

        AssertOnly("MIST0227", f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), When(f.Moving(Ref(x), f.Local("t", f.Token, OwnershipKind.Owned)), HandBuiltModel.Block()), Run(f.Call(f.Take, Ref(x))))));
    }

    [Theory]
    [InlineData("a temporary a test owns")]
    [InlineData("an arm whose result is its binding")]
    [InlineData("a binding a while condition moves")]
    [InlineData("a temporary a while condition owns")]
    public void AnOwningBindingMayBeHandedOn(string shape)
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var t = f.Local("t", f.Token, OwnershipKind.Owned);
        var owner = new IsPatternExpression(HandBuiltModel.Node(), f.Call(f.Make), new TypeTestPattern(HandBuiltModel.Node(), f.Token, t), f.Boolean);
        Statement statement = shape switch
        {
            "a temporary a test owns" => When(owner, HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t))))),
            "an arm whose result is its binding" => Declare(f.Local("y", f.Token, OwnershipKind.Owned), new SwitchExpression(HandBuiltModel.Node(), Ref(x),
                [new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, t) { MovesScrutinee = true }, null, Ref(t)),
                    new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, f.New(2))], f.Token)),
            "a binding a while condition moves" => new WhileStatement(f.Moving(Ref(x), t), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t))), Run(Assign(x, f.New(2))))),
            _ => new WhileStatement(f.Both(f.Condition(), owner), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t))))),
        };

        Assert.Empty(f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), statement)));
    }

    private Method Static(string name, ParameterModifier modifier, IMistType type)
    {
        var method = new Method(name, f.Boolean, [new Parameter("p", type, modifier) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) }], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        f.Sink.MethodsList.Add(method);
        return method;
    }

    private static void AssertOnly(string number, IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> found)
    {
        Assert.Equal(number, Assert.Single(found).Number.Value);
    }
}