using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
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

    private static void AssertOnly(string number, IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> found)
    {
        Assert.Equal(number, Assert.Single(found).Number.Value);
    }
}