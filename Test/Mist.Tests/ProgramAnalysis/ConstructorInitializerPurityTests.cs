using Mist.ProgramAnalysis.Rules;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConstructorInitializerPurityTests
{
    private const string CallsImpure = "MIST0139";
    private const string AllocatesMutable = "MIST0260";
    private const string ReadsMutable = "MIST0138";

    private readonly PurityFragments fragments = new();
    private readonly PuritySoundnessFragments soundness = new();

    [Fact]
    public void PureMethodAllocatesADefaultableTypeChainingToAnImpureBase()
    {
        Refused(fragments.AllocatesADefaultableTypeChainingToAnImpureBase(new PurityAnalyzer(), PurityFragments.PureStatic), CallsImpure, "Derived");
    }

    [Fact]
    public void ReadonlyMethodAllocatesADefaultableTypeChainingToAnImpureBase()
    {
        Refused(fragments.AllocatesADefaultableTypeChainingToAnImpureBase(new ReadonlyAnalyzer(), PurityFragments.ReadonlyStatic), AllocatesMutable, "Derived");
    }

    [Fact]
    public void PureGenericAllocatesItsTypeParameter()
    {
        Refused(fragments.GenericAllocatesItsTypeParameter(new PurityAnalyzer(), PurityFragments.PureStatic), CallsImpure, "'T'");
    }

    [Fact]
    public void ReadonlyGenericAllocatesItsTypeParameter()
    {
        Refused(fragments.GenericAllocatesItsTypeParameter(new ReadonlyAnalyzer(), PurityFragments.ReadonlyStatic), AllocatesMutable, "'T'");
    }

    [Fact]
    public void PureNonDefaultableTypesImplicitConstructorRunsUnjudgedFieldInitializers()
    {
        Refused(fragments.PureGenericTypesFieldInitializer(overIntrinsicBase: true), CallsImpure, "'Note'");
    }

    [Fact]
    public void AnImplicitConstructorWhoseInitializerReadsAStatic_IsImpureToItsCaller()
    {
        var finding = Assert.Single(soundness.PureCallerOfAnUnmarkedMethodAllocatingThroughAnImplicitConstructor(soundness.Seeded("Bare", PuritySoundnessFragments.StaticRead(soundness.Ticks))));

        Assert.Contains(finding.Number.Value, new[] { CallsImpure, ReadsMutable });
        Assert.Contains("'Use'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PureMethodAllocatesThroughAnImplicitConstructorWithPureInitializers()
    {
        Assert.Empty(soundness.PureMethodAllocatesThroughAnImplicitConstructor(soundness.Seeded("Calm", soundness.Lit(3))));
    }

    [Fact]
    public void PureCallerOfAnUnmarkedMethodAllocatingThroughAnImplicitConstructorWithPureInitializers()
    {
        Assert.Empty(soundness.PureCallerOfAnUnmarkedMethodAllocatingThroughAnImplicitConstructor(soundness.Seeded("Calm", soundness.Lit(3))));
    }
}