using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CheckFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class LocalTiersResultsTests
{
    private readonly CheckFragments c = new();

    [Fact]
    public void ATierTheCheckInferredReachesThePlanWhichReleasesTheOwnerAndNotTheLease()
    {
        var u = c.U;
        u.F.Ticket.MethodsList.Add(new Method("Drop", u.F.Int32, [], default) { DeclaringType = u.F.Ticket });
        var look = c.Static("Look", [Lent("seen", "frozen", u.F.Ticket)]);
        var original = new LocalVariable("original", u.F.Ticket) { Ownership = OwnershipKind.Owned };
        var alias = new LocalVariable("alias", u.F.Ticket);
        var outer = c.Static(
            "Outer",
            [],
            new LocalDeclarationStatement(original, UsesFragments.New(u.F.Ticket, null, [])),
            HandBuiltModel.Block(new LocalDeclarationStatement(alias, UsesFragments.Ref(original))),
            Run(UsesFragments.Call(look, null, UsesFragments.Ref(original))));

        var graphs = new FlowGraphs(u.F.Model.Model);
        var declared = graphs.WithOwnership(OwnershipReading.Declared);
        var provisional = LocalLifetimes.Releases(declared, outer.Body!, outer);
        var results = c.Results(_ => Promise.None, graphs);
        var plan = LocalLifetimes.Plan(graphs, outer.Body!);

        Assert.Equal(Holder.Borrowed, results.Locals.Of(alias));
        Assert.Same(results.Locals, plan.Tiers);
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(alias));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(original));
        Assert.Equal(["alias"], provisional.Select(exit => exit.Name));
        Assert.Equal(["original"], LocalLifetimes.Releases(graphs, outer.Body!, outer).Select(exit => exit.Name));
    }

    [Fact]
    public void AWithScopeOverAnOwnedValueAndItsBindingAnswerWhetherTheScopeTookTheValue()
    {
        var u = c.U;
        var lent = Lent("lent", "frozen", u.F.Engine);
        var taken = new LocalVariable("taken", u.F.Engine);
        var viewed = new LocalVariable("viewed", u.F.Engine);
        var taking = new WithBlockStatement(UsesFragments.New(u.F.Engine, null, []), HandBuiltModel.Block(), taken);
        var viewing = new WithBlockStatement(UsesFragments.Ref(lent), HandBuiltModel.Block(), viewed);
        var ordinary = new WithBlockStatement(UsesFragments.New(u.Top, null, []), HandBuiltModel.Block());
        _ = c.Static("Outer", [lent], taking, viewing, ordinary);

        var results = c.Results(_ => Promise.None);

        Assert.Equal(true, results.Takes(taking));
        Assert.Equal(true, results.Takes(taken));
        Assert.Equal(false, results.Takes(viewing));
        Assert.Null(results.Takes(ordinary));
        Assert.False(results.Locals.IsLoan(taken));
        Assert.False(results.Locals.IsView(new FlowGraphs(), taking));
        Assert.True(results.Locals.IsLoan(viewed));
        Assert.True(results.Locals.IsView(new FlowGraphs(), viewing));
    }

    [Fact]
    public void DeclaredReadsStayDeclaredBeforeDuringAndAfterTheCheck()
    {
        _ = c.On("Tune");
        var asked = 0;
        var within = 0;
        var graphs = new FlowGraphs(c.U.F.Model.Model);
        var declared = graphs.WithOwnership(OwnershipReading.Declared);
        Assert.Null(declared.Check());
        Assert.Same(LocalTiers.Declared, declared.Tiers);

        Promise promised(object member)
        {
            asked++;
            within += declared.Check() is null && ReferenceEquals(declared.Tiers, LocalTiers.Declared) ? 1 : 0;

            return Promise.None;
        }

        var results = c.Results(promised, graphs);

        Assert.NotEqual(0, asked);
        Assert.Equal(asked, within);
        Assert.Same(results, graphs.Check());
        Assert.Same(results.Locals, graphs.Tiers);
        Assert.Null(declared.Check());
        Assert.Same(LocalTiers.Declared, declared.Tiers);

        Assert.Same(LocalTiers.Declared, new FlowGraphs().Tiers);
    }

    [Fact]
    public void ARecursiveCheckedReadCannotStartAnotherCheckOrPublishAProvisionalAnswer()
    {
        var graphs = new FlowGraphs(c.U.F.Model.Model);

        _ = Assert.Throws<InvalidOperationException>(() => graphs.Checked(() => graphs.Check()!));

        var results = c.Results(_ => Promise.None, graphs);
        Assert.Same(results, graphs.Check());
    }
}