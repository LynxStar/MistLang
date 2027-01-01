using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PureCaptureTests
{
    private const string CallsImpure = "MIST0139";
    private const string ReadsMutable = "MIST0138";
    private const string Writes = "MIST0137";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void ReadonlyStructLocalCapturedByAPureLambdaMutatedThroughALocalMethod()
    {
        Refused(fragments.ReadonlyStructLocalCapturedByAPureLambda(mutates: true), CallsImpure, "'Bump'");
    }

    [Fact]
    public void ReadonlyStructLocalCapturedByAPureLambda_MayBeReadThroughALocalReadonlyMethod()
    {
        Assert.Empty(fragments.ReadonlyStructLocalCapturedByAPureLambda(mutates: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturedStructMutatedThroughARefAliasToOneOfItsFieldsStaysReadable(bool byRefArgument)
    {
        Refused(fragments.CapturedStructAliasedThroughAField(byRefArgument), ReadsMutable, "field 'In'");
    }

    [Fact]
    public void PureLambdaWritesACapturedVariableThroughDeconstruction()
    {
        Refused(fragments.Deconstruction(PurityFragments.DeconstructionSite.CapturedWrite), Writes, "captured variable 'n'");
    }

    [Fact]
    public void CapturedVariableReadByAPureFunctionValueIsReassignedThroughDeconstruction()
    {
        Refused(fragments.Deconstruction(PurityFragments.DeconstructionSite.CapturedReassigned), ReadsMutable, "captured variable 'n'");
    }
}