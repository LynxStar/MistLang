using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A user operator is a call: an operand it takes owned leaves the caller's lifetime there, as an argument a method takes
/// owned does.
/// </summary>
[Trait("Tier", "2")]
public sealed class OperatorLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(OwnershipKind.Owned, false, "None")]
    [InlineData(OwnershipKind.Owned, true, "None")]
    [InlineData(OwnershipKind.Borrowed, false, "AtExit")]
    [InlineData(OwnershipKind.Borrowed, true, "AtExit")]
    public void AnOperandAUserOperatorTakesOwnedLeavesTheCallersLifetime(OwnershipKind tier, bool unary, string expected)
    {
        var t = f.Local("t");
        Expression applied = unary
            ? new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Ref(t), f.Int32) { Operator = Declared(tier, unary) }
            : new BinaryExpression(HandBuiltModel.Node(), Ref(t), BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1), f.Int32) { Operator = Declared(tier, unary) };
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)), Declare(f.Local("x", f.Int32), applied)));

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), plan.ReleaseOf(t));
    }

    private Operator Declared(OwnershipKind tier, bool unary)
    {
        List<Parameter> parameters = unary ? [Tiered("a", f.Token, tier)] : [Tiered("a", f.Token, tier), new Parameter("b", f.Int32)];
        return new Operator(unary ? OperatorKind.Minus : OperatorKind.Plus, f.Int32, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Token };
    }
}