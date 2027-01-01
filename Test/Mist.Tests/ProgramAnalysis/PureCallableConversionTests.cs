using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PureCallableConversionTests
{
    private const string NoImplicitConversion = "MIST0157";
    private const string PureFunctionRequired = "MIST0142";
    private const string Writes = "MIST0137";

    private readonly PurityFragments fragments = new();
    private readonly PuritySoundnessFragments soundness = new();

    [Fact]
    public void ANonPureFuncValueConvertsToAPureFuncContextBindingUnchecked()
    {
        Refused(fragments.PlainFunctionMadeAmbientUnderAPureFunctionKey(), NoImplicitConversion, "pure func<");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFunctionReferenceRetainsAFrozenReceiverRequirementOnAnOwnedType(bool owned)
    {
        var diagnostics = new PurityFragments().FrozenReceiverFunctionReference(owned);

        if(owned)
        {
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal(PureFunctionRequired, diagnostic.Number.Value);
            Assert.Contains("pure only while its receiver is frozen", diagnostic.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Fact]
    public void FrozenParameterErasedByPureFunctionTypeConversion()
    {
        Refused(fragments.TieredParameterErasedByPureFunctionTypeConversion(OwnershipKind.Frozen), PureFunctionRequired, "lent frozen");
    }

    [Fact]
    public void OwnedParameterErasedByPureFunctionTypeConversion()
    {
        Refused(fragments.TieredParameterErasedByPureFunctionTypeConversion(OwnershipKind.Owned), PureFunctionRequired, "moved in");
    }

    [Fact]
    public void PureMethodGroupWithAContextClauseConvertsToAPureFunctionType()
    {
        Refused(fragments.MethodGroupWithAContextClause(), PureFunctionRequired, "the ambient");
    }

    [Fact]
    public void StaticPropertyInitializerLambdaConvertingToAPureFunctionType()
    {
        var finding = Assert.Single(soundness.StaticPropertyInitializerLambda(soundness.WritingLambda));

        Assert.Equal(Writes, finding.Number.Value);
        Assert.Contains("lambda", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InstanceFieldInitializerLambdaConvertingToAPureFunctionType()
    {
        var finding = Assert.Single(soundness.InstanceFieldInitializerLambda(soundness.WritingLambda));

        Assert.Equal(Writes, finding.Number.Value);
        Assert.Contains("lambda", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StaticFieldInitializerPureLambda()
    {
        Assert.Empty(soundness.StaticFieldInitializerLambda(soundness.QuietLambda));
    }

    [Fact]
    public void InstanceFieldInitializerPureLambda()
    {
        Assert.Empty(soundness.InstanceFieldInitializerLambda(soundness.QuietLambda));
    }

    [Fact]
    public void SettablePropertyInitializerPureLambda()
    {
        Assert.Empty(soundness.SettablePropertyInitializerLambda(soundness.QuietLambda));
    }

    [Fact]
    public void ALambdaPassedThroughAParamsParameter_IsJudgedAgainstTheElementType()
    {
        var finding = Assert.Single(soundness.LambdasPassedThroughAParamsParameter(soundness.WritingLambda));

        Assert.Equal(Writes, finding.Number.Value);
        Assert.Contains("lambda", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PureLambdasPassedThroughAParamsParameter_AreAdmitted()
    {
        Assert.Empty(soundness.LambdasPassedThroughAParamsParameter(soundness.QuietLambda));
    }
}