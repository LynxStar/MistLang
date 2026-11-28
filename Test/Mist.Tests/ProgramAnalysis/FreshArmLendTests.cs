using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A selection that is only lent -- to a frozen or borrowed parameter or operand, as a receiver, or as a property's
/// receiver -- holds each arm it makes itself for the caller to release once the lend ends; an arm that names a holder's
/// value stays with that holder.
/// </summary>
[Trait("Tier", "1")]
public sealed class FreshArmLendTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("a held value or a fresh one", 1)]
    [InlineData("a switch over a held value and a fresh one", 1)]
    [InlineData("two held values", 0)]
    [InlineData("a fresh value", 1)]
    public void ALentSelectionHoldsOnlyTheArmsItMakes(string shape, int held)
    {
        var (lent, fresh) = Lent(shape);

        var found = LentValues.Of(f.Call(f.Peek, lent)).Select(value => value.Value).ToList();

        Assert.Equal(held, found.Count);
        Assert.All(found, value => Assert.Same(fresh, value));
    }

    [Theory]
    [InlineData("a held value or a fresh one", 1)]
    [InlineData("two held values", 0)]
    public void AFieldReadOffASelectionHoldsOnlyTheArmItMakes(string shape, int held)
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        var (lent, fresh) = Lent(shape);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), lent, "Id", f.Int32, member: new FieldResult(id, f.Token, []));

        var found = LentValues.CarriersOf(read).ToList();

        Assert.Equal(held, found.Count);
        Assert.All(found, value => Assert.Same(fresh, value));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, "a held value or a fresh one", 1)]
    [InlineData(OwnershipKind.Frozen, "a fresh value", 1)]
    [InlineData(OwnershipKind.Owned, "a fresh value", 0)]
    [InlineData(OwnershipKind.Borrowed, "two held values", 0)]
    public void AnOperandLentToAUserOperatorIsHeldByTheCaller(OwnershipKind tier, string shape, int held)
    {
        var (lent, fresh) = Lent(shape);
        var plus = new Operator(OperatorKind.Plus, f.Int32, [Tiered("a", f.Token, tier), new Parameter("b", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Token };
        var applied = new BinaryExpression(HandBuiltModel.Node(), lent, BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1), f.Int32) { Operator = plus };

        var found = LentValues.Within(applied);

        Assert.Equal(held, found.Count);
        Assert.All(found, value => Assert.Same(fresh, value));
    }

    [Theory]
    [InlineData("a held value or a fresh one", "a call", 1)]
    [InlineData("a fresh value", "a property read", 1)]
    [InlineData("a held value or a fresh one", "a property read", 1)]
    [InlineData("two held values", "a property read", 0)]
    public void AReceiverHoldsOnlyTheArmItMakes(string shape, string use, int held)
    {
        var (lent, fresh) = Lent(shape);
        var id = new Property("Id", f.Int32, default) { DeclaringType = f.Token, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        Expression used = use == "a call" ? f.CallOn(lent, conditional: false)
            : new MemberAccessExpression(HandBuiltModel.Node(), lent, "Id", f.Int32, member: new PropertyResult(id, f.Token, []));

        var found = LentValues.Within(used);

        Assert.Equal(held == 0 ? null : lent, LentValues.Receiver(used));
        Assert.Equal(held, found.Count);
        Assert.All(found, value => Assert.Same(fresh, value));
    }

    [Fact]
    public void ADeclarationHoldsTheArmItLendsForItsWholeStatement()
    {
        var (lent, fresh) = Lent("a held value or a fresh one");
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), lent, "Id", f.Int32, member: new FieldResult(id, f.Token, []));

        Assert.Same(fresh, Assert.Single(LentValues.Once(Declare(f.Local("n", f.Int32), read))));
    }

    private (Expression Lent, Expression? Fresh) Lent(string shape)
    {
        var held = Ref(f.Local("t", f.Optional(f.Token)));
        return shape switch
        {
            "a fresh value" => f.New(5) is var made ? (made, made) : default,
            "a switch over a held value and a fresh one" => f.New(5) is var chosen ? (f.Selected("switch", held, chosen), chosen) : default,
            "two held values" => (new CoalesceExpression(HandBuiltModel.Node(), held, Ref(f.Local("u")), f.Token), null),
            _ => f.New(5) is var arm ? (new CoalesceExpression(HandBuiltModel.Node(), held, arm, f.Token), arm) : default,
        };
    }
}