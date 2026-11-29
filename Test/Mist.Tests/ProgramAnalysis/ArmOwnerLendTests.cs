using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An arm of a lent selection that yields its own owning pattern variable hands the value to its statement, which releases
/// it after the lend; the variable's release at the arm's end finds it handed. Yielded into an owning position it moves,
/// and a variable an enclosing pattern bound stays its own.
/// </summary>
[Trait("Tier", "2")]
public sealed class ArmOwnerLendTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("a frozen parameter", true)]
    [InlineData("a call's receiver", true)]
    [InlineData("an owned parameter", false)]
    public void AnArmsOwnerLentOutOfTheArmIsHeldByItsStatement(string position, bool held)
    {
        var v = f.Local("v");
        var yielded = Ref(v);
        var choice = Choice(f.Call(f.Making("Maybe", f.Optional(f.Token))), v, yielded);
        var statement = position switch
        {
            "a frozen parameter" => Run(f.Call(f.Peek, choice)),
            "a call's receiver" => Run(f.CallOn(choice, conditional: false, f.New(9))),
            _ => Run(f.Call(f.Take, choice)),
        };
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(statement));

        Assert.True(plan.Taken.ContainsKey(v));
        Assert.Equal(held, LentValues.Once(statement, plan.Ownership, plan.Taken.ContainsKey).Contains(yielded));
        Assert.Equal(held ? LifetimeRelease.None : LifetimeRelease.Guarded, plan.ReleaseOf(v));
    }

    [Theory]
    [InlineData("the arm's result")]
    [InlineData("a nested switch in the arm")]
    [InlineData("a ?? in the arm")]
    [InlineData("a ?? over the switch")]
    public void AnArmsOwnerYieldedThroughASelectionIsHeldByItsStatement(string shape)
    {
        var v = f.Local("v");
        var yielded = Ref(v);
        var result = shape switch
        {
            "a nested switch in the arm" => new SwitchExpression(HandBuiltModel.Node(), f.Condition(),
                [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Boolean, null), null, yielded)], f.Token),
            "a ?? in the arm" => new CoalesceExpression(HandBuiltModel.Node(), yielded, f.New(8), f.Token),
            _ => (Expression)yielded,
        };
        Expression lent = Choice(f.Call(f.Making("Maybe", f.Optional(f.Token))), v, result);
        if(shape == "a ?? over the switch")
        {
            lent = new CoalesceExpression(HandBuiltModel.Node(), lent, f.New(7), f.Token);
        }

        var statement = Run(f.Call(f.Peek, lent));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(statement));

        Assert.Contains(yielded, LentValues.Once(statement, plan.Ownership, plan.Taken.ContainsKey));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(v));
    }

    [Fact]
    public void AnOwnerAnEnclosingPatternBoundIsNotHeldByTheLend()
    {
        var w = f.Local("w");
        var outer = Ref(w);
        var lend = Run(f.Call(f.Peek, new SwitchExpression(HandBuiltModel.Node(), f.Condition(),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Boolean, null), null, outer)], f.Token)));
        var test = f.Lending(f.Call(f.Making("Maybe", f.Optional(f.Token))), w);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(When(test, HandBuiltModel.Block(lend))));

        Assert.DoesNotContain(outer, LentValues.Once(lend, plan.Ownership, plan.Taken.ContainsKey));
        Assert.Empty(plan.MarksAfter(outer));
    }

    private SwitchExpression Choice(Expression scrutinee, LocalVariable bound, Expression yielded)
    {
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee,
        [
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, bound, f.Token), null, yielded),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), scrutinee.Type, null), null, f.New(0)),
        ], f.Token);
    }
}