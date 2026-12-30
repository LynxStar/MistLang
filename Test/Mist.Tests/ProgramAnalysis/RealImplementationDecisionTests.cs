using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;

namespace Mist.Tests.ProgramAnalysis;

public sealed class RealImplementationDecisionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Double", "closed unit", "closed unit")]
    [InlineData("Double", "closed unit", "nonnegative")]
    [InlineData("Double", "positive", "nonnegative")]
    [InlineData("Double", "positive", "")]
    [InlineData("Double", "", "")]
    [InlineData("Double", "complement of positive", "complement of positive")]
    [InlineData("Single", "closed unit", "closed unit")]
    [InlineData("Single", "closed unit", "nonnegative")]
    [InlineData("Single", "positive", "")]
    [InlineData("Single", "at most double tenth", "at most float tenth")]
    [InlineData("Decimal", "closed unit", "closed unit")]
    [InlineData("Decimal", "open unit", "closed unit")]
    [InlineData("Decimal", "positive", "")]
    public void ASameLooserOrUnconstrainedRealImplementation_IsAdmitted(string type, string promised, string demanded)
    {
        Assert.Null(Finding(type, promised, demanded));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Double", "nonnegative", "positive")]
    [InlineData("Double", "closed unit", "half-open unit")]
    [InlineData("Double", "", "nonnegative")]
    [InlineData("Double", "complement of nonpositive", "positive")]
    [InlineData("Single", "nonnegative", "positive")]
    [InlineData("Single", "complement of positive", "nonpositive")]
    [InlineData("Single", "", "closed unit")]
    [InlineData("Decimal", "nonnegative", "positive")]
    [InlineData("Decimal", "closed unit", "half-open unit")]
    [InlineData("Decimal", "", "nonnegative")]
    public void AStricterRealImplementation_IsRefused(string type, string promised, string demanded)
    {
        Assert.Equal("MIST0283", Finding(type, promised, demanded)?.Number.Value);
    }

    private static MistDiagnostic? Finding(string domain, string promised, string demanded)
    {
        var contract = new NumericContract(domain);
        return RefinementContracts.ParameterFinding(contract.TypeFor(promised), contract.TypeFor(demanded));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Double", "nonpositive", "complement of positive", null)]
    [InlineData("Double", "complement of positive", "nonpositive", "MIST0283")]
    [InlineData("Single", "at most float tenth", "at most double tenth", "MIST0283")]
    [InlineData("Decimal", "complement of positive", "nonpositive", null)]
    public void NegationAndLiteralPrecisionAffectRealParameterContracts(string type, string promised, string demanded, string? expected)
    {
        Assert.Equal(expected, Finding(type, promised, demanded)?.Number.Value);
    }
}