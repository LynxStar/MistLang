using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A selection that is only lent holds each arm it makes itself for the caller to release once the lend ends; an arm that
/// names a holder's value stays with that holder.
/// </summary>
[Trait("Tier", "1")]
public sealed class FreshArmLendTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("a held value or a fresh one", 1)]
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

    private (Expression Lent, Expression? Fresh) Lent(string shape)
    {
        var held = Ref(f.Local("t", f.Optional(f.Token)));
        return shape switch
        {
            "a fresh value" => f.New(5) is var made ? (made, made) : default,
            "two held values" => (new CoalesceExpression(HandBuiltModel.Node(), held, Ref(f.Local("u")), f.Token), null),
            _ => f.New(5) is var arm ? (new CoalesceExpression(HandBuiltModel.Node(), held, arm, f.Token), arm) : default,
        };
    }
}