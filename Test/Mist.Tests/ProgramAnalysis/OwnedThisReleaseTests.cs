using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A member that takes <c>this</c> owned is the receiver's last holder: the caller's lifetime of it ends at the call, so
/// the member ends it on every path that does not move it on, and exactly once.
/// </summary>
[Trait("Tier", "2")]
public sealed class OwnedThisReleaseTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("keeps", "AtExit")]
    [InlineData("moves on one branch", "Guarded")]
    [InlineData("moves", "None")]
    public void AMemberThatSpendsThisReleasesItOnThePathsThatStillHoldIt(string shape, string expected)
    {
        var spend = Spending(shape);
        var plan = LocalLifetimes.Plan(spend.Body!, spend);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), plan.ReleaseOf(spend));
        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), DropInsertion.ReleasedThis(spend, spend.Body!, plan));
    }

    [Theory]
    [InlineData(ThisTier.Borrowed)]
    [InlineData(ThisTier.ReadonlyRef)]
    public void AMemberThatOnlyLendsThisReleasesNothing(ThisTier tier)
    {
        var look = new Method("Look", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = tier, Body = HandBuiltModel.Block() };
        var plan = LocalLifetimes.Plan(look.Body!, look);

        Assert.False(plan.Covers(look));
        Assert.Equal(LifetimeRelease.None, DropInsertion.ReleasedThis(look, look.Body!, plan));
    }

    [Fact]
    public void TheTypesOwnDropIsNotASecondHolderOfThis()
    {
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned, Body = HandBuiltModel.Block() };

        Assert.Equal(LifetimeRelease.None, DropInsertion.ReleasedThis(drop, drop.Body!, LocalLifetimes.Plan(drop.Body!, drop)));
    }

    [Theory]
    [InlineData("keeps", 1, 0)]
    [InlineData("moves on one branch", 1, 1)]
    [InlineData("moves", 0, 0)]
    public void TheMemberDropsThisInItsFinallyUnderTheFlagAMoveClears(string shape, int drops, int handed)
    {
        var emitted = EmittedMethod(Spending(shape), f.Token);

        Assert.Equal(drops, emitted.Split("this.Drop();").Length - 1);
        Assert.Equal(handed, emitted.Split("MistOwnership.Handed(this, ref ").Length - 1);
    }

    [Theory]
    [InlineData("keeps", 1)]
    [InlineData("moves on one branch", 1)]
    [InlineData("moves", 0)]
    public void PurityJudgesTheDropOfThisWhereTheMemberStillHoldsIt(string shape, int drops)
    {
        var spend = Spending(shape);

        var exits = PurityJudge.ExitDrops(spend.Body!, spend).Where(exit => exit.Name == "this").ToList();

        Assert.Equal(drops, exits.Count);
        Assert.All(exits, exit => Assert.Same(spend.DeclarationNode, exit.At));
    }

    private Method Spending(string shape)
    {
        Statement moved = Run(f.Call(f.Take, new ThisExpression(HandBuiltModel.Node(), f.Token)));
        var body = shape switch
        {
            "keeps" => HandBuiltModel.Block(),
            "moves on one branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(moved))),
            _ => HandBuiltModel.Block(moved),
        };

        var spend = new Method("Spend", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned, Body = body, DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(spend);
        return spend;
    }
}