using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The refinement a capture keeps at its Declare step (runtime-dependent-values Requirement 1.4).
/// </summary>
[Trait("Tier", "1")]
public sealed class KeptRefinementDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly LocalVariable n;
    private readonly SlotCapture capture;
    private readonly Value value;

    public KeptRefinementDecisionTests()
    {
        reading = new FactReading(graphs);
        n = new LocalVariable("n", slots.Int);
        capture = slots.Capture(n, slots.Int);
        value = graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node());
    }

    private FactState Declared(params Fact[] facts)
    {
        var state = FactState.Empty with { Bindings = Bindings.Empty.Set(n, value).Set(capture, value) };
        return state with { Bag = facts.Aggregate(state.Bag.Add(Fact.In(value, Between(11, 29))), (bag, fact) => bag.Add(fact)) };
    }

    private static IntegralSet Between(long low, long high)
    {
        return new IntegralSet([new IntegralInterval(low, high)]);
    }

    private IntegralSet Kept(FactState state)
    {
        return SlotReads.Keep(state, capture).Kept[capture];
    }

    [Fact]
    public void WithNoPathConditionTheRefinementIsTheValuesBounds()
    {
        Assert.Equal(Between(11, 29), Kept(Declared()));
    }

    [Fact]
    public void APathConditionNarrowsTheRefinement()
    {
        Assert.Equal(Between(21, 29), Kept(Declared(new Fact(new Term(20).Subtract(new Term(value)), Relation.LessThan))));
    }

    [Fact]
    public void ARelationToAnotherValueStaysOutAndALaterFactLeavesTheRefinementAsKept()
    {
        var m = graphs.FactValues.Create(slots.Int, "m", HandBuiltModel.Node());
        var kept = SlotReads.Keep(Declared(new Fact(new Term(value).Subtract(new Term(m)), Relation.LessThan)), capture);
        var later = kept with { Bag = kept.Bag.Add(new Fact(new Term(value).Subtract(new Term(15)), Relation.Equal)) };

        Assert.Equal(Between(11, 29), kept.Kept[capture]);
        Assert.Equal(Between(11, 29), later.Kept[capture]);
        Assert.Equal(Admitted.Between(11, 29), SlotReads.Refinement(later, capture.Value));
    }

    [Fact]
    public void ARelationTheChainResolvesToABoundNarrowsTheRefinement()
    {
        var k = graphs.FactValues.Create(slots.Int, "k", HandBuiltModel.Node());

        Assert.Equal(Between(11, 15), Kept(Declared(
            new Fact(new Term(value).Subtract(new Term(k)).Subtract(new Term(2))),
            new Fact(new Term(k).Subtract(new Term(13))))));
    }

    [Fact]
    public void ASlotReadThroughAWrittenVariableReadsTheNewValuesHolderAndNotTheCapture()
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var capacity = ring.TypeParametersList[0];
        var cell = new LocalVariable("cell", slots.Closed(ring, capture.Value));
        var (first, second, made) = (graphs.FactValues.Create(cell.Type, "cell", HandBuiltModel.Node()), graphs.FactValues.Create(cell.Type, "cell", HandBuiltModel.Node()), graphs.FactValues.Create(slots.Int, "m", HandBuiltModel.Node()));
        var created = SlotReads.Keep(Declared(), capture) with
        {
            Bindings = Declared().Bindings.Set(cell, first).Set(new MemberHolder(first, capacity), value),
        };
        var rewritten = created with { Bindings = created.Bindings.Set(cell, second).Set(new MemberHolder(second, capacity), made) };

        Assert.Equal(new Term(value), SlotReads.Value(ref created, reading, capture.Value, HandBuiltRefinements.Read(cell), capacity)!);
        Assert.Equal(new Term(made), SlotReads.Value(ref rewritten, reading, capture.Value, HandBuiltRefinements.Read(cell), capacity)!);

        var unwritten = created with { Bindings = created.Bindings.Set(cell, graphs.FactValues.Create(cell.Type, "cell", HandBuiltModel.Node())) };
        var fresh = SlotReads.Value(ref unwritten, reading, capture.Value, HandBuiltRefinements.Read(cell), capacity)!;

        Assert.NotEqual(new Term(value), fresh);
        Assert.Equal(Between(11, 29), unwritten.Bag.Intervals(fresh.Variables[0]));
    }
}