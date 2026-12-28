// Tier 2 (Functional): the purity, readonly, conformance, ownership, pattern and assignability rules judge hand-built purity fragments.

using Mist.Common.Diagnostics;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityRefusalTests
{
    private readonly PurityFragments fixture = new();

    [Fact]
    public void AbstractAutoGetterAnsweredByAnImpureImplementation()
    {
        CheckDiagnostic(fixture.AbstractAutoGetterAnsweredByAnImpureImplementation(), "MIST0139");
    }

    [Fact]
    public void AbstractDefaultBodyReplacedByAnImpureImplementation()
    {
        CheckDiagnostic(fixture.AbstractDefaultBodyReplacedByAnImpureImplementation(), "MIST0139");
    }

    [Fact]
    public void AbstractPureIndexerImplementedImpurely()
    {
        CheckDiagnostic(fixture.AbstractPureIndexerImplementedImpurely(), "MIST0144");
    }

    [Fact]
    public void ClrDelegateToPureFunc()
    {
        CheckDiagnostic(fixture.ClrDelegateToPureFunc(), "MIST0157");
    }

    [Fact]
    public void ConstructorAssignsAnotherInstancesReadonlyField()
    {
        CheckDiagnostic(fixture.ConstructorAssignsAnotherInstancesReadonlyField(), "MIST0262");
    }

    [Fact]
    public void ConstructorOfAnotherTypeAssignsAReadonlyField()
    {
        CheckDiagnostic(fixture.ConstructorOfAnotherTypeAssignsAReadonlyField(), "MIST0262");
    }

    [Fact]
    public void DefaultEntryNotConsistent()
    {
        CheckDiagnostic(fixture.DefaultEntryNotConsistent(), "MIST0143");
    }

    [Fact]
    public void DefaultInitializerNotConsistent()
    {
        CheckDiagnostic(fixture.DefaultInitializerNotConsistent(), "MIST0143");
    }

    [Fact]
    public void FrozenMethodGroupToPureFunc()
    {
        CheckDiagnostic(fixture.FrozenMethodGroupToPureFunc(), "MIST0142");
    }

    [Fact]
    public void GenericTypeTestInstantiatedWithAPureFunctionType()
    {
        CheckDiagnostic(fixture.GenericTypeTestInstantiatedWithAPureFunctionType(), "MIST0146");
    }

    [Fact]
    public void ImplicitCloneOfAFrozenInputThroughAnImpureClone()
    {
        CheckDiagnostic(fixture.ImplicitCloneOfAFrozenInputThroughAnImpureClone(), "MIST0139");
    }

    [Fact]
    public void ImpureMethodGroupToPureFunc()
    {
        CheckDiagnostic(fixture.ImpureMethodGroupToPureFunc(), "MIST0142");
    }

    [Fact]
    public void LocalAbstractMemberImplementedImpurely()
    {
        CheckDiagnostic(fixture.LocalAbstractMemberImplementedImpurely(), "MIST0144");
    }

    [Fact]
    public void LocalMethodReadsThroughAnArgument()
    {
        CheckDiagnostic(fixture.LocalMethodReadsThroughAnArgument(), "MIST0140");
    }

    [Fact]
    public void LocalReadonlyMethodWritesItsInstance()
    {
        CheckDiagnostic(fixture.LocalReadonlyMethodWritesItsInstance(), "MIST0137");
    }

    [Fact]
    public void LocalTypeMemberReadsAnArgument()
    {
        CheckDiagnostic(fixture.LocalTypeMemberReadsAnArgument(), "MIST0140");
    }

    [Fact]
    public void OwnedReturnOfThis()
    {
        CheckDiagnostic(fixture.OwnedReturnOfThis(), "MIST0508");
    }

    [Fact]
    public void OwnedSlotAnsweredByAnUnownedReturn()
    {
        CheckDiagnostic(fixture.OwnedSlotAnsweredByAnUnownedReturn(), "MIST0186");
    }

    [Fact]
    public void PlainFuncToPureFunc()
    {
        CheckDiagnostic(fixture.PlainFuncToPureFunc(), "MIST0157");
    }

    [Fact]
    public void PureAbstractMemberImplementedImpurely()
    {
        CheckDiagnostic(fixture.PureAbstractMemberImplementedImpurely(), "MIST0144");
    }

    [Fact]
    public void PureConstructorChainsToAnUnmarkedOne()
    {
        CheckDiagnostic(fixture.PureConstructorChainsToAnUnmarkedOne(), "MIST0139");
    }

    [Fact]
    public void PureFunctionTypeTestedAtRuntime()
    {
        CheckDiagnostic(fixture.PureFunctionTypeTestedAtRuntime(), "MIST0145");
    }

    [Fact]
    public void PureLambdaWritesACapturedLocal()
    {
        CheckDiagnostic(fixture.PureLambdaWritesACapturedLocal(), "MIST0137");
    }

    [Fact]
    public void PureMethodAllocatesThroughAnImplicitConstructorWithAnImpureInitializer()
    {
        CheckDiagnostic(fixture.PureMethodAllocatesThroughAnImplicitConstructorWithAnImpureInitializer(), "MIST0139");
    }

    [Fact]
    public void PureMethodAwaitsAnImpureCall()
    {
        CheckDiagnostic(fixture.PureMethodAwaitsAnImpureCall(), "MIST0139");
    }

    [Fact]
    public void PureMethodCallsAnImpureConversion()
    {
        CheckDiagnostic(fixture.PureMethodCallsAnImpureConversion(), "MIST0139");
    }

    [Fact]
    public void PureMethodCallsAnImpureOperator()
    {
        CheckDiagnostic(fixture.PureMethodCallsAnImpureOperator(), "MIST0139");
    }

    [Fact]
    public void PureMethodCallsAnUnmarkedMethod()
    {
        CheckDiagnostic(fixture.PureMethodCallsAnUnmarkedMethod(), "MIST0139");
    }

    [Fact]
    public void PureMethodCallsConsole()
    {
        CheckDiagnostic(fixture.PureMethodCallsConsole(), "MIST0139");
    }

    [Fact]
    public void PureMethodHoldsALinearWithAnImpureDrop()
    {
        CheckDiagnostic(fixture.PureMethodHoldsALinearWithAnImpureDrop(), "MIST0139");
    }

    [Fact]
    public void PureMethodInvokesAPlainFunctionValue()
    {
        CheckDiagnostic(fixture.PureMethodInvokesAPlainFunctionValue(), "MIST0139");
    }

    [Fact]
    public void PureMethodIteratesAnImpureCollection()
    {
        CheckDiagnostic(fixture.PureMethodIteratesAnImpureCollection(), "MIST0139");
    }

    [Fact]
    public void PureMethodLaundersAWriteThroughNestedLambdas()
    {
        CheckDiagnostic(fixture.PureMethodLaundersAWriteThroughNestedLambdas(), "MIST0139");
    }

    [Fact]
    public void PureMethodReadsAMutableField()
    {
        CheckDiagnostic(fixture.PureMethodReadsAMutableField(), "MIST0138");
    }

    [Fact]
    public void PureMethodReadsASpanParameter()
    {
        CheckDiagnostic(fixture.PureMethodReadsASpanParameter(), "MIST0138");
    }

    [Fact]
    public void PureMethodReadsAnImpureIndexer()
    {
        CheckDiagnostic(fixture.PureMethodReadsAnImpureIndexer(), "MIST0139");
    }

    [Fact]
    public void PureMethodReadsTheCountOfAnUnrestrictedList()
    {
        CheckDiagnostic(fixture.PureMethodReadsTheCountOfAnUnrestrictedList(), "MIST0139");
    }

    [Fact]
    public void PureMethodRunsAnAsyncBlock()
    {
        CheckDiagnostic(fixture.PureMethodRunsAnAsyncBlock(), "MIST0139");
    }

    [Fact]
    public void PureMethodStoresAFrozenReference()
    {
        CheckDiagnostic(fixture.PureMethodStoresAFrozenReference(), "MIST0141");
    }

    [Fact]
    public void PureMethodWritesASpanParameter()
    {
        CheckDiagnostic(fixture.PureMethodWritesASpanParameter(), "MIST0137");
    }

    [Fact]
    public void PureMethodWritesAStatic()
    {
        CheckDiagnostic(fixture.PureMethodWritesAStatic(), "MIST0137");
    }

    [Fact]
    public void PureMethodWritesAnElementOfAFrozenList()
    {
        CheckDiagnostic(fixture.PureMethodWritesAnElementOfAFrozenList(), "MIST0137");
    }

    [Fact]
    public void PureTypeMemberWrites()
    {
        CheckDiagnostic(fixture.PureTypeMemberWrites(), "MIST0137");
    }

    [Fact]
    public void ReadonlyFieldPassedByRef()
    {
        CheckDiagnostic(fixture.ReadonlyFieldPassedByRef(), "MIST0262");
    }

    [Fact]
    public void ReadonlyMethodCallsAMutableConversionOperator()
    {
        CheckDiagnostic(fixture.ReadonlyMethodCallsAMutableConversionOperator(), "MIST0257");
    }

    [Fact]
    public void ReadonlyMethodIteratesAnImpureCollection()
    {
        CheckDiagnostic(fixture.ReadonlyMethodIteratesAnImpureCollection(), "MIST0257");
    }

    [Fact]
    public void ReadonlyMethodReadsAMutableGetterInAPropertyPattern()
    {
        CheckDiagnostic(fixture.ReadonlyMethodReadsAMutableGetterInAPropertyPattern(), "MIST0257");
    }

    [Fact]
    public void ReadonlyMethodRunsAMutableSetterThroughAnObjectInitializer()
    {
        CheckDiagnostic(fixture.ReadonlyMethodRunsAMutableSetterThroughAnObjectInitializer(), "MIST0259");
    }

    [Fact]
    public void ReadonlyMethodWritesAnElementOfAnArrayParameter()
    {
        CheckDiagnostic(fixture.ReadonlyMethodWritesAnElementOfAnArrayParameter(), "MIST0256");
    }

    [Fact]
    public void ReadonlyMethodWritesThroughARefParameter()
    {
        CheckDiagnostic(fixture.ReadonlyMethodWritesThroughARefParameter(), "MIST0261");
    }

    [Fact]
    public void ReadonlyTypeSettablePropertyReadThroughAnUnrestrictedReference()
    {
        CheckDiagnostic(fixture.ReadonlyTypeSettablePropertyReadThroughAnUnrestrictedReference(), "MIST0139");
    }

    [Fact]
    public void StaticInitializerLambdaConvertingToAPureFunctionType()
    {
        CheckDiagnostic(fixture.StaticInitializerLambdaConvertingToAPureFunctionType(), "MIST0137");
    }

    [Fact]
    public void StructLocalMemberWritesThroughAnOwnedFieldOfACopy()
    {
        CheckDiagnostic(fixture.StructLocalMemberWritesThroughAnOwnedFieldOfACopy(), "MIST0137");
    }

    private static void CheckDiagnostic(IReadOnlyList<Diagnostic> findings, string expected)
    {
        Assert.Equal(expected, Assert.Single(findings).Number.Value);
    }
}