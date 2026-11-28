using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v2 Requirement 6.6 over hand-built bodies: a loop's condition and a <c>for</c> iterator run on every iteration, so a
/// move there of a value declared outside the loop is refused as a move in its body is, unless the iteration refills it.
/// </summary>
[Trait("Tier", "2")]
public sealed class LoopConditionMoveTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("a while condition")]
    [InlineData("a for condition")]
    [InlineData("a for iterator")]
    public void AMoveOfAnOuterValueThatEveryIterationRepeatsIsRefusedOnce(string where)
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var move = f.Call(f.Take, Ref(x));
        Statement loop = where switch
        {
            "a while condition" => new WhileStatement(f.Both(move, f.Condition()), HandBuiltModel.Block()),
            "a for condition" => new ForStatement(null, f.Both(f.Condition(), move), null, HandBuiltModel.Block()),
            _ => new ForStatement(null, f.Condition(), move, HandBuiltModel.Block()),
        };

        var refused = Assert.Single(f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), loop)));

        Assert.Equal("MIST0228", refused.Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOuterValueMovedThroughASelectionInTheBodyIsRefusedOnceAsAPlainMoveIs(bool selected)
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        Expression moved = selected
            ? new SwitchExpression(HandBuiltModel.Node(), f.Condition(),
                [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Boolean, null), null, Ref(x)),
                    new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Boolean, null), null, f.New(2))], f.Token)
            : Ref(x);

        var refused = Assert.Single(f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), f.While(HandBuiltModel.Block(Run(f.Call(f.Take, moved)))))));

        Assert.Equal("MIST0228", refused.Number.Value);
    }

    [Theory]
    [InlineData("a while condition")]
    [InlineData("a for body whose iterator refills")]
    public void AMoveTheIterationRefillsIsAdmitted(string where)
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var refill = HandBuiltModel.Block(Run(Assign(x, f.New(2))));
        Statement loop = where == "a while condition"
            ? new WhileStatement(f.Both(f.Call(f.Take, Ref(x)), f.Condition()), refill)
            : new ForStatement(null, f.Condition(), Assign(x, f.Call(f.Make)), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(x)))));

        Assert.Empty(f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), loop)));
    }

    [Fact]
    public void AValueMadeAndMovedInTheConditionIsAdmitted()
    {
        var loop = new WhileStatement(f.Both(f.Call(f.Take, f.New(1)), f.Condition()), HandBuiltModel.Block());

        Assert.Empty(f.AnalyzeMoves(HandBuiltModel.Block(loop)));
    }

    [Fact]
    public void AConditionThatNeverRepeatsMayMove()
    {
        var x = f.Local("x", f.Token, OwnershipKind.Owned);
        var loop = new WhileStatement(f.Both(f.Call(f.Take, Ref(x)), f.Condition()), HandBuiltModel.Block(new BreakStatement()));

        Assert.Empty(f.AnalyzeMoves(HandBuiltModel.Block(Declare(x, f.New(1)), loop)));
    }
}