using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis.Facts;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FactPayloadTagEqualityTests
{
    private readonly FactModel model = new();
    private readonly object member = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingProvenanceChangesEquivalence(bool expressionResult)
    {
        var payload = model.Value("payload");
        var owner = model.Value("result");
        var tracked = State(payload, new MemberHolder(owner, member), expressionResult);
        var untracked = tracked with { Details = tracked.Details.Remove(payload) };

        Assert.False(Lattice().Same(tracked, untracked));
        Assert.False(Lattice().Same(untracked, tracked));
    }

    [Fact]
    public void DifferentTagMembersChangeEquivalence()
    {
        var payload = model.Value("payload");
        var owner = model.Value("result");
        var left = State(payload, new MemberHolder(owner, member));
        var right = State(payload, new MemberHolder(owner, new object()));

        Assert.False(Lattice().Same(left, right));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CorrespondingReceiversHaveEquivalentProvenance(bool boundReceiver)
    {
        var mine = model.Value("result");
        var theirs = model.Value("result");
        var left = State(model.Value("payload"), new MemberHolder(mine, member));
        var right = State(model.Value("payload"), new MemberHolder(theirs, member));
        if(boundReceiver)
        {
            left = left with { Bindings = left.Bindings.Set("result", mine) };
            right = right with { Bindings = right.Bindings.Set("result", theirs) };
        }

        Assert.True(Lattice().Same(left, right));
        Assert.True(Lattice().Same(right, left));
    }

    [Fact]
    public void ProvenanceMustRespectTheExistingReceiverCorrespondence()
    {
        var mine = model.Value("result");
        var theirs = model.Value("result");
        var unrelated = model.Value("other");
        var left = State(model.Value("payload"), new MemberHolder(mine, member));
        var right = State(model.Value("payload"), new MemberHolder(unrelated, member));
        left = left with { Bindings = left.Bindings.Set("result", mine) };
        right = right with { Bindings = right.Bindings.Set("result", theirs) };

        Assert.False(Lattice().Same(left, right));
        Assert.False(Lattice().Same(right, left));
    }

    [Fact]
    public void ReceiverCorrespondencePreservesSharedProvenance()
    {
        var mine = model.Value("result");
        var theirs = model.Value("result");
        var unrelated = model.Value("other");
        var left = State(model.Value("payload"), new MemberHolder(mine, member));
        var right = State(model.Value("payload"), new MemberHolder(theirs, member));
        var firstCopy = model.Value("copy");
        var secondCopy = model.Value("copy");
        left = left with { Bindings = left.Bindings.Set("copy", firstCopy), Details = left.Details.SetItem(firstCopy, Knowledge.Unknown with { PayloadTag = new MemberHolder(mine, member) }) };
        right = right with { Bindings = right.Bindings.Set("copy", secondCopy), Details = right.Details.SetItem(secondCopy, Knowledge.Unknown with { PayloadTag = new MemberHolder(unrelated, member) }) };

        Assert.False(Lattice().Same(left, right));
    }

    private static FactState State(Value payload, MemberHolder tag, bool expressionResult = false)
    {
        var state = FactState.Empty with { Details = FactState.Empty.Details.SetItem(payload, Knowledge.Unknown with { PayloadTag = tag }) };
        return expressionResult
            ? state with { Results = state.Results.SetItem(HandBuiltModel.Literal(payload.Type, 0L), new Term(payload)) }
            : state with { Bindings = state.Bindings.Set("payload", payload) };
    }

    private static FactFlow Lattice()
    {
        return new FactFlow(new FlowGraphs(), BodyHolders.None, new LiftedReturns(new FlowGraphs()));
    }
}