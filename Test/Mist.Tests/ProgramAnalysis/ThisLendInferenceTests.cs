using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ThisLendInferenceTests
{
    private readonly SignatureFragments s = new();

    [Theory]
    [InlineData("borrowed", ThisTier.Borrowed)]
    [InlineData("frozen", ThisTier.Frozen)]
    [InlineData("readonly ref", ThisTier.ReadonlyRef)]
    public void LendingThisToAParameterNeedsThatParametersTier(string lent, ThisTier expected)
    {
        var type = s.U.Gauge;
        var method = Lending(type, UsesFragments.Taking(lent, type));

        Assert.Equal(expected, s.Solve().Signatures.Of(method).Level);
    }

    [Fact]
    public void AnOrdinaryStructHasNoReceiverLevelWhenPassedByValue()
    {
        var type = s.Typed(HandBuiltModel.Struct("Vec"));
        var method = Lending(type, new Parameter("x", type));

        Assert.Equal(ThisTier.None, s.Solve().Signatures.Of(method).Level);
    }

    private Method Lending(ConcreteType type, Parameter parameter)
    {
        var take = s.Static("Take", HandBuiltModel.Block(), parameter);
        var call = SignatureFragments.Calls(take, null, new ThisExpression(HandBuiltModel.Node(), type));

        return s.Method(type, "Lend", s.U.F.Void, HandBuiltModel.Block(call));
    }
}