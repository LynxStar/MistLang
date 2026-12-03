using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CheckFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class OwnershipResultsTests
{
    private readonly CheckFragments c = new();

    [Fact]
    public void ACompileChecksItsProgramOnceAndOutsideACompileNoCheckIsKept()
    {
        _ = c.On("Tune");
        var other = new CheckFragments();
        OwnershipResults first;
        OwnershipResults again;
        OwnershipResults another;

        using(FlowGraphs.Enter(c.U.F.Model.Model))
        {
            first = c.Results();
        }

        using(FlowGraphs.Enter(c.U.F.Model.Model))
        {
            again = c.Results();
        }

        using(FlowGraphs.Enter(other.U.F.Model.Model))
        {
            another = other.Results();
        }

        Assert.Same(first, again);
        Assert.NotSame(first, another);
        Assert.NotSame(c.Results(), c.Results());
    }

    [Fact]
    public void ALocalsTierAndAClonesAnswerAreFoundFromABodyNestedInAnother()
    {
        var u = c.U;
        var keep = c.Static("Keep", [Lent("kept", "owned", u.F.Engine)]);
        var made = new LocalVariable("made", u.F.Engine);
        var copied = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(made));
        var nested = HandBuiltModel.Block(new LocalDeclarationStatement(made, UsesFragments.New(u.F.Engine, null, [])), Run(UsesFragments.Call(keep, null, copied)));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, nested, isStatic: false, u.Top);
        var outer = c.Static("Outer", [], Run(lambda));

        var results = c.Results();

        Assert.Equal([outer, lambda], results.Under(outer.Body!).Select(body => body.Member));
        Assert.Equal(Holder.Owner, results.TierOf(made));
        Assert.Equal(false, results.RunsClone(copied));
        Assert.Null(results.TierOf(new LocalVariable("unknown", u.F.Engine)));
        Assert.Null(results.RunsClone(new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(made))));
    }
}