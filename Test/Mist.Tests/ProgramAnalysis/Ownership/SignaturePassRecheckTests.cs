using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

public sealed class SignaturePassRecheckTests
{
    private readonly SignatureFragments s = new();

    [Fact]
    [Trait("Tier", "2")]
    public void ABodyIsCheckedAgainOnlyWhereItsOwnSignatureOrOneItsCheckAskedForChanged()
    {
        var alone = Again();
        _ = s.On("Idle", Calls(s.Look, null, OwnedSlotFragments.Access(s.This, s.U.Inner)));
        var calls = Block();
        _ = s.Method(s.U.Gauge, "Reads", s.U.F.Int32, calls);
        var steady = s.On("Steady", Reads(s.U.V));
        calls.Statements = [Calls(steady, s.This)];

        Assert.Equal(alone + 1, Again());

        var relays = Block();
        _ = s.Method(s.U.Gauge, "Outer", s.U.F.Int32, relays);
        var inner = s.On("Inner", s.Writes(s.U.V));
        relays.Statements = [Calls(inner, s.This)];

        Assert.Equal(alone + 1 + 3, Again());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WhatABodyIsReportedFromIsItsCheckUnderTheSignaturesThePassEndedWith()
    {
        var u = s.U;
        var calls = Block();
        var outer = s.Method(u.Gauge, "Outer", u.F.Int32, calls);
        var inner = s.On("Inner", s.Writes(u.V));
        calls.Statements = [Calls(inner, s.This)];
        var relays = Block();
        var twice = s.Method(u.Gauge, "Twice", u.F.Engine, relays);
        var passes = Block();
        var pass = s.Method(u.Gauge, "Pass", u.F.Engine, passes);
        var leak = s.Method(u.Gauge, "Leak", u.F.Engine, Block(new ReturnStatement(OwnedSlotFragments.Access(s.This, u.Inner), u.F.Engine)));
        passes.Statements = [new ReturnStatement(UsesFragments.Call(leak, s.This), u.F.Engine)];
        relays.Statements = [new ReturnStatement(UsesFragments.Call(pass, s.This), u.F.Engine)];

        var solved = s.Solve();
        var reported = solved.Final.ToDictionary(final => final.Body.Member, final => final.Found);

        foreach(var member in new[] { outer, inner, twice, pass, leak, s.Fetch, s.Bump })
        {
            var body = SignaturePass.BodyOf(member, null, solved.Signatures.Of(member));
            var afresh = BodyCheck.Check(new FlowGraphs(), body, solved.Signatures, s.Clones());
            var found = reported[member];

            Assert.Equal(afresh.Proved, found.Proved);
            Assert.Equal(afresh.UnfreshReturns.AsEnumerable(), found.UnfreshReturns.AsEnumerable());
            Assert.Equal(afresh.Uses.AsEnumerable(), found.Uses.AsEnumerable());
            Assert.Equal(afresh.Rows.AsEnumerable(), found.Rows.AsEnumerable());
            Assert.Equal(afresh.View.This, found.View.This);
        }

        Assert.Equal(Holder.Borrowed, reported[outer].View.This);
        _ = Assert.Single(reported[twice].UnfreshReturns);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASignatureChecksAsAnotherWhereACallersCheckCannotTellThemApart()
    {
        var read = new ContextRead(s.N.Conn, Holder.Frozen, s.Fetch);
        var second = new ContextRead(s.U.F.Engine, Holder.Frozen);
        var need = new Need(BodyView.ThisPlace, Holder.Frozen, AsLeaseArgument: false);
        var signature = new MemberSignature(ThisTier.Frozen, [read, second], ReturnsFresh: true, [need]);

        Assert.True(signature.ChecksAs(signature with { Reads = [read, second], Needs = [need] }));
        Assert.True(signature.ChecksAs(signature with { ReturnsFresh = false }));
        Assert.False(signature.ChecksAs(signature with { Level = ThisTier.Borrowed }));
        Assert.False(signature.ChecksAs(signature with { Readonly = true }));
        Assert.False(signature.ChecksAs(signature with { Reads = [read] }));
        Assert.False(signature.ChecksAs(signature with { Reads = [second, read] }));
        Assert.False(signature.ChecksAs(signature with { Reads = [read with { Tier = Holder.Borrowed }, second] }));
        Assert.False(signature.ChecksAs(signature with { Reads = [read with { Through = s.Bump }, second] }));
        Assert.False(signature.ChecksAs(signature with { Needs = [] }));
        Assert.False(signature.ChecksAs(signature with { Needs = [need with { Tier = Holder.Borrowed }] }));
    }

    private int Again()
    {
        var solved = s.Solve();
        _ = solved.Final.ToList();

        return solved.Checks - solved.Bodies;
    }
}