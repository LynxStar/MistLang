using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
            first = c.Results(Unpromised);
        }

        using(FlowGraphs.Enter(c.U.F.Model.Model))
        {
            again = c.Results(Unpromised);
        }

        using(FlowGraphs.Enter(other.U.F.Model.Model))
        {
            another = other.Results(Unpromised);
        }

        Assert.Same(first, again);
        Assert.NotSame(first, another);
        Assert.NotSame(c.Results(Unpromised), c.Results(Unpromised));
    }

    [Fact]
    public void ALocalsTierAndAClonesAnswerAreTheBodyChecksOwnFoundFromABodyNestedInAnother()
    {
        var u = c.U;
        var keep = c.Static("Keep", [Lent("kept", "owned", u.F.Engine)]);
        var look = c.Static("Look", [Lent("seen", "frozen", u.F.Engine)]);
        var made = new LocalVariable("made", u.F.Engine);
        var moved = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(made));
        var lent = Lent("lent", "frozen", u.F.Engine);
        var viewed = new LocalVariable("viewed", u.F.Engine);
        var copied = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lent));
        var nested = HandBuiltModel.Block(
            new LocalDeclarationStatement(made, UsesFragments.New(u.F.Engine, null, [])),
            Run(UsesFragments.Call(keep, null, moved)),
            new LocalDeclarationStatement(viewed, UsesFragments.Ref(lent)),
            Run(UsesFragments.Call(look, null, UsesFragments.Ref(viewed))),
            Run(UsesFragments.Call(keep, null, copied)));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [lent], null, nested, isStatic: false, u.Top);
        var outer = c.Static("Outer", [], Run(lambda));

        var results = c.Results(Unpromised);

        Assert.Equal([outer, lambda], results.Under(outer.Body!).Select(body => body.Member));
        Assert.Equal(Holder.Owner, results.TierOf(made));
        Assert.Equal(Holder.Frozen, results.TierOf(viewed));
        Assert.Equal(false, results.RunsClone(moved));
        Assert.Equal(true, results.RunsClone(copied));
        Assert.Null(results.TierOf(new LocalVariable("unknown", u.F.Engine)));
        Assert.Null(results.RunsClone(new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(made))));
    }

    [Fact]
    public void EveryBodyIsFoundUnderTheSourceRootItWasEnteredBy()
    {
        var u = c.U;
        var helper = new Method("Helper", u.F.Int32, [], default) { Body = HandBuiltModel.Block() };
        var outer = c.Static("Outer", [], new LocalFunctionStatement(helper, []));
        var level = c.Getter("Level");
        var item = c.Indexed();
        var seed = c.Initialized("Seed", HandBuiltModel.Literal(u.F.Int32, 1L));
        var entry = c.Default(HandBuiltModel.Literal(u.F.Int32, 2L));

        var results = c.Results(Unpromised);

        Assert.Equal([outer, helper], results.Under(outer.Body!).Select(body => body.Member));
        Assert.Equal([level], results.Under(level.Getter!.Body!).Select(body => body.Member));
        Assert.Equal([item], results.Under(item.Getter!.Body!).Select(body => body.Member));
        Assert.Equal([seed], results.Under(seed.Initializer!).Select(body => body.Member));
        Assert.Equal([entry.Root], results.Under(entry.Root).Select(body => body.Member));
        Assert.Empty(results.Under(helper));
    }

    private static Promise Unpromised(object member)
    {
        return Promise.None;
    }
}