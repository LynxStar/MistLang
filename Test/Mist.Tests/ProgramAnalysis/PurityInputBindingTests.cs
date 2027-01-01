using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityInputBindingTests
{
    [Fact]
    public void EnumVariantInAPatternCarriesTheVariantItNames()
    {
        var bound = Assert.IsType<MemberAccessExpression>(PurityFragments.BoundVariantPattern());

        _ = Assert.IsType<EnumMemberResult>(bound.Member);
    }

    [Fact]
    public void UserImplicitConversionToBoolInAConditionIsRecorded()
    {
        var condition = Assert.IsType<ImplicitConversionExpression>(PurityFragments.BoundCondition());

        Assert.NotNull(condition.Operator);
    }

    [Fact]
    public void UserImplicitConversionToIntInAnArrayCreationSizeIsRecorded()
    {
        var size = Assert.IsType<ImplicitConversionExpression>(PurityFragments.BoundArraySize());

        Assert.NotNull(size.Operator);
    }

    [Fact]
    public void ConstrainedTypeParameterExposesItsIndexers()
    {
        _ = Assert.Single(new PurityFragments().IndexersOfAConstrainedTypeParameter());
    }
}