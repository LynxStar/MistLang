using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class OwnershipWalkTests
{
    private static readonly Place A = new("a");
    private static readonly Place B = new("b");
    private static readonly Place H = new("h");

    [Fact]
    public void AGrantToACallEndsWhenTheCallReturns()
    {
        var refused = Straight(
            ("Tune(h)", Uses(Owner(H, UseAction.Borrow))),
            ("h.Inner.V = 4", Uses(Owner(H.Field("Inner").Field("V"), UseAction.Write))));

        Assert.Empty(refused);
    }

    [Fact]
    public void AGrantToANameLastsUntilItsScopeEndsWhetherOrNotTheNameIsUsedAgain()
    {
        var refused = Straight(
            ("frozen var f = a", Uses(Owner(A, UseAction.Freeze, until: "f"))),
            ("Look(f)", Uses(new Use(new Place("f"), Holder.Frozen, UseAction.Freeze, "Look(f)"))),
            ("Touch(a)", Uses(Owner(A, UseAction.Borrow))),
            ("}", Releasing("f")),
            ("Touch(a) after", Uses(Owner(A, UseAction.Borrow))));

        Assert.Equal(["Touch(a)"], refused);
    }

    [Fact]
    public void AUseAfterAMoveIsRefusedAndAnAssignmentMakesTheLocalLiveAgain()
    {
        var refused = Straight(
            ("Eat(a)", Uses(Owner(A, UseAction.Move))),
            ("a.V", Uses(Owner(A.Field("V"), UseAction.Read))),
            ("a = new", Uses(Owner(A, UseAction.Replace))),
            ("a.V again", Uses(Owner(A.Field("V"), UseAction.Read))));

        Assert.Equal(["a.V"], refused);
    }

    [Fact]
    public void AMoveOnOneBranchIsAMoveAfterTheJoin()
    {
        var refused = Diamond(
            [("Eat(a)", Uses(Owner(A, UseAction.Move)))],
            [],
            [("a.V", Uses(Owner(A.Field("V"), UseAction.Read)))]);

        Assert.Equal(["a.V"], refused);
    }

    [Fact]
    public void APlaceMovedOnOneBranchAndLentOnTheOtherTakesNoNewValueAfterTheJoin()
    {
        var refused = Diamond(
            [("t = Use(b)", Uses(Owner(B, UseAction.Freeze, until: "t")))],
            [("Sink(b)", Uses(Owner(B, UseAction.Move)))],
            [("b = new", Uses(Owner(B, UseAction.Replace)))]);

        Assert.Equal(["b = new"], refused);
    }

    [Fact]
    public void AMoveInsideALoopIsRefusedBecauseTheNextIterationFindsTheValueMoved()
    {
        var refused = Loop(("Eat(a)", Uses(Owner(A, UseAction.Move))));

        Assert.Equal(["Eat(a)"], refused);
    }

    [Fact]
    public void TheUsesOfOneCallAreJudgedAgainstEachOther()
    {
        var parentAndField = Straight(("Mix(h, h.Inner)", Uses(Owner(H, UseAction.Borrow), Owner(H.Field("Inner"), UseAction.Freeze))));
        var twoFrozen = Straight(("Both(a, a)", Uses(Owner(A, UseAction.Freeze), Owner(A, UseAction.Freeze))));
        var twoBorrowed = Straight(("Both(a, a)", Uses(Owner(A, UseAction.Borrow), Owner(A, UseAction.Borrow))));
        var movedAndLent = Straight(("Take(a, a)", Uses(Owner(A, UseAction.Move), Owner(A, UseAction.Freeze))));

        Assert.NotEmpty(parentAndField);
        Assert.Empty(twoFrozen);
        Assert.NotEmpty(twoBorrowed);
        Assert.NotEmpty(movedAndLent);
    }

    [Fact]
    public void ACallIsRefusedWhicheverOfItsTwoUsesWouldStopTheOther()
    {
        var writeThenLend = Assert.Single(Refusals(("h.Stats.Merge(h)", Uses(Owner(H.Field("Stats"), UseAction.Write, at: "receiver"), Owner(H, UseAction.Borrow, at: "argument")))));
        var readThenMove = Assert.Single(Refusals(("Take(a.V, a)", Uses(Owner(A.Field("V"), UseAction.Read, at: "first"), Owner(A, UseAction.Move, at: "second")))));

        Assert.Equal(("argument", "receiver"), (writeThenLend.Use.At, writeThenLend.Beside?.At));
        Assert.Equal(("second", "first"), (readThenMove.Use.At, readThenMove.Beside?.At));
        Assert.Null(writeThenLend.Moved);
        Assert.Null(writeThenLend.Lent);
        Assert.Null(readThenMove.Moved);
        Assert.Null(readThenMove.Lent);
    }

    [Fact]
    public void AThirdUseOfACallIsJudgedAgainstTheUsesThatWereAllowedOnly()
    {
        var inner = H.Field("Inner");
        var spare = H.Field("Spare");
        var refused = Refusals(("Mix(h.Inner, h, h.Spare)", Uses(Owner(inner, UseAction.Freeze, at: "first"), Owner(H, UseAction.Borrow, at: "second"), Owner(spare, UseAction.Freeze, at: "third"))));
        var allLent = Refusals(("Mix(h, h.Inner, h.Spare)", Uses(Owner(H, UseAction.Borrow, at: "first"), Owner(inner, UseAction.Freeze, at: "second"), Owner(spare, UseAction.Freeze, at: "third"))));

        Assert.Equal(["second"], refused.Select(refusal => refusal.Use.At));
        Assert.Equal(["second", "third"], allLent.Select(refusal => refusal.Use.At));
    }

    [Fact]
    public void ALoopWhoseRefusalsChangeWithTheStateThatEntersItStillEnds()
    {
        var refused = Loop(
            ("var t = Tune(a)", Uses(Owner(A, UseAction.Borrow, until: "t"))),
            ("a = new", Uses(Owner(A, UseAction.Replace))),
            ("var u = Look(a)", Uses(Owner(A, UseAction.Freeze, until: "u"))),
            ("await t", Releasing("t")),
            ("Sink(a)", Uses(Owner(A, UseAction.Move))),
            ("await u", Releasing("u")));

        Assert.Equal(["var t = Tune(a)", "Sink(a)"], refused);
    }

    [Fact]
    public void ARowsOwnRefusalComesOutOfTheStepItWasMadeAt()
    {
        var captured = new RowRefusal(RowReason.Captured, "() => a", "a");
        var walk = new OwnershipWalk(_ => [new Call { Refused = [captured] }, Call.Of(Owner(A, UseAction.Move))]);

        var judged = walk.Judge(OwnershipState.Empty, new FlowStep(FlowStepKind.Evaluate, "() => a"));

        Assert.Equal<RowRefusal>([captured], judged.Rows);
        Assert.Empty(judged.Uses);
    }

    [Fact]
    public void AfterARefusedEndOfAValueTheGrantsOfItsFieldsAreGoneToo()
    {
        var refused = Straight(
            ("frozen var f = h.Inner", Uses(Owner(H.Field("Inner"), UseAction.Freeze, until: "f"))),
            ("} of h", Uses(Owner(H, UseAction.End))),
            ("h made again", [new Call { Starts = [H] }]),
            ("Tune(h)", Uses(Owner(H, UseAction.Borrow))));

        Assert.Equal(["} of h"], refused);
    }

    [Fact]
    public void ATaskHoldsItsGrantUntilItIsAwaited()
    {
        var refused = Straight(
            ("var t = Use(a)", Uses(Owner(A, UseAction.Freeze, until: "t"))),
            ("a.V = 9", Uses(Owner(A.Field("V"), UseAction.Write))),
            ("await t", Releasing("t")),
            ("a.V = 9 after", Uses(Owner(A.Field("V"), UseAction.Write))));

        Assert.Equal(["a.V = 9"], refused);
    }

    [Fact]
    public void AtTheEndOfAScopeTheGrantsToItsNamesEndBeforeItsValuesDo()
    {
        var together = Straight(
            ("frozen var f = h.Inner", Uses(Owner(H.Field("Inner"), UseAction.Freeze, until: "f"))),
            ("}", Releasing("f", Owner(H, UseAction.End))));
        var outlived = Straight(
            ("frozen var f = h.Inner", Uses(Owner(H.Field("Inner"), UseAction.Freeze, until: "f"))),
            ("} of h only", Uses(Owner(H, UseAction.End))));

        Assert.Empty(together);
        Assert.Equal(["} of h only"], outlived);
    }

    [Fact]
    public void AMakingStepStartsItsPlaceLiveWhateverTheLastIterationLeft()
    {
        var temporary = new Place("new Gauge(1)");
        var refused = Loop(
            ("new Gauge(1)", [new Call { Starts = [temporary] }]),
            ("Sink(new Gauge(1))", Uses(Owner(temporary, UseAction.Move))));

        Assert.Empty(refused);
    }

    [Fact]
    public void TheCallsOfOneStepAreJudgedInOrderEachInTheStateTheOneBeforeLeft()
    {
        var cloneThenTake = Straight(("Keep(a)", [Call.Of(Owner(A, UseAction.Borrow)), Call.Of(Owner(A, UseAction.Borrow))]));
        var moveThenUse = Straight(("a += b", [Call.Of(Owner(A, UseAction.Move)), Call.Of(Owner(A, UseAction.Borrow))]));

        Assert.Empty(cloneThenTake);
        Assert.Equal(["a += b"], moveThenUse);
    }

    [Fact]
    public void ARefusedEndStillRemovesTheState()
    {
        var refused = Straight(
            ("frozen var f = a", Uses(Owner(A, UseAction.Freeze, until: "f"))),
            ("} of a", Uses(Owner(A, UseAction.End))),
            ("a made again", Uses(Owner(A, UseAction.Borrow))));

        Assert.Equal(["} of a"], refused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CleanupReadsContextIfAnyIncomingPathStillHoldsTheValue(bool movesOnBothPaths)
    {
        var read = new Use(H, Holder.Frozen, UseAction.Borrow, "Drop() context") { DropTargets = [A] };
        var refused = Diamond(
            [("left: Eat(a)", Uses(Owner(A, UseAction.Move)))],
            movesOnBothPaths ? [("right: Eat(a)", Uses(Owner(A, UseAction.Move)))] : [],
            [("a = new", Uses(Owner(A, UseAction.Replace), read))]);

        Assert.Equal(movesOnBothPaths ? [] : new[] { "a = new" }, refused);
    }

    [Fact]
    public void TwoUsesOfOneCallThatRefuseEachOtherAreReportedOnceAtTheLaterOperandNamingTheEarlier()
    {
        var moveFirst = Assert.Single(Refusals(("Take(a, a)", Uses(Owner(A, UseAction.Move, at: "first"), Owner(A, UseAction.Freeze, at: "second")))));
        var moveLast = Assert.Single(Refusals(("Take(a, a)", Uses(Owner(A, UseAction.Freeze, at: "first"), Owner(A, UseAction.Move, at: "second")))));

        Assert.Equal(("second", "first"), (moveFirst.Use.At, moveFirst.Beside?.At));
        Assert.Equal(("second", "first"), (moveLast.Use.At, moveLast.Beside?.At));
    }

    [Fact]
    public void ARefusedUseIsNotApplied()
    {
        var refused = Straight(
            ("Take(a, a)", Uses(Owner(A, UseAction.Freeze), Owner(A, UseAction.Move))),
            ("a.V", Uses(Owner(A.Field("V"), UseAction.Read))));

        Assert.Equal(["Take(a, a)"], refused);
    }

    private static Use Owner(Place place, UseAction action, object? until = null, string at = "use")
    {
        return new Use(place, Holder.Owner, action, at, until);
    }

    private static ImmutableArray<Call> Uses(params Use[] uses)
    {
        return [Call.Of(uses)];
    }

    private static ImmutableArray<Call> Releasing(object name, params Use[] uses)
    {
        return [new Call { Releases = [name], Uses = [.. uses] }];
    }

    private static string[] Straight(params (string Label, ImmutableArray<Call> Calls)[] steps)
    {
        return [.. Refusals(steps).Select(refusal => refusal.Step).Distinct()];
    }

    private static List<(string Step, Use Use, Use? Beside, Place? Moved, Grant? Lent)> Refusals(params (string Label, ImmutableArray<Call> Calls)[] steps)
    {
        var entry = new FlowBlock(0);
        var exit = new FlowBlock(1);
        entry.Successors.Add(exit);
        entry.Steps.AddRange(steps.Select(step => new FlowStep(FlowStepKind.Evaluate, step.Label)));
        var graph = new FlowGraph(entry, exit, [entry, exit], [], new Dictionary<object, FlowGraph>());

        return Refused(graph, steps.ToDictionary(step => step.Label, step => step.Calls));
    }

    private static string[] Loop(params (string Label, ImmutableArray<Call> Calls)[] steps)
    {
        var entry = new FlowBlock(0);
        var header = new FlowBlock(1);
        var body = new FlowBlock(2);
        var exit = new FlowBlock(3);
        entry.Successors.Add(header);
        header.Successors.Add(body);
        header.Successors.Add(exit);
        body.Successors.Add(header);
        body.Steps.AddRange(steps.Select(step => new FlowStep(FlowStepKind.Evaluate, step.Label)));
        var graph = new FlowGraph(entry, exit, [entry, header, body, exit], [new FlowLoop(header, body, null!)], new Dictionary<object, FlowGraph>());

        return [.. Refused(graph, steps.ToDictionary(step => step.Label, step => step.Calls)).Select(refusal => refusal.Step).Distinct()];
    }

    private static string[] Diamond((string Label, ImmutableArray<Call> Calls)[] then, (string Label, ImmutableArray<Call> Calls)[] otherwise, (string Label, ImmutableArray<Call> Calls)[] after)
    {
        var entry = new FlowBlock(0);
        var left = new FlowBlock(1);
        var right = new FlowBlock(2);
        var join = new FlowBlock(3);
        var exit = new FlowBlock(4);
        entry.Successors.Add(left);
        entry.Successors.Add(right);
        left.Successors.Add(join);
        right.Successors.Add(join);
        join.Successors.Add(exit);
        left.Steps.AddRange(then.Select(step => new FlowStep(FlowStepKind.Evaluate, step.Label)));
        right.Steps.AddRange(otherwise.Select(step => new FlowStep(FlowStepKind.Evaluate, step.Label)));
        join.Steps.AddRange(after.Select(step => new FlowStep(FlowStepKind.Evaluate, step.Label)));
        var graph = new FlowGraph(entry, exit, [entry, left, right, join, exit], [], new Dictionary<object, FlowGraph>());

        return [.. Refused(graph, then.Concat(otherwise).Concat(after).ToDictionary(step => step.Label, step => step.Calls)).Select(refusal => refusal.Step).Distinct()];
    }

    private static List<(string Step, Use Use, Use? Beside, Place? Moved, Grant? Lent)> Refused(FlowGraph graph, Dictionary<string, ImmutableArray<Call>> calls)
    {
        var walk = new OwnershipWalk(step => calls[(string)step.Node]);
        var solution = FlowSolution<OwnershipState>.Solve(graph, walk, OwnershipState.Empty);
        var refused = new List<(string Step, Use Use, Use? Beside, Place? Moved, Grant? Lent)>();

        solution.Replay((state, step) => refused.AddRange(walk.Judge(state, step).Uses.Select(refusal => ((string)step.Node, refusal.Use, refusal.Beside, refusal.Moved, refusal.Lent))));

        return refused;
    }
}