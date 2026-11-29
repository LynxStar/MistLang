using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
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
    [InlineData(ThisTier.Borrowed, new[] { "MIST0232", "MIST0231" })]
    [InlineData(ThisTier.Owned, new string[0])]
    public void AMemberDeclaredBelowOwnedThatDropsItsReceiverIsReportedByItsClauseAndAtTheDrop(ThisTier declared, string[] expected)
    {
        var finish = Dropping(f.Token, "this.Drop()", declared);

        var found = new IProgramAnalyzer[] { new TierAnalyzer(), new OwnershipAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, finish.Body!, owner: f.Token, member: finish)).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    [Fact]
    public void TheFlowRefusesAnExplicitDropOfAReceiverItsMemberDoesNotOwnWhateverTheDropDeclares()
    {
        var seal = HandBuiltModel.OwnedClass("Seal");
        seal.Modifiers = seal.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        seal.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = seal, DeclaredThisTier = ThisTier.Owned });
        var finish = Dropping(seal, "this.Drop()", ThisTier.Borrowed);

        var refused = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), finish.Body!, owner: seal, member: finish));

        Assert.Equal("MIST0231", refused.Number.Value);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.None, null, new string[0])]
    [InlineData(SubstructuralDiscipline.None, ThisTier.Borrowed, new string[0])]
    [InlineData(SubstructuralDiscipline.Relevant, ThisTier.ReadonlyRef, new string[0])]
    [InlineData(SubstructuralDiscipline.Linear, ThisTier.Borrowed, new[] { "MIST0231" })]
    [InlineData(SubstructuralDiscipline.Affine, ThisTier.Borrowed, new[] { "MIST0231" })]
    public void OnlyADropThatConsumesItsReceiverIsRefusedToAMemberThatDoesNotOwnThis(SubstructuralDiscipline discipline, ThisTier? declared, string[] expected)
    {
        var job = HandBuiltModel.OwnedClass("Job");
        job.Modifiers = job.Modifiers with { Discipline = discipline };
        job.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = job, Body = HandBuiltModel.Block() });
        var finish = Dropping(job, "this.Drop()", declared);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), finish.Body!, owner: job, member: finish);

        Assert.Equal(expected, found.Select(diagnostic => diagnostic.Number.Value));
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

    [Theory]
    [InlineData("drops it on one branch", "Guarded", 1)]
    [InlineData("reads it", null, 0)]
    public void AnExtensionMemberThatDropsItsLinearReceiverReleasesItOnlyWhereItDoesNotDrop(string shape, string? expected, int drops)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = f.Token, Receiver = new LocalVariable("self", f.Token) { IsReceiver = true } };
        var self = new LocalReferenceExpression(HandBuiltModel.Node(), block.Receiver);
        Statement used = shape == "reads it" ? Run(f.Call(f.Peek, self)) : f.If(HandBuiltModel.Block(Run(DropOf(self))));
        var kill = new Method("Kill", f.Void, [], DeclarationFragments.Public) { DeclaringBlock = block, Body = HandBuiltModel.Block(used), DeclarationNode = HandBuiltModel.Node() };
        block.MethodsList.Add(kill);
        var plan = LocalLifetimes.Plan(kill.Body!, kill);

        Assert.Equal(expected is null ? null : Enum.Parse<LifetimeRelease>(expected), DropInsertion.ReleasedReceiver(kill, plan)?.Release);
        var emitted = EmittedMethod(kill);

        Assert.Equal(drops, emitted.Split("self.Drop();").Length - 1);
        Assert.Equal(drops, emitted.Split("MistOwnership.Handed(self, ref ").Length - 1);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ABareCallOfAnExtensionSiblingThatSpendsTheReceiverHandsItOnOnce(bool spends, int handed)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = f.Token,
            CarrierName = "TokenExtensions",
            Receiver = new LocalVariable("self", f.Token) { IsReceiver = true },
        };
        var sibling = new Method(spends ? "Spend" : "Peek", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = spends ? ThisTier.Owned : ThisTier.Borrowed,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        var called = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), sibling), [], f.Void, sibling, []);
        var go = new Method("Go", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = ThisTier.Owned,
            Body = HandBuiltModel.Block(f.If(HandBuiltModel.Block(Run(called)))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.AddRange([sibling, go]);

        string emitted;
        using(CellEmitter.Receiving(block.Receiver, located: false, celled: false))
        {
            emitted = EmittedMethod(go);
        }

        Assert.Equal(handed, emitted.Split("Probe.TokenExtensions.Spend(MistOwnership.Handed(self, ref ").Length - 1);
        Assert.Equal(1 - handed, emitted.Split("Probe.TokenExtensions.Peek(self)").Length - 1);
        Assert.Equal(1, emitted.Split("self.Drop();").Length - 1);
    }

    [Theory]
    [InlineData("drops this", 1)]
    [InlineData("calls a member that spends this", 1)]
    [InlineData("reads this", 0)]
    public void ALocalFunctionThatSpendsAnOwnedThisIsReportedWhereItSpendsIt(string shape, int reports)
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        f.Token.FieldsList.Add(id);
        var spend = Spending("keeps");
        var self = new ThisExpression(HandBuiltModel.Node(), f.Token);
        Expression inside = shape switch
        {
            "drops this" => DropOf(self),
            "calls a member that spends this" => new InvocationExpression(HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(), spend), [], f.Void, spend, []),
            _ => new MemberAccessExpression(HandBuiltModel.Node(), self, id.Name, f.Int32, member: new FieldResult(id, f.Token, [])),
        };
        var dropped = inside is InvocationExpression { Method.Name: "Drop" } drop ? new InvocationExpression(HandBuiltModel.Node(37), drop.Receiver, [], drop.Type, drop.Method, []) : inside;
        var step = new Method("Step", f.Void, [], default) { Body = HandBuiltModel.Block(Run(dropped)) };
        var called = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), step), [], f.Void, step, []);
        var later = new Method("Later", f.Void, [], default) { DeclaringType = f.Token, Body = HandBuiltModel.Block(new LocalFunctionStatement(step, []), Run(called)) };
        f.Token.MethodsList.Add(later);

        var found = f.Model.Analyze(new EscapeAnalyzer(), later.Body!, owner: f.Token, member: later);

        Assert.Equal(reports, found.Count);
        Assert.All(found, captured =>
        {
            Assert.Equal("MIST0269", captured.Number.Value);
            Assert.Equal(37, Assert.IsType<SourceRange>(captured.Location).Offset);
        });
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