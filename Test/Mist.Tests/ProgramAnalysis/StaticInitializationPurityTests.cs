using Mist.ProgramAnalysis.Rules;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StaticInitializationPurityTests
{
    private const string CallsImpure = "MIST0139";
    private const string PureFunctionRequired = "MIST0142";
    private const string ReadonlyAllocatesMutable = "MIST0260";
    private const string ReadonlyCallsMutable = "MIST0257";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void StaticReadonlyFieldInitializerPerformsIoWhenFirstReadFromAPureMethod()
    {
        Refused(fragments.PureMethodReadsAStaticInitializedBy(impure: true), CallsImpure, "'Seed'");
    }

    [Fact]
    public void AStaticWhoseInitializersArePure_IsReadable()
    {
        Assert.Empty(fragments.PureMethodReadsAStaticInitializedBy(impure: false));
    }

    [Fact]
    public void StaticConstructorCannotWriteAnotherTypesStatic()
    {
        Refused(fragments.StaticConstructorBody(writesOwnStatic: false), CallsImpure, "static initializers of 'Util'");
    }

    [Fact]
    public void StaticConstructorWritingItsOwnStatics_InitializesThem()
    {
        Assert.Empty(fragments.StaticConstructorBody(writesOwnStatic: true));
    }

    [Fact]
    public void EnumVariantReadRunsMemberValueInitializers()
    {
        Refused(fragments.EnumVariantReadRunsMemberValueInitializers(), CallsImpure, "static initializers of 'Level'");
    }

    [Fact]
    public void StaticComputedPropertyOfANoisyType()
    {
        Refused(fragments.NoisyTypeUsed(PurityFragments.NoisySite.ComputedProperty), CallsImpure, "static initializers of 'Noisy'");
    }

    [Fact]
    public void UserOperatorOfANoisyType()
    {
        Refused(fragments.NoisyTypeUsed(PurityFragments.NoisySite.Operator), CallsImpure, "static initializers of 'Noisy'");
    }

    [Fact]
    public void UserConversionOfANoisyType()
    {
        Refused(fragments.NoisyTypeUsed(PurityFragments.NoisySite.Conversion), CallsImpure, "static initializers of 'Noisy'");
    }

    [Fact]
    public void MethodGroupConversionJudgesStaticInitializers()
    {
        Refused(fragments.NoisyTypeUsed(PurityFragments.NoisySite.MethodGroup), PureFunctionRequired, "static initializers of 'Noisy'");
    }

    [Fact]
    public void ReadingAStaticComputedPropertyOfATypeWithAStaticConstructor()
    {
        Refused(fragments.NoisyTypeUsed(PurityFragments.NoisySite.ComputedProperty), CallsImpure, "read 'Seed'");
    }

    [Fact]
    public void TypeDefaultJudgesStaticInitializers()
    {
        Refused(fragments.NoisyTypeUsed(PurityFragments.NoisySite.Default), CallsImpure, "take the default of 'Noisy'");
    }

    [Fact]
    public void DefaultOfATypeParameterJudgesTheArgumentsConstructor()
    {
        Refused(fragments.DefaultOfADefaultConstrainedTypeParameter(new PurityAnalyzer(), PurityFragments.PureStatic), CallsImpure, "default of 'T'");
    }

    [Fact]
    public void ReadonlyDefaultOfADefaultConstrainedTypeParameter()
    {
        Refused(fragments.DefaultOfADefaultConstrainedTypeParameter(new ReadonlyAnalyzer(), PurityFragments.ReadonlyStatic), ReadonlyAllocatesMutable, "'T'");
    }

    [Fact]
    public void PureStaticMemberOfAGenericTypeRunsAnotherInstantiationsStaticConstructor()
    {
        Refused(fragments.NoisyTypeUsed(PurityFragments.NoisySite.OtherInstantiation), CallsImpure, "static initializers of 'Noisy'");
    }

    [Fact]
    public void StaticCallToTheScopesOwnInstantiation_HasAlreadyRunItsInitializers()
    {
        Assert.Empty(fragments.NoisyTypeUsed(PurityFragments.NoisySite.OwnInstantiation));
    }

    [Fact]
    public void EnumStaticInitializersRunByAConversionFromTheUnderlyingValue()
    {
        Refused(fragments.EnumLookedUpFromItsUnderlyingValue(), CallsImpure, "static initializers of 'Level'");
    }

    [Fact]
    public void ReadonlyMemberReadingAStaticFieldRunsAnImpureStaticInitializer()
    {
        Refused(fragments.ReadonlyMemberReadingANoisyStatic(), ReadonlyCallsMutable, "static initializers of Noisy");
    }
}