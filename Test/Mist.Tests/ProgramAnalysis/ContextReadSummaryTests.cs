using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 20.2 to 20.4 over hand-built call graphs: what each member reads from context is the least
/// fixpoint of its clauses and the reads of the calls it makes where no installation of its own is in force.
/// </summary>
[Trait("Tier", "1")]
public sealed class ContextReadSummaryTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly object fetch = new();
    private readonly object bump = new();

    [Fact]
    public void AClauseIsARead()
    {
        var reads = Solve((fetch, Facts([Read(ThisTier.Frozen, "Fetch")])));

        Assert.Equal(ThisTier.Frozen, Assert.Single(reads[fetch]).Tier);
    }

    [Fact]
    public void APlainMemberReadsWhatItsCallsReachThroughAnyNumberOfCalls()
    {
        var mid = new object();
        var outer = new object();

        var reads = Solve((fetch, Facts([Read(ThisTier.Frozen, "Fetch")])), (mid, Facts([], Call(fetch))), (outer, Facts([], Call(mid))));

        Assert.Equal("Fetch", Assert.Single(reads[outer]).Through);
    }

    [Fact]
    public void ACallIsJudgedByWhatItReachesNotByTheProgramsOtherReaders()
    {
        var reader = new object();
        var writer = new object();

        var reads = Solve((fetch, Facts([Read(ThisTier.Frozen, "Fetch")])), (bump, Facts([Read(ThisTier.Borrowed, "Bump")])),
            (reader, Facts([], Call(fetch))), (writer, Facts([], Call(fetch), Call(bump))));

        Assert.Equal(ThisTier.Frozen, Assert.Single(reads[reader]).Tier);
        Assert.Equal((ThisTier.Borrowed, "Bump"), (Assert.Single(reads[writer]).Tier, reads[writer][0].Through));
    }

    [Fact]
    public void MutualRecursionReachesTheReadAtTheLeastFixpoint()
    {
        var a = new object();
        var b = new object();

        var reads = Solve((a, Facts([], Call(b))), (b, Facts([], Call(a), Call(bump))), (bump, Facts([Read(ThisTier.Borrowed, "Bump")])));

        Assert.Equal(ThisTier.Borrowed, Assert.Single(reads[a]).Tier);
        Assert.Equal(ThisTier.Borrowed, Assert.Single(reads[b]).Tier);
    }

    [Fact]
    public void AReadUnderTheMembersOwnInstallationIsNotARead()
    {
        var own = new object();
        var caller = new object();

        var reads = Solve((fetch, Facts([Read(ThisTier.Frozen, "Fetch")])), (own, Facts([], Call(fetch, (f.Ticket, ReadScope.Installed)))), (caller, Facts([], Call(own))));

        Assert.Empty(reads[own]);
        Assert.Empty(reads[caller]);
    }

    [Fact]
    public void AReadUnderAWithOverTheMembersOwnLeaseStaysTheMembers()
    {
        var relay = new object();

        var reads = Solve((bump, Facts([Read(ThisTier.Borrowed, "Bump")])), (relay, Facts([Read(ThisTier.Frozen, "Relay")], Call(bump, (f.Ticket, ReadScope.Relayed)))));

        Assert.Equal(ThisTier.Borrowed, Assert.Single(reads[relay]).Tier);
    }

    [Fact]
    public void AnAbstractSlotReadsWhatAnyOfItsFillersReads()
    {
        var slot = new object();
        var quiet = new object();
        var caller = new object();

        var reads = Solve((slot, Facts([], Call(quiet), Call(bump))), (quiet, Facts([])), (bump, Facts([Read(ThisTier.Borrowed, "Bump")])), (caller, Facts([], Call(slot))));

        Assert.Equal(ThisTier.Borrowed, Assert.Single(reads[caller]).Tier);
    }

    [Fact]
    public void AFunctionValueMadeAtASiteRunsNothingThere()
    {
        var maker = new object();

        var reads = Solve((fetch, Facts([Read(ThisTier.Frozen, "Fetch")])), (maker, Facts([], Call(fetch) with { IsValue = true })));

        Assert.Empty(reads[maker]);
    }

    [Fact]
    public void ACalleeOutsideTheGraphReadsItsOwnClauses()
    {
        var caller = new object();

        var reads = ContextReads.Solve(new Dictionary<object, ReadFacts>(ReferenceEqualityComparer.Instance) { [caller] = Facts([], Call(fetch)) },
            callee => ReferenceEquals(callee, fetch) ? [Read(ThisTier.Frozen, "Fetch")] : []);

        Assert.Equal("Fetch", Assert.Single(reads[caller]).Through);
    }

    [Fact]
    public void AGenericClauseIsClosedByTheCallThatReachesIt()
    {
        var key = new TypeParameter("T", 0, new Scope(null), null);
        var generic = new Method("Reads", f.Int32, [], new MemberModifiers { IsStatic = true });
        generic.ContextBindingsList.Add(new ContextBinding(key, "t"));

        var closed = Assert.Single(ContextReads.Closed([new ContextRead(key, ThisTier.Frozen, "Reads")], generic, [f.Ticket]));

        Assert.Same(f.Ticket, closed.Key);
    }

    private static Dictionary<object, List<ContextRead>> Solve(params (object Member, ReadFacts Facts)[] members)
    {
        return ContextReads.Solve(members.ToDictionary(member => member.Member, member => member.Facts, ReferenceEqualityComparer.Instance), _ => []);
    }

    private ContextRead Read(ThisTier tier, string through)
    {
        return new ContextRead(f.Ticket, tier, through);
    }

    private static ReadFacts Facts(IReadOnlyList<ContextRead> clauses, params ReadSite[] sites)
    {
        return new ReadFacts(clauses, sites);
    }

    private static ReadSite Call(object callee, params (IMistType Key, ReadScope Scope)[] inForce)
    {
        return new ReadSite(callee, inForce);
    }
}