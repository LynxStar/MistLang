using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityRoundFiveTests
{
    private const string Writes = "MIST0137";
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";
    private const string StoresUnowned = "MIST0141";
    private const string PureFunctionRequired = "MIST0142";
    private const string OwnedSourceNotOwned = "MIST0264";
    private const string UseAfterMove = "MIST0227";
    private const string ReadonlyCallsMutable = "MIST0257";
    private const string ReadonlyAllocatesMutable = "MIST0260";
    private const string ReadonlyWritesThroughRef = "MIST0261";
    private const string FieldAssignedInReadonlyMember = "MIST0251";

    [Fact]
    public void InsertedCloneTakingThisOwnedOfAFrozenSource_IsNotFresh()
    {
        Refused("clone-taking-this-owned-of-a-frozen-source", OwnedSourceNotOwned, "owned binding 'c'");
    }

    [Fact]
    public void InsertedCloneOfAnOwnedReturningClone_IsFresh()
    {
        Admitted("clone-returning-a-fresh-owned-copy");
    }

    [Theory]
    [InlineData("ref-local-aliasing-a-field-of-a-captured-struct")]
    [InlineData("ref-argument-aliasing-a-field-of-a-captured-struct")]
    public void CapturedStructMutatedThroughARefAliasToOneOfItsFieldsStaysReadable(string fragment)
    {
        Refused(fragment, ReadsMutable, "field 'In'");
    }

    [Fact]
    public void WriteThroughARefLocalIntoAnOwnedSlotSkipsTheStoreRule()
    {
        Refused("write-through-a-ref-local-into-an-owned-field", StoresUnowned, "'ext'");
    }

    [Fact]
    public void WriteThroughARefLocalIntoAnOwnedSlotFromAnUnmarkedScope()
    {
        var found = new PurityFragments().RoundFive("unmarked-write-through-a-ref-local-into-an-owned-field");

        Assert.Equal(["MIST0508", OwnedSourceNotOwned], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("the owned slot 'r' refers to", found.Single(diagnostic => diagnostic.Number.Value == OwnedSourceNotOwned).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadonlyClassWithAMutableSubclassCountsAsUnchangeable()
    {
        Refused("readonly-base-narrowed-to-a-mutable-subclass", Writes, "field 'V'");
    }

    [Fact]
    public void OwnedBindingStoredIntoATupleIsMovedIntoIt()
    {
        Refused("owned-binding-stored-into-a-tuple-then-moved", "MIST0227", "'o' has been moved");
    }

    [Fact]
    public void OwnedReturnOfALocalAlreadyMovedIntoAField()
    {
        Refused("owned-return-of-a-local-moved-into-a-field", UseAfterMove, "'b' has been moved");
    }

    [Fact]
    public void StructTypedRefReturnTreatedAsAFreshCopy()
    {
        Refused("struct-ref-return-written-in-a-pure-method", Writes, "field 'X'");
    }

    [Fact]
    public void StructTypedRefReturnWrittenFromAReadonlyMember()
    {
        Refused("struct-ref-return-written-in-a-readonly-member", FieldAssignedInReadonlyMember, "'X'");
    }

    [Fact]
    public void EnumVariantAnsweredOwnAlthoughASharedStaticInstance()
    {
        Refused("enum-variant-of-a-class-holding-mutable-state", CallsImpure, "'Add'");
    }

    [Theory]
    [InlineData("frozen-local-reassigned", "field 'N'")]
    [InlineData("frozen-parameter-reassigned", "field 'N'")]
    [InlineData("params-array-reassigned", "an element of 'xs'")]
    public void FrozenBindingKeepsItsFrozenOriginAfterReassignment(string fragment, string named)
    {
        Refused(fragment, ReadsMutable, named);
    }

    [Fact]
    public void ConstructionNotFreshWhenItsConstructorRunsAMemberThatMayKeepThis()
    {
        Refused("construction-whose-constructor-runs-a-bodiless-member-on-this", OwnedSourceNotOwned, "owned binding 'x'");
    }

    [Fact]
    public void AConstructionIsFreshAtItsCallerWhenItsConstructorsMoveOfThisToDotNetIsRefusedThere()
    {
        Admitted("construction-whose-constructor-hands-out-this");
    }

    [Fact]
    public void ConstructionWhoseConstructorKeepsThisToItself_IsFresh()
    {
        Admitted("construction-whose-constructor-keeps-this-to-itself");
    }

    [Theory]
    [InlineData("CopyTo")]
    [InlineData("ToLower")]
    public void ExtensionOnAnIntrinsicTypeShadowedByAHiddenClrInstanceMember(string name)
    {
        Assert.Contains($"Probe.ListExtensions_Probe_0.{name}(l)", new PurityFragments().EmittedExtensionCall(name), StringComparison.Ordinal);
    }

    [Fact]
    public void ExtensionTheObjectsOwnMemberAnswers_KeepsTheInstanceSpelling()
    {
        Assert.Contains("l.Equals(1)", new PurityFragments().EmittedExtensionCall("Equals"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("constructor", "((Shape)this)")]
    [InlineData("indexer", "((Shape)this)")]
    [InlineData("operator", "((Shape)this)")]
    public void RestatedAbstractDefaultReResolvesThisInConstructorIndexerAndOperatorPositions(string position, string pinned)
    {
        Assert.Contains(pinned, new PurityFragments().EmittedPinnedThis(position), StringComparison.Ordinal);
    }

    [Fact]
    public void FlattenedStructBodyReResolvesThisInAUserImplicitConversion()
    {
        Assert.Contains("(Point)(this)", new PurityFragments().EmittedPinnedThis("conversion"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("static-computed-property-of-a-noisy-type")]
    [InlineData("user-operator-of-a-noisy-type")]
    [InlineData("user-conversion-of-a-noisy-type")]
    public void StaticConstructorRunUnjudgedThroughAComputedPropertyAnOperatorAndAConversion(string fragment)
    {
        Refused(fragment, CallsImpure, "static initializers of 'Noisy'");
    }

    [Fact]
    public void StaticConstructorRunUnjudgedThroughAMethodGroup()
    {
        Refused("static-method-group-of-a-noisy-type-to-a-pure-function-type", PureFunctionRequired, "static initializers of 'Noisy'");
    }

    [Fact]
    public void ReadingAStaticComputedPropertyOfATypeWithAStaticConstructor()
    {
        Refused("static-computed-property-of-a-noisy-type", CallsImpure, "read 'Seed'");
    }

    [Fact]
    public void DefaultOfATypeRunsItsStaticConstructorUnjudged()
    {
        Refused("default-of-a-type-with-a-noisy-static-constructor", CallsImpure, "take the default of 'Noisy'");
    }

    [Fact]
    public void DefaultOfADefaultConstrainedTypeParameterRunsTheArgumentsConstructorUnjudged()
    {
        Refused("default-of-a-default-constrained-type-parameter", CallsImpure, "default of 'T'");
    }

    [Fact]
    public void ReadonlyDefaultOfADefaultConstrainedTypeParameter()
    {
        Refused("readonly-default-of-a-default-constrained-type-parameter", ReadonlyAllocatesMutable, "'T'");
    }

    [Fact]
    public void PureStaticMemberOfAGenericTypeRunsAnotherInstantiationsStaticConstructor()
    {
        Refused("static-call-to-another-instantiation-of-the-scopes-generic-type", CallsImpure, "static initializers of 'Noisy'");
    }

    [Fact]
    public void StaticCallToTheScopesOwnInstantiation_HasAlreadyRunItsInitializers()
    {
        Admitted("static-call-to-the-scopes-own-instantiation");
    }

    [Fact]
    public void EnumStaticInitializersRunByAConversionFromTheUnderlyingValue()
    {
        Refused("enum-looked-up-from-its-underlying-value", CallsImpure, "static initializers of 'Level'");
    }

    [Fact]
    public void EnumVariantInAPatternCarriesTheVariantItNames()
    {
        var bound = Assert.IsType<MemberAccessExpression>(PurityFragments.BoundVariantPattern());

        _ = Assert.IsType<EnumMemberResult>(bound.Member);
    }

    [Fact]
    public void UserImplicitConversionToBoolInAConditionIsRecorded()
    {
        var condition = Assert.IsType<ImplicitConversionExpression>(PurityFragments.BoundCondition());

        Assert.NotNull(condition.Operator);
    }

    [Fact]
    public void UserImplicitConversionToIntInAnArrayCreationSizeIsRecorded()
    {
        var size = Assert.IsType<ImplicitConversionExpression>(PurityFragments.BoundArraySize());

        Assert.NotNull(size.Operator);
    }

    [Fact]
    public void PureMethodGroupWithAContextClauseConvertsToAPureFunctionType()
    {
        Refused("method-group-with-a-context-clause-to-a-pure-function-type", PureFunctionRequired, "the ambient");
    }

    [Fact]
    public void ClrInterfaceSlotWithNoMistImplementerIsInferredPure()
    {
        Refused("clr-interface-slot-with-no-mist-implementer", CallsImpure, "'Add'");
    }

    [Fact]
    public void ListOfAnOptionalStructContainsRunsItsIEquatableUnjudged()
    {
        Refused("list-of-optional-struct-compared-through-its-iequatable", CallsImpure, "'Equals'");
    }

    [Fact]
    public void DeconstructionIntoAFreshLocalAliasesAnExternalArgument()
    {
        Refused("deconstruction-into-a-fresh-local-from-an-input", Writes, "field 'Count'");
    }

    [Fact]
    public void PureMethodWritesAFrozenInputThroughADeconstructionTarget()
    {
        Refused("deconstruction-into-a-field-of-a-frozen-input", Writes, "field 'N'");
    }

    [Fact]
    public void PureLambdaWritesACapturedVariableThroughDeconstruction()
    {
        Refused("deconstruction-into-a-captured-variable-of-a-pure-lambda", Writes, "captured variable 'n'");
    }

    [Fact]
    public void CapturedVariableReadByAPureFunctionValueIsReassignedThroughDeconstruction()
    {
        Refused("deconstruction-reassigning-a-captured-variable-after-the-capture", ReadsMutable, "captured variable 'n'");
    }

    [Fact]
    public void PureMethodRunsAHeldLambdaSwappedByDeconstruction()
    {
        Refused("deconstruction-swapping-a-held-lambda", CallsImpure, "function value");
    }

    [Fact]
    public void ReadonlyMemberWritesItsOwnFieldThroughDeconstruction()
    {
        Refused("deconstruction-into-a-field-from-a-readonly-member", FieldAssignedInReadonlyMember, "'X'");
    }

    [Fact]
    public void ReadonlyInferenceGrantsConstructorPrivilegeForAnotherInstancesField()
    {
        Refused("constructor-writing-another-instances-field-called-from-a-readonly-member", ReadonlyAllocatesMutable, "'Cell'");
    }

    [Fact]
    public void ReadonlyMemberInterpolatesAMistIFormattableThatWrites()
    {
        Refused("readonly-member-interpolating-a-mist-iformattable", ReadonlyCallsMutable, "'ToString'");
    }

    [Fact]
    public void ReadonlyMemberReadingAStaticFieldRunsAnImpureStaticInitializer()
    {
        Refused("readonly-member-reading-a-static-with-a-noisy-initializer", ReadonlyCallsMutable, "static initializers of Noisy");
    }

    [Fact]
    public void DeclaredReadonlyMemberInvokesANonPureFunctionValue()
    {
        Refused("readonly-member-calling-a-plain-function-value", ReadonlyCallsMutable, "'f'");
    }

    [Fact]
    public void DeclaredReadonlyMemberInvokingAPureFunctionValue_IsAdmitted()
    {
        Admitted("readonly-member-calling-a-pure-function-value");
    }

    [Fact]
    public void ReadonlyEmissionOracleSpellsReadonlyOnAStructMethodAssigningThis()
    {
        Assert.False(new PurityFragments().UnmarkedStructMemberAssigningThisIsInferredReadonly());
    }

    [Theory]
    [InlineData("readonly-struct-member-assigning-this", ReadonlyWritesThroughRef)]
    [InlineData("pure-struct-member-assigning-this", Writes)]
    public void DeclaredStructMemberAssigningThis(string fragment, string expected)
    {
        Refused(fragment, expected, "'this'");
    }

    [Fact]
    public void LocalStructMemberAssigningThis_WritesItsOwnInstance()
    {
        Admitted("local-struct-member-assigning-this");
    }

    [Fact]
    public void PureMemberTakingThisOwnedReadsItsOwnFields()
    {
        Admitted("pure-owned-this-member-reading-its-own-field");
    }

    [Fact]
    public void PureMemberTakingALinearThisOwnedReadsItsOwnFieldsAndIsRefusedOnlyForTheDropItRuns()
    {
        var found = Assert.Single(new PurityFragments().RoundFive("pure-owned-this-member-of-a-linear-type-reading-its-own-field"));

        Assert.Equal("MIST0139", found.Number.Value);
        Assert.Contains("drop 'this'", found.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pure-owned-this-member-writing-its-own-field", "field 'Id'")]
    [InlineData("pure-owned-this-member-writing-through-an-owned-field", "field 'N'")]
    public void PureMemberTakingThisOwnedStillWritesNothingOfIt(string fragment, string named)
    {
        Refused(fragment, Writes, named);
    }

    private static void Refused(string fragment, string expected, string named)
    {
        var finding = Assert.Single(new PurityFragments().RoundFive(fragment));

        Assert.True(finding.Number.Value == expected, $"{fragment}: expected {expected}, got {finding.Number.Value}: {finding.Message}");
        Assert.Contains(named, finding.Message, StringComparison.Ordinal);
    }

    private static void Admitted(string fragment)
    {
        var findings = new PurityFragments().RoundFive(fragment);

        Assert.True(findings.Count == 0, $"{fragment}: {string.Join("; ", findings.Select(finding => finding.Message))}");
    }
}