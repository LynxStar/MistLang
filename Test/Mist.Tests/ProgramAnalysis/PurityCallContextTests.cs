using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityCallContextTests
{
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void TransparentContextPropagationMakesAParameterlessPureMethodNondeterministic()
    {
        Refused(fragments.PureMethodCallsAContextReader(declared: false), ReadsMutable, "'Inner'");
    }

    [Fact]
    public void AContextTheScopeDeclares_IsOneOfItsInputs()
    {
        Assert.Empty(fragments.PureMethodCallsAContextReader(declared: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorContextClauseReadWithoutDeclaringIt(bool chained)
    {
        Refused(fragments.ConstructorContextClause(chained), ReadsMutable, "through the constructor of 'Seeded'");
    }

    [Fact]
    public void SlotImplementationContextClauseHiddenByAbstractDispatch()
    {
        Refused(fragments.SlotImplementationContextClauseHiddenByAbstractDispatch(), CallsImpure, "readonly");
    }
}