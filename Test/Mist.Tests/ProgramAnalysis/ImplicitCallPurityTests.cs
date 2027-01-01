using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ImplicitCallPurityTests
{
    private const string CallsImpure = "MIST0139";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void ExpandedParamsElementConversionsAreJudged()
    {
        var findings = fragments.PureMethodPassesParamsElementsThroughAnImpureConversion();

        Assert.Equal(2, findings.Count);
        Assert.All(findings, finding => Assert.Equal(CallsImpure, finding.Number.Value));
    }

    [Fact]
    public void AUniversalExtensionsPlaceholderBody_IsNotWhatRuns()
    {
        Refused(fragments.PureMethodCallsAUniversalToString(), CallsImpure, "'ToString'");
    }

    [Fact]
    public void ImplicitChainToParamsOnlyBaseConstructor()
    {
        Refused(fragments.ImplicitChainToParamsOnlyBaseConstructor(), CallsImpure, "chain to the constructor of 'Base'");
    }

    [Fact]
    public void ForeachJudgesEnumeratorDispose()
    {
        Refused(fragments.ForeachCallsEnumeratorDispose(), CallsImpure, "'Dispose'");
    }

    [Fact]
    public void ListSortJudgesComparableImplementation()
    {
        Refused(fragments.ListComparison(PurityFragments.ListOperation.Sort, PurityFragments.ElementKind.Comparable), CallsImpure, "'CompareTo'");
    }

    [Fact]
    public void ListPromisesDispatchIntoElementClrInterfaces()
    {
        Refused(fragments.ListComparison(PurityFragments.ListOperation.Contains, PurityFragments.ElementKind.Equatable), CallsImpure, "'Equals'");
    }

    [Fact]
    public void StandardListContainsDeclaredLocalReadonlyReadsArgumentAndElementStateThroughEquals()
    {
        Refused(fragments.ListComparison(PurityFragments.ListOperation.Contains, PurityFragments.ElementKind.Clr), CallsImpure, "cannot see");
    }

    [Fact]
    public void ListContainsOverIntrinsicElements_ComparesNothingItCannotSee()
    {
        Assert.Empty(fragments.ListComparison(PurityFragments.ListOperation.Contains, PurityFragments.ElementKind.Intrinsic));
    }

    [Fact]
    public void AnonymousTypeEqualityDispatchesToIEquatable()
    {
        Refused(fragments.AnonymousTypeEqualityDispatchesToIEquatable(), CallsImpure, "'Equals'");
    }

    [Fact]
    public void ForeachRequiresAKnownEnumerator()
    {
        Refused(fragments.ForeachOverAnUnrecordedGetEnumerator(), CallsImpure, "GetEnumerator only emission resolves");
    }

    [Fact]
    public void GenericExtensionDeclaringPureToStringIsTrustedWhileTheRuntimeObjectsToStringRuns()
    {
        Refused(fragments.GenericExtensionDeclaringPureToString(), CallsImpure, "'ToString'");
    }

    [Fact]
    public void ListContainsJudgesOptionalStructEquality()
    {
        Refused(fragments.ListOfOptionalStructCompared(), CallsImpure, "'Equals'");
    }

    [Fact]
    public void PureMethodRunsAHeldLambdaSwappedByDeconstruction()
    {
        Refused(fragments.Deconstruction(PurityFragments.DeconstructionSite.HeldLambda), CallsImpure, "function value");
    }
}