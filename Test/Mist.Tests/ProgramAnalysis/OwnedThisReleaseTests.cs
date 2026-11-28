using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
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

    [Theory]
    [InlineData("this.Drop()")]
    [InlineData("Drop()")]
    public void AMemberWithNoClauseThatDropsItsLinearReceiverSpendsItAndReleasesItOnlyWhereItDoesNotDrop(string call)
    {
        var finish = Dropping(f.Token, call, declared: null);
        var plan = LocalLifetimes.Plan(finish.Body!, finish);
        var emitted = EmittedMethod(finish, f.Token);

        Assert.Equal(ThisTier.Owned, new ThisTiers().Required(finish));
        Assert.True(LifetimeOwners.SpendsThis(finish));
        Assert.Equal(LifetimeRelease.Guarded, DropInsertion.ReleasedThis(finish, finish.Body!, plan));
        Assert.Equal(1, emitted.Split("MistOwnership.Handed(this, ref ").Length - 1);
        Assert.Equal(1, emitted.Split("this.Drop();").Length - 1);
    }

    [Theory]
    [InlineData("an affine type", ThisTier.Owned)]
    [InlineData("a plain owned type", ThisTier.None)]
    public void OnlyASubstructuralReceiversDropSpendsIt(string shape, ThisTier expected)
    {
        var type = HandBuiltModel.OwnedClass("Job");
        type.Modifiers = type.Modifiers with { Discipline = shape == "an affine type" ? SubstructuralDiscipline.Affine : SubstructuralDiscipline.None };
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });

        Assert.Equal(expected, new ThisTiers().Required(Dropping(type, "this.Drop()", declared: null)));
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, "MIST0232")]
    [InlineData(ThisTier.Owned, null)]
    public void AMemberDeclaredBelowOwnedThatDropsItsReceiverIsReportedOnceByItsClause(ThisTier declared, string? expected)
    {
        var finish = Dropping(f.Token, "this.Drop()", declared);

        var found = new IProgramAnalyzer[] { new TierAnalyzer(), new OwnershipAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, finish.Body!, owner: f.Token, member: finish)).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected is null ? [] : [expected], found);
    }

    [Theory]
    [InlineData("this.Drop()")]
    [InlineData("Drop()")]
    public void AReadOfTheReceiverAfterItsDropIsAUseAfterDrop(string call)
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        f.Token.FieldsList.Add(id);
        var read = new MemberAccessExpression(HandBuiltModel.Node(37), new ThisExpression(HandBuiltModel.Node(37), f.Token), id.Name, f.Int32, member: new FieldResult(id, f.Token, []));
        var finish = Dropping(f.Token, call, declared: null, Run(read));

        var used = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), finish.Body!, owner: f.Token, member: finish));

        Assert.Equal("MIST0227", used.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(used.Location).Offset);
    }

    private Method Dropping(ClassType type, string call, ThisTier? declared, params Statement[] after)
    {
        var drop = type.MethodsList.Single(method => method.Name == "Drop");
        Expression dropped = call == "Drop()"
            ? new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), drop), [], drop.ReturnType, drop, [])
            : DropOf(new ThisExpression(HandBuiltModel.Node(), type));
        var finish = new Method("Finish", f.Void, [], default)
        {
            DeclaringType = type,
            DeclaredThisTier = declared,
            Body = HandBuiltModel.Block([f.If(HandBuiltModel.Block(Run(dropped))), .. after]),
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(41),
        };
        type.MethodsList.Add(finish);
        return finish;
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