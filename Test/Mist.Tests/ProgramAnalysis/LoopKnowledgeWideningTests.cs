using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LoopKnowledgeWideningTests
{
    [Theory]
    [InlineData(false, 0.0, null)]
    [InlineData(true, 3.0, "MIST0272")]
    public void ARealBoundThatGrewAcrossIterationsStaysOpenAfterTheLoop(bool grew, double bound, string? expected)
    {
        var h = new HandBuiltRefinements();
        var flag = Local(h.Bool, "flag");
        var first = Local(h.Double, "first");
        var second = Local(h.Double, "second");
        var third = Local(h.Double, "third");

        // Three hops make first's known values change on the header's third revisit, the first round FactFlow widens.
        var findings = h.Built.Analyze(new RefinementAnalyzer(), Block(
            Give(first, h.Literal(0.0)), Give(second, h.Literal(0.0)), Give(third, h.Literal(0.0)),
            new WhileStatement(flag, Block(Evaluate(Assign(first, second)), Evaluate(Assign(second, third)), Evaluate(Assign(third, h.Literal(3.0))))),
            Need(first, h.Refine(h.Double, grew ? ComparisonKind.LessThanOrEqual : ComparisonKind.GreaterThanOrEqual, bound))));

        Assert.Equal(expected, Assert.Single(findings.Select(finding => finding.Number.Value).DefaultIfEmpty()));
    }

    [Fact]
    public void ALengthThatShrinksEveryIterationSettlesWithinAFewRounds()
    {
        var h = new HandBuiltRefinements();
        var flag = Local(h.Bool, "flag");
        var items = Local(h.Sequence(), "items");
        var body = Block(Give(items, h.Array(1000, erased: true)),
            new WhileStatement(flag, Block(Evaluate(Assign(items, h.Sliced(items, h.Slice(h.Literal(1L), null)))))));
        var graph = FlowGraphBuilder.Build(body);
        var counting = new Counting(new FactFlow(new FlowGraphs(), BodyHolders.None, new LiftedReturns(new FlowGraphs()), graph: graph));

        var solution = FlowSolution<FactState>.Solve(graph, counting, FactFlow.Nothing);

        var head = solution.At(Assert.Single(graph.Loops).Header);
        Assert.True(head.TryGetValue(items.Local, out var known));
        Assert.Equal(Admitted.Between(0, 1000), known.Length);
        Assert.True(counting.Steps < 128, $"The solver took {counting.Steps} steps.");
    }

    [Theory]
    [InlineData(1, 1L)]
    [InlineData(5, long.MaxValue)]
    public void SwappingSequenceHoldersSettlesWithSoundLengths(int relayLength, long expectedHigh)
    {
        var h = new HandBuiltRefinements();
        var flag = Local(h.Bool, "flag");
        var choose = Local(h.Bool, "choose");
        var sequence = h.Sequence();
        var first = Local(sequence, "first");
        var second = Local(sequence, "second");
        var temporary = Local(sequence, "temporary");
        var relay = Local(sequence, "relay");
        var incoming = Local(sequence, "incoming");
        var body = Block(
            Give(first, h.Array(1, erased: true)), Give(second, h.Array(1, erased: true)),
            Give(temporary, h.Array(1, erased: true)), Give(relay, h.Array(1, erased: true)), Give(incoming, h.Array(1, erased: true)),
            new WhileStatement(flag, Block(
                Evaluate(Assign(relay, incoming)), Evaluate(Assign(incoming, h.Array(relayLength, erased: true))),
                Evaluate(Assign(temporary, first)), Evaluate(Assign(first, second)), Evaluate(Assign(second, temporary)),
                If(choose, Evaluate(Assign(first, relay))))));
        var graph = FlowGraphBuilder.Build(body);
        var counting = new Counting(new FactFlow(new FlowGraphs(), BodyHolders.None, new LiftedReturns(new FlowGraphs()), graph: graph));

        var solution = FlowSolution<FactState>.Solve(graph, counting, FactFlow.Nothing);

        var head = solution.At(Assert.Single(graph.Loops).Header);
        var expected = Admitted.Between(1, expectedHigh);
        Assert.True(head.TryGetValue(first.Local, out var firstKnown));
        Assert.Equal(expected, firstKnown.Length);
        Assert.True(head.TryGetValue(second.Local, out var secondKnown));
        Assert.Equal(expected, secondKnown.Length);
        Assert.True(counting.Steps < 256, $"The solver took {counting.Steps} steps.");
    }

    private sealed class Counting(FactFlow inner) : IFlowLattice<FactState>
    {
        public int Steps { get; private set; }

        public FactState Join(FactState left, FactState right)
        {
            return inner.Join(left, right);
        }

        public bool Same(FactState left, FactState right)
        {
            return inner.Same(left, right);
        }

        public FactState Transfer(FactState state, FlowStep step)
        {
            Assert.True(++Steps < 1000, "The loop did not settle.");
            return inner.Transfer(state, step);
        }

        public FactState PrepareWiden(FactState joined, FactState incoming, FlowBlock header)
        {
            return inner.PrepareWiden(joined, incoming, header);
        }

        public FactState Widen(FactState previous, FactState joined, int round)
        {
            return inner.Widen(previous, joined, round);
        }
    }
}