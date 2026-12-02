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
            ("}", new StepUses(["f"], [])),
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
        var entry = new FlowBlock(0);
        var header = new FlowBlock(1);
        var body = new FlowBlock(2);
        var exit = new FlowBlock(3);
        entry.Successors.Add(header);
        header.Successors.Add(body);
        header.Successors.Add(exit);
        body.Successors.Add(header);
        body.Steps.Add(new FlowStep(FlowStepKind.Evaluate, "Eat(a)"));
        var graph = new FlowGraph(entry, exit, [entry, header, body, exit], [new FlowLoop(header, body, null!)], new Dictionary<object, FlowGraph>());

        var refused = Refused(graph, new Dictionary<string, StepUses> { ["Eat(a)"] = Uses(Owner(A, UseAction.Move)) });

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
    public void ATaskHoldsItsGrantUntilItIsAwaited()
    {
        var refused = Straight(
            ("var t = Use(a)", Uses(Owner(A, UseAction.Freeze, until: "t"))),
            ("a.V = 9", Uses(Owner(A.Field("V"), UseAction.Write))),
            ("await t", new StepUses(["t"], [])),
            ("a.V = 9 after", Uses(Owner(A.Field("V"), UseAction.Write))));

        Assert.Equal(["a.V = 9"], refused);
    }

    [Fact]
    public void AtTheEndOfAScopeTheGrantsToItsNamesEndBeforeItsValuesDo()
    {
        var together = Straight(
            ("frozen var f = h.Inner", Uses(Owner(H.Field("Inner"), UseAction.Freeze, until: "f"))),
            ("}", new StepUses(["f"], [Owner(H, UseAction.End)])));
        var outlived = Straight(
            ("frozen var f = h.Inner", Uses(Owner(H.Field("Inner"), UseAction.Freeze, until: "f"))),
            ("} of h only", new StepUses([], [Owner(H, UseAction.End)])));

        Assert.Empty(together);
        Assert.Equal(["} of h only"], outlived);
    }

    private static Use Owner(Place place, UseAction action, object? until = null)
    {
        return new Use(place, Holder.Owner, action, "use", until);
    }

    private static StepUses Uses(params Use[] uses)
    {
        return new StepUses([], [.. uses]);
    }

    private static string[] Straight(params (string Label, StepUses Uses)[] steps)
    {
        var entry = new FlowBlock(0);
        var exit = new FlowBlock(1);
        entry.Successors.Add(exit);

        foreach(var (label, _) in steps)
        {
            entry.Steps.Add(new FlowStep(FlowStepKind.Evaluate, label));
        }

        var graph = new FlowGraph(entry, exit, [entry, exit], [], new Dictionary<object, FlowGraph>());

        return Refused(graph, steps.ToDictionary(step => step.Label, step => step.Uses));
    }

    private static string[] Diamond((string Label, StepUses Uses)[] then, (string Label, StepUses Uses)[] otherwise, (string Label, StepUses Uses)[] after)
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

        return Refused(graph, then.Concat(otherwise).Concat(after).ToDictionary(step => step.Label, step => step.Uses));
    }

    private static string[] Refused(FlowGraph graph, Dictionary<string, StepUses> uses)
    {
        var walk = new OwnershipWalk(step => uses[(string)step.Node]);
        var solution = FlowSolution<OwnershipState>.Solve(graph, walk, OwnershipState.Empty);
        var refused = new List<string>();

        solution.Replay((state, step) =>
        {
            if(walk.Judge(state, step).Any())
            {
                refused.Add((string)step.Node);
            }
        });

        return [.. refused.Distinct()];
    }
}