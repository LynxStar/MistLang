using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ChainCallTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AChainThatPassesNothingMakesNoCallToRead()
    {
        Assert.Null(ChainCalls.Of(Chaining([], [])));
        Assert.Null(ChainCalls.Of(new Constructor("Widget", f.Box, [], new MemberModifiers()) { DeclaringType = f.Box }));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AFreshArgumentLentToTheChainedConstructorIsLentByTheChainCall()
    {
        var fresh = f.New(1);
        var call = ChainCalls.Of(Chaining([Frozen()], [fresh]));

        Assert.NotNull(call);
        Assert.Same(fresh, Assert.Single(LentValues.Within(new FlowGraphs(), call)));
        Assert.Empty(HeldOperands.Of(new FlowGraphs(), call));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void AFreshArgumentTheChainedConstructorTakesIsHeldOnlyBeforeAnArgumentThatMayThrow(bool mayThrow)
    {
        var fresh = f.New(1);
        Expression later = mayThrow ? f.Call(f.Risky) : HandBuiltModel.Literal(f.Int32, 2);
        var call = ChainCalls.Of(Chaining([LifetimeFragments.Owned("t", f.Token), new Parameter("n", f.Int32)], [fresh, later]));

        Assert.NotNull(call);
        Assert.Equal(mayThrow ? [fresh] : [], HeldOperands.Of(new FlowGraphs(), call));
        Assert.Empty(LentValues.Within(new FlowGraphs(), call));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("lent", "lent t")]
    [InlineData("taken", "held operand")]
    [InlineData("taken with nothing after it", null)]
    public void WhatAChainCallEndsIsAnExitDropOfItsConstructor(string shape, string? name)
    {
        var fresh = f.New(1);
        var constructor = shape switch
        {
            "lent" => Chaining([Frozen()], [fresh]),
            "taken" => Chaining([LifetimeFragments.Owned("t", f.Token), new Parameter("n", f.Int32)], [fresh, f.Call(f.Risky)]),
            _ => Chaining([LifetimeFragments.Owned("t", f.Token)], [fresh]),
        };

        var exits = PurityJudge.ExitDrops(new FlowGraphs(), constructor.Body!, constructor).ToList();

        if(name is null)
        {
            Assert.Empty(exits);
            return;
        }

        var exit = Assert.Single(exits);
        Assert.Equal(name, exit.Name);
        Assert.Same(fresh.Node, exit.At);
    }

    private Parameter Frozen()
    {
        return new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen));
    }

    private Constructor Chaining(Parameter[] parameters, Expression[] arguments)
    {
        var chained = new Constructor("Widget", f.Box, [.. parameters], new MemberModifiers()) { DeclaringType = f.Box };
        var source = new Constructor("Widget", f.Box, [], new MemberModifiers())
        {
            DeclaringType = f.Box,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = chained,
            ChainParameterTypes = [.. parameters.Select(parameter => parameter.Type)],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.AddRange(arguments);
        return source;
    }
}