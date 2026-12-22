using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

// Tier 2: the uses a call makes of a spread tuple's elements (variadics Requirement 8.2), over a hand-built call. The
// elements share one kept source, so each must still stand at its own place in the tuple (ownership-v3 Requirement 21.3).
[Trait("Tier", "2")]
public sealed class UsesTableSpreadArgumentTests
{
    private readonly UsesFragments u = new();
    private readonly TupleType pair;

    public UsesTableSpreadArgumentTests()
    {
        pair = new TupleType([u.F.Engine, u.F.Engine]);
    }

    [Theory]
    [InlineData("borrowed", "Borrow")]
    [InlineData("owned", "Move")]
    public void EveryElementOfAKeptSpreadIsUsedAtItsOwnPlace(string tier, string action)
    {
        var held = u.Local("held", pair, Holder.Frozen);

        var call = Spread(UsesFragments.Ref(held), tier);

        Assert.Equal([$"held.0:{action}", $"held.1:{action}"], UsesFragments.Uses(u.At(call)));
        Assert.Equal(call.Arguments, u.Walk(call).Select(refused => refused.Use.At));
    }

    [Fact]
    public void EveryElementOfAFrozenHolderMayBeFrozen()
    {
        var held = u.Local("held", pair, Holder.Frozen);

        Assert.Empty(u.Walk(Spread(UsesFragments.Ref(held), "frozen")));
    }

    private InvocationExpression Spread(Expression tuple, string tier)
    {
        var source = new SpreadSourceExpression(HandBuiltModel.Node(), tuple);
        var take = u.Static("Take", u.F.Int32, UsesFragments.Taking(tier, u.F.Engine), UsesFragments.Taking(tier, u.F.Engine));

        return UsesFragments.Call(take, null, Element(source, 0), Element(new SpreadSourceReadExpression(HandBuiltModel.Node(), source), 1));
    }

    private MemberAccessExpression Element(Expression receiver, int index)
    {
        var field = pair.PositionalFields[index];
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, pair, []));
    }
}