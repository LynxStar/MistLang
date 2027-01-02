using Mist.Common.Diagnostics;

namespace Mist.Tests.Common.Diagnostics;

public sealed class DiagnosticReplayTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAnOpenDecisionCanAppend(bool discarded)
    {
        var decision = new WithheldDecision();
        if(discarded)
        {
            decision.Discard();
        }

        var appended = false;
        var accepted = decision.TryCommit(new DiagnosticOwnership(ReplayFacts.Instance), null, () => appended = true);

        Assert.Equal(!discarded, accepted);
        Assert.Equal(accepted, appended);
        Assert.True(decision.Decided);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void FailedAppendLeavesTheDecisionOpen()
    {
        var decision = new WithheldDecision();
        var parent = new DiagnosticOwnership(ReplayFacts.Instance);
        _ = Assert.Throws<InvalidOperationException>(() =>
            decision.TryCommit(parent, null, () => throw new InvalidOperationException()));
        Assert.False(decision.Decided);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EqualOwnersAreSeparateAndEqualDescriptorsShareOneSequence()
    {
        var bag = new DiagnosticBag();
        object first = 1;
        object second = 1;
        var source = Finding();
        var other = Finding(source.Descriptor with { Title = "Other" });
        bag.Replay(source, first);
        bag.Replay(source, first);
        bag.Replay(other, first);
        bag.Replay(source, second);

        using var scope = bag.ReplayOwnedFailures();
        bag.Replay(Finding(other.Descriptor), first);
        Assert.Same(other, bag.Admitted[^1]);
        bag.Replay(Finding(source.Descriptor with { }), first);
        Assert.Same(source, bag.Admitted[^1]);
        bag.Replay(Finding(), first);
        Assert.NotSame(source, bag.Admitted[^1]);
        bag.Replay(Finding(), second);
        Assert.Same(source, bag.Admitted[^1]);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyEffectiveErrorsBecomeSources(bool promote)
    {
        var bag = new DiagnosticBag();
        bag.Operation.Policy = DiagnosticPolicy.Default with { PromoteAllWarnings = promote };
        var descriptor = DiagnosticFixtures.Descriptor("FIXTURE_REPLAY", "warning", DiagnosticSeverity.Warning,
            policy: PolicyClass.Promotable);
        var source = Finding(descriptor);
        var owner = new object();
        bag.Replay(source, owner);
        bag.Operation.Policy = DiagnosticPolicy.Default;

        using var scope = bag.ReplayOwnedFailures();
        bag.Replay(Finding(descriptor), owner);
        var result = bag.Admitted[^1];
        Assert.Equal(promote, ReferenceEquals(source, result));
        Assert.Equal(promote ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, result.Severity);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void BreachesBypassReplayAndNestedUnwindingRestoresTheOuterSnapshotAndPosition()
    {
        var bag = new DiagnosticBag();
        var owner = new object();
        var first = Finding();
        var late = Finding();
        var last = Finding();
        bag.Replay(first, owner);
        var pending = bag.Withhold(() => bag.Replay(late, owner));
        bag.Replay(last, owner);

        using var outer = bag.ReplayOwnedFailures();
        pending.Commit();
        var requested = Finding();
        var breach = Finding();
        bag.AdmitOwned(owner, new Admission(requested, [breach]));
        Assert.Same(requested, bag.Admitted[^2]);
        Assert.Same(breach, bag.Admitted[^1]);
        bag.Replay(Finding(), owner);
        Assert.Same(first, bag.Admitted[^1]);
        _ = Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using var inner = bag.ReplayOwnedFailures();
            bag.Replay(Finding(), owner);
            Assert.Same(first, bag.Admitted[^1]);
            bag.Replay(Finding(), owner);
            Assert.Same(late, bag.Admitted[^1]);
            throw new InvalidOperationException();
        }));

        bag.Replay(Finding(), owner);
        Assert.Same(last, bag.Admitted[^1]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyCommittedForksAdvanceTheCursorAndAnOlderCommitCannotRewindIt()
    {
        var bag = new DiagnosticBag();
        var owner = new object();
        var sources = new[] { Finding(), Finding(), Finding(), Finding() };
        foreach(var source in sources)
        {
            bag.Replay(source, owner);
        }

        using var scope = bag.ReplayOwnedFailures();
        bag.Replay(Finding(), owner);
        var older = bag.Fork();
        var newer = bag.Fork();
        older.Replay(Finding(), owner);
        newer.Replay(Finding(), owner);
        Assert.Same(sources[1], Assert.Single(older.Admitted));
        Assert.Same(sources[1], Assert.Single(newer.Admitted));
        newer.Replay(Finding(), owner);
        var dropped = newer.Fork();
        dropped.Replay(Finding(), owner);
        newer.ReportsFrom(dropped).Discard();
        bag.ReportsFrom(newer).Commit();
        bag.ReportsFrom(older).Commit();
        bag.Replay(Finding(), owner);
        Assert.Same(sources[3], bag.Admitted[^1]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RepeatedDiscardDoesNotPreventExplicitReplayOrReopenCommit()
    {
        var bag = new DiagnosticBag();
        var withheld = bag.Withhold(() => bag.Add(Finding()));
        withheld.Discard();
        withheld.Discard();
        var earlier = Assert.Single(withheld.Occurrences);
        withheld.Replay(earlier);
        _ = Assert.Throws<InvalidOperationException>(withheld.Commit);
        Assert.Same(earlier, Assert.Single(bag.Admitted));
    }

    private static Diagnostic Finding(MistDiagnostic? descriptor = null)
    {
        return DiagnosticFactory.Create(descriptor ?? ParserDiagnostics.MultipleAccessModifiers,
            new Absent(AbsenceReason.TestOrigin), PipelineStage.Parsing, []).Occurrence;
    }
}