using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LifetimeExitTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AThrowDuringALaterInputKeepsTheFirstOwnerButAThrowInTheCalleeDoesNot()
    {
        var item = f.Local("item");
        var later = f.Call(f.Risky);
        var send = f.Call(f.Pair, Ref(item), later);
        var body = Block(Declare(item, f.New(1)), Run(send));
        var exits = new LifetimeExits();

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, exits: exits);

        Assert.True(plan.CanFail(new FlowGraphs(), later));
        Assert.False(plan.CanFail(new FlowGraphs(), send.Arguments[0]));
        Assert.Equal(Holding.Owned, exits.Failure(later)![item]);
        Assert.Equal(Holding.Unowned, exits.Failure(send)![item]);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(item));
        Assert.Equal(LocalLifetimes.Plan(new FlowGraphs(), body).ReleaseOf(item), plan.ReleaseOf(item));
    }

    [Fact]
    public void BothPossibleOwnersSurviveAFailureBeforeTheSelectedArgumentIsHandedOn()
    {
        var first = f.Local("optional", f.Optional(f.Token));
        var second = f.Local("fallback");
        var choice = new CoalesceExpression(Node(), Ref(first), Ref(second), f.Token);
        var later = f.Call(f.Risky);
        var send = f.Call(f.Pair, choice, later);
        var exits = new LifetimeExits();

        _ = LocalLifetimes.Plan(new FlowGraphs(), Block(Declare(first, f.New(1)), Declare(second, f.New(2)), Run(send)), exits: exits);

        foreach(var owner in new[] { first, second })
        {
            Assert.Equal(Holding.Owned, exits.Failure(later)![owner]);
            Assert.Equal(Holding.Owned | Holding.Unowned, exits.Failure(send)![owner]);
        }
    }

    [Fact]
    public void ReturnTransfersOnlyTheReturnedValueAndBreakKeepsTheEnclosingOne()
    {
        var first = f.Local("first");
        var second = f.Local("second");
        var leave = Return(Ref(first));
        var stop = new BreakStatement();
        var body = Block(Declare(first, f.New(1)), f.While(Block(Declare(second, f.New(2)), f.If(Block(leave)), stop)));
        var exits = new LifetimeExits();

        _ = LocalLifetimes.Plan(new FlowGraphs(), body, exits: exits);

        Assert.Equal(Holding.Unowned, exits.Leaving(leave)![first]);
        Assert.Equal(Holding.Owned, exits.Leaving(leave)![second]);
        Assert.Equal(Holding.Owned, exits.Leaving(stop)![first]);
        Assert.Equal(Holding.Owned, exits.Leaving(stop)![second]);
        Assert.False(exits.Leaving(body)!.ContainsKey(second));
    }

    [Fact]
    public void AnAbsentReceiverCanFailBeforeTheCalleeTakesTheArgument()
    {
        var owner = f.Local("item");
        var argument = Ref(owner);
        var call = f.CallOn(Ref(f.Local("box", f.Box)), false, argument);
        var body = Block(Declare(owner, f.New(1)), Run(call));
        var exits = new LifetimeExits();

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, exits: exits);

        Assert.Same(call, Assert.Single(plan.MarksAfter(argument)).Gate);
        Assert.Equal(Holding.Owned | Holding.Unowned, exits.Failure(call)![owner]);
    }

    [Fact]
    public void AFailedCallDoesNotAcquireItsResult()
    {
        var made = f.Call(f.Make);
        var later = f.Call(f.Risky);
        var body = Block(Run(f.Call(f.Pair, made, later)));
        var exits = new LifetimeExits();

        _ = LocalLifetimes.Plan(new FlowGraphs(), body, exits: exits);

        Assert.False(exits.Failure(made)!.ContainsKey(made));
        Assert.Equal(Holding.Owned, exits.Failure(later)![made]);
    }
}