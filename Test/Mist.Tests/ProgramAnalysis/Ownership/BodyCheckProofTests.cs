using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BodyCheckFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class BodyCheckProofTests
{
    private readonly BodyCheckFragments f = new();

    [Theory]
    [InlineData("Read", true, ThisTier.ReadonlyRef, 0)]
    [InlineData("Write", true, ThisTier.Borrowed, 1)]
    [InlineData("Move", false, ThisTier.Owned, 1)]
    public void TheLevelIsTheLeastThatEachUseOfThisNeedsWhateverHolderTheRunWasGiven(string action, bool field, ThisTier expected, int refused)
    {
        var findings = f.Check(f.Body(
            Holder.ReadonlyRef,
            Use("this.V", This.Field(f.U.V), UseAction.Read),
            Use("use", field ? This.Field(f.U.V) : This, Enum.Parse<UseAction>(action))));

        Assert.Equal(expected, findings.Proved.Level);
        Assert.Equal(refused, findings.Uses.Length);
    }

    [Fact]
    public void TheLevelIsTheHighestThatAnyUseOfThisNeedsWhereverInTheBodyThatUseStands()
    {
        var findings = f.Check(f.Body(
            Holder.ReadonlyRef,
            Use("this.V = 1", This.Field(f.U.V), UseAction.Write),
            Use("this.V", This.Field(f.U.V), UseAction.Read)));

        Assert.Equal(ThisTier.Borrowed, findings.Proved.Level);
        Assert.Equal(["this.V = 1"], Refused(findings));
    }

    [Fact]
    public void AGrantATaskBoundToALocalHoldsCountsAtItsOwnActionAndNotAsANameDeclaredFromWhatItLends()
    {
        var t = f.Name("t");
        var body = f.Body(
            Holder.Borrowed,
            Use("this.Bump()", This, UseAction.Borrow, until: t, role: UseRole.Receiver),
            Use("Bump()", new Place(new Installed(f.U.Gauge, Holder.Frozen)), UseAction.Borrow, until: t, role: UseRole.Installed),
            Does("var t", _ => [new Call { Starts = [new Place(t)] }], FlowStepKind.Declare)) with
        {
            Reads = [new ContextRead(f.U.Gauge, Holder.Frozen)],
        };

        var proved = f.Check(body).Proved;

        Assert.Equal(ThisTier.Borrowed, proved.Level);
        Assert.Equal<ContextRead>([new ContextRead(f.U.Gauge, Holder.Borrowed)], proved.Reads);
    }

    [Fact]
    public void TheReceiverOfAnExtensionBlockIsItsMembersThis()
    {
        var self = new LocalVariable("self", f.U.Gauge) { IsReceiver = true };
        var findings = f.Check(f.Body(Holder.ReadonlyRef, Use("Look(self)", new Place(self), UseAction.Freeze)));

        Assert.Equal(ThisTier.Frozen, findings.Proved.Level);
        Assert.Equal(Holder.ReadonlyRef, Assert.Single(findings.Uses).Refusal.Holder);
    }

    [Theory]
    [InlineData(null, ThisTier.ReadonlyRef)]
    [InlineData("Freeze", ThisTier.Frozen)]
    public void ANameDeclaredFromAFieldOfThisCountsAtTheLevelItsOwnUsesNeed(string? used, ThisTier expected)
    {
        var e = f.Name("e");
        var declared = Declare(e, This.Field(f.U.Inner));
        var findings = f.Check(used is null ? f.Body(Holder.Borrowed, declared) : f.Body(Holder.Borrowed, declared, Use("use", new Place(e), Enum.Parse<UseAction>(used))));

        Assert.Equal(Holder.Borrowed, findings.Annotation.Tiers[e]);
        Assert.Equal(expected, findings.Proved.Level);
    }

    [Fact]
    public void AReadUnderAScopeOverThisIsAUseOfThisAtTheTierTheReadNeeds()
    {
        var c = f.Name("c");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Install(c, takes: false, This),
            Use("Bump()", new Place(c), UseAction.Borrow, role: UseRole.Installed)));

        Assert.Equal(Holder.Borrowed, findings.Annotation.Tiers[c]);
        Assert.Equal(ThisTier.Borrowed, findings.Proved.Level);
        Assert.Empty(findings.Uses);
    }

    [Theory]
    [InlineData("Freeze", "Frozen", 0)]
    [InlineData("Borrow", "Borrowed", 1)]
    public void WhatTheBodyReadsFromContextIsTheTierItsUsesAskOfTheInheritedValue(string read, string expected, int refused)
    {
        var inherited = new Installed(f.U.Gauge, Holder.Frozen);
        var body = f.Body(Holder.Borrowed, Use("Fetch()", new Place(inherited), Enum.Parse<UseAction>(read), role: UseRole.Installed)) with
        {
            Reads = [new ContextRead(f.U.Gauge, Holder.Frozen)],
        };

        var findings = f.Check(body);

        Assert.Equal<ContextRead>([new ContextRead(f.U.Gauge, Enum.Parse<Holder>(expected))], findings.Proved.Reads);
        Assert.Equal(refused, findings.Uses.Length);
    }

    [Fact]
    public void AContextReadOneUseNeedsAtBorrowedStaysBorrowedAfterALaterUseAtFrozen()
    {
        var inherited = new Place(new Installed(f.U.Gauge, Holder.Frozen));
        var body = f.Body(
            Holder.Borrowed,
            Use("Bump()", inherited, UseAction.Borrow, role: UseRole.Installed),
            Use("Fetch()", inherited, UseAction.Freeze, role: UseRole.Installed)) with
        {
            Reads = [new ContextRead(f.U.Gauge, Holder.Frozen)],
        };

        Assert.Equal<ContextRead>([new ContextRead(f.U.Gauge, Holder.Borrowed)], f.Check(body).Proved.Reads);
    }

    [Fact]
    public void AWriteThroughANameDeclaredFromTheInheritedValueIsAReadAtBorrowed()
    {
        var x = f.Name("x");
        var body = f.Body(
            Holder.Borrowed,
            Declare(x, new Place(new Installed(f.U.Gauge, Holder.Frozen))),
            Use("x.V = 1", new Place(x).Field(f.U.V), UseAction.Write)) with
        {
            Reads = [new ContextRead(f.U.Gauge, Holder.Frozen)],
        };

        Assert.Equal<ContextRead>([new ContextRead(f.U.Gauge, Holder.Borrowed)], f.Check(body).Proved.Reads);
    }

    [Fact]
    public void InANestedBodyAUseOfAnEnclosingPlaceIsANeedOfItsRootAndItsHolderIsNotJudgedThere()
    {
        var g = f.Name("g", "frozen");
        var k = f.Name("k", "frozen");
        var body = f.Body(
            Holder.Borrowed,
            Use("Tune(g)", new Place(g), UseAction.Borrow),
            Use("Look(g.Inner)", new Place(g).Field(f.U.Inner), UseAction.Freeze),
            Does(
                "frozen var k = g",
                view => [new Call { Uses = [new Use(new Place(g), view.HolderOf(new Place(g)), UseAction.Freeze, "g", k)], Starts = [new Place(k)] }],
                FlowStepKind.Declare)) with
        {
            Nesting = Nesting.Task,
        };

        var findings = f.Check(body);

        Assert.Empty(findings.Uses);
        Assert.Equal<Need>(
            [new Need(new Place(g), Holder.Borrowed, AsLeaseArgument: true), new Need(new Place(g), Holder.Frozen, AsLeaseArgument: false)],
            findings.Proved.Needs);
    }

    [Fact]
    public void ALeaseArgumentWhoseTaskIsBoundToALocalOrDiscardedIsStillALeaseArgument()
    {
        var g = f.Name("g", "owned");
        var u = f.Name("u");
        var body = f.Body(
            Holder.Borrowed,
            Use("var u = Look(g)", new Place(g), UseAction.Freeze, until: u),
            Does("var u", _ => [new Call { Starts = [new Place(u)] }], FlowStepKind.Declare),
            Use("Look(g);", new Place(g), UseAction.Freeze, until: "the block")) with
        {
            Nesting = Nesting.Task,
        };

        Assert.Equal<Need>([new Need(new Place(g), Holder.Frozen, AsLeaseArgument: true)], f.Check(body).Proved.Needs);
    }

    [Fact]
    public void TwoUsesOfOneCallOnAnEnclosingPlaceAreJudgedAgainstEachOtherInTheNestedBody()
    {
        var g = f.Name("g", "frozen");
        var body = f.Body(
            Holder.Borrowed,
            Does("Pair(g, g)", view => [Call.Of(
                new Use(new Place(g), view.HolderOf(new Place(g)), UseAction.Borrow, "first"),
                new Use(new Place(g), view.HolderOf(new Place(g)), UseAction.Borrow, "second"))])) with
        {
            Nesting = Nesting.Task,
        };

        var findings = f.Check(body);
        var refused = Assert.Single(findings.Uses).Refusal;

        Assert.Equal(("second", "first"), (refused.Use.At, refused.Beside?.At));
        Assert.Null(refused.Holder);
        Assert.Equal<Need>([new Need(new Place(g), Holder.Borrowed, AsLeaseArgument: true)], findings.Proved.Needs);
    }

    [Theory]
    [InlineData("Read", "ReadonlyRef")]
    [InlineData("Write", "Borrowed")]
    public void AMemberRunInPlaceOnAStructFieldOfAnEnclosingValueLendsThatValueToTheTask(string action, string expected)
    {
        var g = f.Name("g", "owned");
        var body = f.Body(Holder.Borrowed, Use("g.Stats.Run()", new Place(g).Field(f.U.Stats), Enum.Parse<UseAction>(action), role: UseRole.Receiver)) with
        {
            Nesting = Nesting.Task,
        };

        Assert.Equal<Need>([new Need(new Place(g), Enum.Parse<Holder>(expected), AsLeaseArgument: true)], f.Check(body).Proved.Needs);
    }

    [Fact]
    public void AnAsyncBlocksUseOfThisIsANeedAndAFunctionsIsItsLevel()
    {
        var block = f.Check(f.Body(Holder.Frozen, Use("Tune(this) in a block", This, UseAction.Borrow)) with { Nesting = Nesting.Task });
        var function = f.Check(f.Body(Holder.Frozen, Use("Tune(this) in a function", This, UseAction.Borrow)) with { Nesting = Nesting.Function });

        Assert.Equal<Need>([new Need(This, Holder.Borrowed, AsLeaseArgument: true)], block.Proved.Needs);
        Assert.Equal((ThisTier.None, 0), (block.Proved.Level, block.Uses.Length));
        Assert.Empty(function.Proved.Needs);
        Assert.Equal((ThisTier.Borrowed, 1), (function.Proved.Level, function.Uses.Length));
    }

    [Fact]
    public void ANestedBodysOwnParametersAndLocalsAreJudgedInIt()
    {
        var p = f.Name("p", "owned");
        var own = f.Name("own");
        var body = f.Body(
            Holder.Borrowed,
            Declare(own, new Place("new Gauge(1)")),
            Use("Sink(p)", new Place(p), UseAction.Move),
            Use("Sink(p) again", new Place(p), UseAction.Move),
            Use("Sink(own)", new Place(own), UseAction.Move),
            Use("Look(own)", new Place(own), UseAction.Freeze)) with
        {
            Nesting = Nesting.Function,
            Parameters = [p],
        };

        var findings = f.Check(body);

        Assert.Equal(["Sink(p) again", "Look(own)"], Refused(findings));
        Assert.Empty(findings.Proved.Needs);
    }

    [Fact]
    public void AConstructorsRootsAreWalkedInOrderAndItsChainCallStandsBetweenTheLastArgumentAndTheBlock()
    {
        var p = f.Name("p", "owned");
        var constructor = new Constructor("Gauge", f.U.Gauge, [], default) { ChainKind = ConstructorChainKind.This };
        var argument = f.Root(HandBuiltModel.Literal(f.U.F.Int32, 1L), Use("p.V", new Place(p).Field(f.U.V), UseAction.Read));
        var block = f.Root(HandBuiltModel.Block(), Use("Look(p)", new Place(p), UseAction.Freeze));
        f.Answers(constructor, view => [Call.Of(new Use(new Place(p), view.HolderOf(new Place(p)), UseAction.Move, "this(p)"))]);

        var findings = f.Check(new CheckedBody(constructor, [argument, block], Holder.Borrowed) { Body = block, Parameters = [p] });
        var refused = Assert.Single(findings.Uses);

        Assert.Equal(("Look(p)", "Look(p)", new Place(p), "this(p)"), (refused.Step.Node, refused.Refusal.Use.At, refused.Refusal.Moved, refused.Refusal.MovedAt));
    }

    [Fact]
    public void TheChainCallsOwnUsesAreJudgedAndARefusalOfOneComesBackAtTheConstructorsStep()
    {
        var p = f.Name("p", "frozen");
        var constructor = new Constructor("Gauge", f.U.Gauge, [], default) { ChainKind = ConstructorChainKind.This };
        var block = f.Root(HandBuiltModel.Block());
        f.Answers(constructor, view => [Call.Of(new Use(new Place(p), view.HolderOf(new Place(p)), UseAction.Move, "this(p)"))]);

        var findings = f.Check(new CheckedBody(constructor, [block], Holder.Borrowed) { Body = block, Parameters = [p] });
        var refused = Assert.Single(findings.Uses);

        Assert.Same(constructor, refused.Step.Node);
        Assert.Equal(("this(p)", Holder.Frozen), (refused.Refusal.Use.At, refused.Refusal.Holder));
    }

    [Fact]
    public void EachRootIsWalkedFromTheStateTheRootBeforeItEndedIn()
    {
        var p = f.Name("p", "owned");
        var argument = f.Root(HandBuiltModel.Literal(f.U.F.Int32, 1L), Use("Sink(p)", new Place(p), UseAction.Move));
        var block = f.Root(HandBuiltModel.Block(), Use("Look(p)", new Place(p), UseAction.Freeze));

        var findings = f.Check(new CheckedBody(new Constructor("Gauge", f.U.Gauge, [], default), [argument, block], Holder.Borrowed) { Body = block, Parameters = [p] });
        var refused = Assert.Single(findings.Uses).Refusal;

        Assert.Equal(("Look(p)", new Place(p), "Sink(p)"), (refused.Use.At, refused.Moved, refused.MovedAt));
    }

    [Fact]
    public void ARowsOwnRefusalComesBackWithTheStepItWasMadeAtAndABodyThatUsesNoThisHasNoLevel()
    {
        var a = f.Name("a", "owned");
        var captured = new RowRefusal(RowReason.Captured, "() => a", "a");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Does("() => a", _ => [new Call { Refused = [captured] }]),
            Use("Sink(a)", new Place(a), UseAction.Move)));

        var row = Assert.Single(findings.Rows);

        Assert.Equal(("() => a", captured), (row.Step.Node, row.Refusal));
        Assert.Empty(findings.Uses);
        Assert.Equal(ThisTier.None, findings.Proved.Level);
    }
}