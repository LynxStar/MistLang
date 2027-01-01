using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BodyCheckFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class BodyCheckChargeTests
{
    private readonly BodyCheckFragments f = new();
    private readonly NestedFragments n = new();
    private readonly LocalVariable h;
    private readonly LocalVariable b;

    public BodyCheckChargeTests()
    {
        h = f.Name("h", "owned");
        b = f.Name("b");
    }

    [Fact]
    public void TwoLocalsDeclaredFromOneFieldSettleAtFrozenForBoth()
    {
        var a = f.Name("a");
        var inner = new Place(h).Field(f.U.Inner);

        var findings = f.Check(f.Body(Holder.Borrowed, Declare(a, inner), Declare(b, inner)));

        Assert.Equal((Holder.Frozen, Holder.Frozen), (findings.Annotation.Tiers[a], findings.Annotation.Tiers[b]));
        Assert.Empty(findings.Uses);
        Assert.Empty(findings.Untiered);
    }

    [Fact]
    public void TwoLocalsDeclaredFromOneFieldByOneCallSettleAtFrozenForBoth()
    {
        var a = f.Name("a");
        var inner = new Place(h).Field(f.U.Inner);
        Use lent(LocalVariable name, BodyView view)
        {
            var lends = OwnershipTable.Lends(view.TierOf(name));

            return new Use(inner, view.HolderOf(inner), lends ?? UseAction.Move, "var (a, b)", lends is null ? null : name);
        }

        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Does("var (a, b)", view => [new Call { Uses = [lent(a, view), lent(b, view)], Starts = [new Place(a), new Place(b)] }], FlowStepKind.Declare)));

        Assert.Equal((Holder.Frozen, Holder.Frozen), (findings.Annotation.Tiers[a], findings.Annotation.Tiers[b]));
        Assert.Empty(findings.Uses);
        Assert.Empty(findings.Untiered);
    }

    [Theory]
    [InlineData("frozen", "Frozen", 0)]
    [InlineData("readonly ref", "Frozen", 0)]
    [InlineData("borrowed", "Owner", 1)]
    public void ALocalWhoseOwnDeclaringUseIsRefusedIsLoweredOnlyWhereTheStateThatRefusesItAllowsAWeakerLease(string lease, string expected, int refused)
    {
        var findings = f.Check(f.Body(Holder.Borrowed, Declare(f.Name("k", lease), new Place(h)), Declare(b, new Place(h))));

        Assert.Equal(Enum.Parse<Holder>(expected), findings.Annotation.Tiers[b]);
        Assert.Equal(refused, findings.Uses.Length);
        Assert.Empty(findings.Untiered);
    }

    [Fact]
    public void AScopeIsRaisedBeforeALocalDeclaredUnderItIsChargedForAWriteTheRaisedScopeAllows()
    {
        var c = f.Name("c");
        var a = f.Name("a");

        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Install(c, takes: false, new Place(f.Name("p", "borrowed"))),
            Declare(a, new Place(c)),
            Use("a.V = 9", new Place(a).Field(f.U.V), UseAction.Write),
            Does("the end of a", _ => [new Call { Releases = [a] }], FlowStepKind.End),
            Use("Bump()", new Place(c), UseAction.Borrow, role: UseRole.Installed)));

        Assert.Equal((Holder.Borrowed, Holder.Borrowed), (findings.Annotation.Tiers[c], findings.Annotation.Tiers[a]));
        Assert.Empty(findings.Uses);
        Assert.Empty(findings.Untiered);
    }

    [Theory]
    [InlineData("Frozen")]
    [InlineData("Borrowed")]
    public void AReadNoScopeInstallsAndTheBodyWasNotHandedIsAUseOfAPlaceForItsTypeHeldAtTheTierItAsks(string tier)
    {
        var asked = Enum.Parse<Holder>(tier);
        var called = UsesFragments.Call(n.Static("Reads", n.U.F.Int32, NestedFragments.Reading(n.Conn, asked)), null);
        var ordinary = UsesFragments.Call(n.Static("Counts", n.U.F.Int32, NestedFragments.Reading(n.U.Top, asked)), null);
        var body = HandBuiltModel.Block(NestedFragments.Run(called), NestedFragments.Run(ordinary));

        var read = Assert.Single(Assert.Single(n.At(called, body)).Uses);

        Assert.Equal((new Place(new Installed(n.Conn, asked)), asked, UseRole.Installed), (read.Place, read.Holder, read.Role));
        Assert.True(OwnershipTable.HolderAllows(read.Holder, read.Action, fieldsFollowed: 0));
        Assert.Empty(UsesFragments.Uses(n.At(ordinary, body)));
    }

    [Fact]
    public void TheBodyCheckReportsAReadItWasNotHandedAndJudgesEveryUseOfItInOnePlaceOnceItIs()
    {
        var fetch = n.Static("Fetch", n.U.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen));
        var bump = n.Static("Bump", n.U.F.Int32, NestedFragments.Reading(n.Conn, Holder.Borrowed));
        var body = HandBuiltModel.Block(NestedFragments.Run(UsesFragments.Call(fetch, null)), NestedFragments.Run(UsesFragments.Call(bump, null)));
        var view = n.View(body);
        var member = new CheckedBody(fetch, [body], Holder.Borrowed) { Body = body };

        var found = BodyCheck.Check(new FlowGraphs(), member, view.Signatures, view.Clones);
        var handed = BodyCheck.Check(new FlowGraphs(), member with { Reads = [new ContextRead(n.Conn, Holder.Frozen)] }, view.Signatures, view.Clones);
        var settled = BodyCheck.Check(new FlowGraphs(), member with { Reads = found.Proved.Reads }, view.Signatures, view.Clones);

        Assert.Empty(found.Uses);
        Assert.Equal<ContextRead>([new ContextRead(n.Conn, Holder.Borrowed)], found.Proved.Reads);
        Assert.Equal((new Place(new Installed(n.Conn, Holder.Frozen)), Holder.Frozen), (Assert.Single(handed.Uses).Refusal.Use.Place, handed.Uses[0].Refusal.Holder));
        Assert.Equal<ContextRead>(found.Proved.Reads, handed.Proved.Reads);
        Assert.Empty(settled.Uses);
    }
}