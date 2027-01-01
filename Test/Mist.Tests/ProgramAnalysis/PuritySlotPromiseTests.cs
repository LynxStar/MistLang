using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PuritySlotPromiseTests
{
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";
    private const string ReadonlyContractNotMet = "MIST0187";
    private const string CallsMutable = "MIST0257";
    private const string ContractNotMet = "MIST0144";

    private readonly PurityFragments fragments = new();
    private readonly PuritySoundnessFragments soundness = new();

    [Fact]
    public void PureGetOnASettableAutoPropertyIsTrustedWithoutBeingJudged()
    {
        Refused(fragments.PureGetOnASettableAutoProperty(), ReadsMutable, "storage of 'V'");
    }

    [Fact]
    public void AbstractSlotAttributedToTheFirstOverloadATypeParameterAgreesWith()
    {
        Refused(fragments.AbstractSlotAttributedToTheFirstOverloadATypeParameterAgreesWith(), CallsImpure, "'Get'");
    }

    [Fact]
    public void AbstractSlotAttributedToAnotherConformancesWithMapping()
    {
        Refused(fragments.AbstractSlotAttributedToAnotherConformancesWithMapping(), CallsImpure, "'Get'");
    }

    [Fact]
    public void AbstractIndexerUsesTheClosedBaseImplementation()
    {
        Refused(fragments.AbstractIndexerImplementedInAGenericBaseClass(), CallsImpure, "'this[]'");
    }

    [Fact]
    public void AbstractMethodImplementedInAGenericBaseClassIsReadThroughItsClosedBase()
    {
        Refused(fragments.AbstractMethodImplementedInAGenericBaseClass(), CallsImpure, "'Get'");
    }

    [Fact]
    public void AbstractDefaultMethodsDeclaredPromiseJoinsTheDefaultsInferenceAndSkipsTheImplementationsMeet()
    {
        Refused(fragments.AbstractDefaultMethodsDeclaredPromise(), CallsImpure, "it is local");
    }

    [Fact]
    public void ReplacingADefaultMethodMustKeepItsReadonlyPromise()
    {
        Refused(fragments.ReadonlyDefaultMethodsReplacingMember(), ReadonlyContractNotMet, "'Bump'");
    }

    [Fact]
    public void AnAbstractAutoGetter_KeepsOnlyWhatEveryImplementationKeeps()
    {
        var finding = Assert.Single(soundness.ReadonlyMethodReadsAnAbstractAutoGetterAnsweredByAnImpureImplementation());

        Assert.Equal(CallsMutable, finding.Number.Value);
        Assert.Contains("Area", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbstractAutoSetter_KeepsOnlyWhatEveryImplementationKeeps()
    {
        var finding = Assert.Single(soundness.PureMethodSetsAnAbstractAutoSetterAnsweredByAnImpureImplementation());

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("'Fill'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbstractAutoGetter_EveryImplementationOfWhichIsPure_StaysPure()
    {
        Assert.Empty(soundness.PureMethodReadsAnAbstractAutoGetterAnsweredByPureImplementations());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractDefaultBody_KeptByEveryConformer_StaysPure(bool replaced)
    {
        Assert.Empty(soundness.PureMethodCallsAnAbstractDefaultBody(replaced));
    }

    [Fact]
    public void AnAbstractIndexersPromise_BindsEveryImplementation()
    {
        var finding = Assert.Single(soundness.AbstractLocalIndexerImplemented(HandBuiltModel.Block(PuritySoundnessFragments.Set(PuritySoundnessFragments.StaticRead(soundness.Ticks), soundness.Lit(1)))));

        Assert.Equal(ContractNotMet, finding.Number.Value);
        Assert.Contains("Grid", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AbstractPureIndexerImplementedPurely()
    {
        Assert.Empty(soundness.AbstractPureIndexerImplementedPurely());
    }

    [Fact]
    public void AbstractLocalIndexerImplementedLocally()
    {
        Assert.Empty(soundness.AbstractLocalIndexerImplemented(null));
    }
}