using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 9.1 at each kind of use that takes a value owned: the move out of a field is the one
/// complaint, whatever other ownership rule also walks the body.
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotMoveSiteTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("an owned binding", "move out of")]
    [InlineData("an owned parameter", "pass on")]
    [InlineData("a consuming receiver", "consume")]
    [InlineData("an explicit drop", "consume")]
    [InlineData("an owned field", "move out of")]
    [InlineData("a replace", "move out of")]
    [InlineData("an owned tuple", "put in a tuple")]
    public void AnOwnedValueTakenOutOfAFieldIsOneMoveOutOfIt(string use, string action)
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var burn = f.Method(f.Engine, "Burn", ThisTier.Owned);
        var drop = f.Method(f.Engine, "Drop", null);
        var pair = Tuple(f.Engine, f.Int32);
        var field = Access(This(f.Rig), f.First, 37);
        Statement statement = use switch
        {
            "an owned binding" => Declare(Local("x", f.Engine, OwnershipKind.Owned), field),
            "an owned parameter" => Run(Call(take, field)),
            "a consuming receiver" => Run(CallOn(field, burn)),
            "an explicit drop" => Run(CallOn(field, drop)),
            "an owned field" => Run(Assign(Access(This(f.Rig), f.Second), field)),
            "a replace" => Run(new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.Second), field, f.Engine)),
            _ => Declare(Local("t", pair, OwnershipKind.Owned), Literal(pair, field, HandBuiltModel.Literal(f.Int32, 1L))),
        };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statement);

        var refused = Assert.Single(Ownership(member));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith($"Cannot {action} 'this.First'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnedValueReturnedOutOfAFieldIsOneMoveOutOfIt()
    {
        var give = new Method("Give", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Rig,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = DeclarationFragments.Returning(Access(This(f.Rig), f.First, 37)),
        };
        f.Rig.MethodsList.Add(give);

        var refused = Assert.Single(Ownership(give));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.StartsWith("Cannot return 'this.First'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALinearTypesOwnDropConsumesTheFieldsItDeclares()
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var drop = f.Body(f.Rig, "Drop", null, Run(Call(take, Access(This(f.Rig), f.First))));

        Assert.Empty(Ownership(drop));
    }

    [Fact]
    public void ALocalFunctionInTheOwnDropIsNoPartOfIt()
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var inner = new Method("Inner", f.Void, [], default) { Body = HandBuiltModel.Block(Run(Call(take, Access(This(f.Rig), f.First, 37)))) };
        var drop = f.Body(f.Rig, "Drop", null, new LocalFunctionStatement(inner, []));

        Assert.Contains(Ownership(drop), found => found.Number.Value == "MIST0584");
    }

    [Theory]
    [InlineData("a lend")]
    [InlineData("a take")]
    [InlineData("a swap")]
    [InlineData("an explicit clone")]
    public void WhatLeavesTheFieldFilledIsNoMoveOutOfIt(string use)
    {
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var clone = new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine };
        f.Engine.MethodsList.Add(clone);
        var optional = new UnionType([f.Engine, f.Void]);
        var slot = Hold(f.Rig, "Spare", optional);
        Statement statement = use switch
        {
            "a lend" => Run(Call(look, Access(This(f.Rig), f.First))),
            "a take" => Declare(Local("x", optional, OwnershipKind.Owned),
                new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), slot), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true)),
            "a swap" => Run(new SwapExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.First), Access(This(f.Rig), f.Second), f.Void)),
            _ => Run(Call(take, CallOn(Access(This(f.Rig), f.First), clone))),
        };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statement);

        Assert.DoesNotContain(Ownership(member), found => found.Number.Value is "MIST0584" or "MIST0264");
    }

    private IReadOnlyList<Diagnostic> Ownership(Method member)
    {
        IProgramAnalyzer[] analyzers = [new ExchangeAnalyzer(), new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new TierAnalyzer(), new HandOutAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, f.Types, f.Rig, member))];
    }
}