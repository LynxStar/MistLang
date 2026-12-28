// Tier 2 (Functional): the judge's, the inference's and the readonly amendment's edge cases, each a
// hand-built fragment judged where the promise is read. The linear
// drop, the frozen method group and the laundered write are rows of PurityRefusalTests.

using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PuritySoundnessTests
{
    private readonly PuritySoundnessFragments fixture = new();

    private const string Writes = "MIST0137";
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";
    private const string FunctionRequired = "MIST0142";
    private static readonly MistDiagnostic[] PureScope =
    [
        ProgramAnalysisDiagnostics.PureScopeWrites,
        ProgramAnalysisDiagnostics.PureScopeReadsMutable,
        ProgramAnalysisDiagnostics.PureScopeCallsImpure,
        ProgramAnalysisDiagnostics.PureScopeStoresUnowned,
    ];

    [Fact]
    public void AnOwnedFieldBehindAStructCopy_IsNotTheCopys()
    {
        var finding = Assert.Single(fixture.PureMethodWritesThroughAnOwnedFieldOfAStructParameter());

        Assert.Equal(Writes, finding.Number.Value);
        Assert.Contains("'M'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACloneThatReturnsThis_DoesNotMakeItsResultOwned()
    {
        var finding = Assert.Single(fixture.PureMethodWritesTheResultOfACloneReturningThis());

        Assert.Contains(finding.Descriptor, PureScope);
        Assert.Contains("'M'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFieldInitializer_IsJudgedUnderAPureConstructor()
    {
        var finding = Assert.Single(fixture.FieldInitializerJudgedUnderAPureConstructor());

        Assert.Contains(finding.Descriptor, PureScope);
        Assert.Contains("Box", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnmarkedConstructorWhoseInitializerReadsAStatic_IsImpureToItsCaller()
    {
        var finding = Assert.Single(fixture.PureMethodAllocatesThroughAnUnmarkedConstructorWithAnImpureInitializer());

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("'Make'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APureLocalFunction_TreatsItsCapturesAsInputs()
    {
        var finding = Assert.Single(fixture.PureLocalFunctionReadsACapturedMutableObject());

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains("'F'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALocalFunctionReadingACapturedMutableObject_DoesNotConvertToAPureFunctionType()
    {
        var finding = Assert.Single(fixture.LocalFunctionReadingACapturedMutableObjectToPureFunc());

        Assert.Contains(finding.Number.Value, new[] { FunctionRequired, ReadsMutable });
    }

    [Fact]
    public void PureLambdaCapturesAStructAssignedAfterTheCapture()
    {
        Assert.Equal(ReadsMutable, Assert.Single(fixture.PureLambdaCapturesAStruct(assignedBefore: false, assignedAfter: true)).Number.Value);
    }

    [Fact]
    public void PureLambdaCapturesAStructAssignedBeforeTheCapture()
    {
        Assert.Equal(ReadsMutable, Assert.Single(fixture.PureLambdaCapturesAStruct(assignedBefore: true, assignedAfter: false)).Number.Value);
    }

    [Fact]
    public void APureLambdaCapturingAStructNothingAssigns_IsAdmitted()
    {
        Assert.Empty(fixture.PureLambdaCapturesAStruct(assignedBefore: false, assignedAfter: false));
    }

    [Fact]
    public void AnExtensionSetterThatWritesAStatic_IsRefusedInAPureScope()
    {
        var finding = Assert.Single(fixture.PureMethodSetsAnExtensionPropertyWhoseSetterWritesAStatic());

        Assert.Contains(finding.Descriptor, PureScope);
        Assert.Contains("'M'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAllocationThroughAnImplicitConstructor_KeepsTheAllocatingMemberPure()
    {
        Assert.Empty(fixture.PureCallerOfAnUnmarkedMethodAllocatingThroughAnImplicitConstructor(fixture.Plain()));
    }

    [Fact]
    public void AReadonlyBlockInsideAPureBody_IsReportedOnce()
    {
        Assert.Equal(Writes, Assert.Single(fixture.ReadonlyBlockInsideAPureBody(new PurityAnalyzer())).Number.Value);
        Assert.Empty(new PuritySoundnessFragments().ReadonlyBlockInsideAPureBody(new ReadonlyAnalyzer()));
    }
}