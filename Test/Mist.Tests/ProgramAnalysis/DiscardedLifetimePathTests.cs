using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DiscardedLifetimePathTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("field-replace")]
    [InlineData("local-replace")]
    [InlineData("call")]
    [InlineData("new")]
    public void ABodyWithNoOwnersStillEndsItsDiscardedResult(string shape)
    {
        var slot = new Field("slot", f.Token, OwnershipKind.Owned, default) { DeclaringType = f.Sink };
        Expression discarded = shape switch
        {
            "field-replace" => new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), f.New(1), f.Token),
            "local-replace" => new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token),
            "call" => f.Call(f.Make),
            _ => f.New(3),
        };

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(discarded)));

        Assert.True(plan.EndsAtStatement(discarded));
    }

    [Fact]
    public void AVoidLambdasDiscardedResultEndsInsideTheLambda()
    {
        var slot = new Field("slot", f.Token, OwnershipKind.Owned, default) { DeclaringType = f.Sink };
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), f.New(1), f.Token);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], replace, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Void));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(f.Local("reset", lambda.Type), lambda)));

        Assert.True(plan.EndsAtStatement(replace));
    }

    [Fact]
    public void ASwitchRunAsAStatementEndsEachArmsResult()
    {
        var first = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token);
        var second = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(2), f.Token);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(f.Selected("switch", first, second))));

        Assert.True(plan.EndsAtStatement(first));
        Assert.True(plan.EndsAtStatement(second));
    }
}