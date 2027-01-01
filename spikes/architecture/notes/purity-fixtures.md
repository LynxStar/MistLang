# MIST-4701 — Purity test inputs

The four round classes held 181 cases across 23 decisions. They now use
24 decision classes, including the binding cases. The six round dispatch
switches are gone. Each test calls the bound-fragment builders directly. A case
selects the owner, argument or destination it needs with a typed value or
a builder call. Clone destinations, for example, are binding, parameter or
receiver values supplied to the same clone fixture.

The judge table held 150 cases across four theories. Those cases now use
78 bound-body setups in nine decision classes. Each body is declared beside
its expected answers. `PurityJudgeFixture.Judge` consumes the typed promise,
declaring type, return type, block and parameter variables. Its shared
model supplies the callee declarations. The promise rows preserve separate
expected answers for pure, local and local readonly. The four
receiver-explanation rows still check the original diagnostic wording.

The other readers of the purity fixtures now pass their inputs directly.
The refusal and site tests call the existing fragment builders and check
their own diagnostic number or position. The slice and pattern tests pass
typed operations, receiver kinds and storage shapes. The spec tests build
initializer, accessor, lambda and slot inputs from the same model helpers.
The callable type tests call the cast and overload fixtures directly.

There are no language corrections or correction programs. All 331 assigned
Tier 2 cases have a one-to-one replacement. The three binding cases still
construct syntax nodes directly and exercise only the relevant binder
chain. A fourth binding case builds a type-parameter constraint and checks
its indexers. Each analysis case builds the inputs of the rule or inference
it exercises. The shared-fixture readers keep their existing case counts and
tier traits. The formatting cases check the type decision directly at
Tier 1. The change is limited to tests and this report.

No new field or settable property is assigned outside its declaration or
constructor. The fixture worlds are per-test instances. No
thread-static, thread-local or async-local fields were found in
`Source/Mist`.

## Verification

The original five test classes passed all 331 cases at `409b4a060`.
After the migration, the 601-case targeted run passed and its TRX results
matched the case map. The full suite on that base passed 29,043 tests.

| Run | Ledger |
| --- | --- |
| Original classes | `TestResults/ledger/20261228-055552-1-4AsfFX` |
| Migrated cases and shared-fixture readers | `TestResults/ledger/20261228-060305-2-n50rBM` |
| Full suite on the starting revision | `TestResults/ledger/20261228-060329-3-bntTPr` |
| Full suite on the delivery base | `TestResults/ledger/20261228-063321-10-wb8kqV` |

The delivery base was `74787ebf1`. The .NET 10.0.113 solution build reported
zero warnings and errors, and `dotnet format Mist.slnx --verify-no-changes`
passed. The suite passed 29,033 tests across four assemblies with
`DOTNET_USE_POLLING_FILE_WATCHER=1`. The TRX results matched the 331 assigned
cases and the 168 renamed shared-fixture cases in the map.

The .NET 10.0.113 CLI compared both versions on the starting base across
125 samples, 293 staged programs, 39 staged facts programs and 16
architecture probes. Libraries used `mist build`. `samples/Testing` used
`mist test`. The other projects used `mist run`.

Every exit status and stderr stream matched. Each run recorded 389 exits
with status 0, 82 with status 1, one with status 7 and one with status 134.
Stdout matched byte for byte for 472 projects, including all 112,314
bytes of the AllFeaturesV2 baseline. Testing passed all five tests both
times. Its restore time changed from 239 to 238 ms and its runner duration
from 13 to 14 ms.

## For the owner

No open questions.

## Case map

Target names are relative to `Mist.Tests.ProgramAnalysis`, except the
shared-fixture rows whose targets are in the original class and namespace.
Numbers in brackets are one-based `InlineData` positions in source order.
A method with no bracket is a fact. The shared-fixture map lists cases
whose names changed. All other shared-fixture readers keep their test
identities, with enum values taking the place of string shape arguments
where applicable.

### PurityRoundThreeTests

| Original case | Current case |
| --- | --- |
| `AnOwningLocalRefusesALease[1]` | `OwnedDestinationTests.OwnedBindingInitializedFromABorrowedReference` |
| `AnOwningLocalRefusesALease[2]` | `OwnedDestinationTests.OwnedBindingInitializedFromAFrozenReference` |
| `AnOwningLocalRefusesALease[3]` | `OwnedDestinationTests.OwnedBindingReassignedFromAnExternal` |
| `AnOwnedMethodParameterRefusesABorrowedArgument` | `OwnedDestinationTests.AnOwnedMethodParameterRefusesABorrowedArgument` |
| `AnOwnedConstructorParameterRefusesALease[1]` | `OwnedDestinationTests.AnOwnedConstructorParameterRefusesALease[1]` |
| `AnOwnedConstructorParameterRefusesALease[2]` | `OwnedDestinationTests.AnOwnedConstructorParameterRefusesALease[2]` |
| `OwnedSlotProvenanceIsEnforcedOutsidePureScopes` | `OwnedDestinationTests.OwnedSlotProvenanceIsEnforcedOutsidePureScopes` |
| `AnOwnedDestination_TakesWhatNothingElseHolds[1]` | `OwnedDestinationTests.OwnedBindingMovedFromAnOwnedBinding` |
| `AnOwnedDestination_TakesWhatNothingElseHolds[2]` | `OwnedDestinationTests.OwnedConstructorParameterFedAnOwnedLocal` |
| `AnOwnedDestination_TakesWhatNothingElseHolds[3]` | `OwnedDestinationTests.OwnedConstructorParameterFedAnInferredOwner` |
| `RefLocalOverARefReturningCallOnAFrozenReceiver[1]` | `FrozenInputTests.RefLocalOverARefReturningCallOnAFrozenReceiver` |
| `RefLocalOverARefReturningCallOnAFrozenReceiver[2]` | `FrozenInputTests.WriteThroughARefReturningCallOnAFrozenReceiver` |
| `ARefReturnedByALocalMemberOfAnOwnedReceiver_IsTheScopesOwn` | `FrozenInputTests.ARefReturnedByALocalMemberOfAnOwnedReceiver_IsTheScopesOwn` |
| `ListEnumeratorStructCopyObservesTheList` | `FrozenInputTests.ListEnumeratorStructCopyObservesTheList` |
| `ParamsArrayPassedDirectlyIsTreatedAsTheCalleesOwn` | `FrozenInputTests.ParamsArrayPassedDirectlyIsTreatedAsTheCalleesOwn` |
| `ReadonlyClassWithAnOwnedMutableFieldCountsAsUnchangeable[1]` | `FrozenInputTests.PureMethodStoresAReadonlyClassHoldingAnOwnedMutableField` |
| `ReadonlyClassWithAnOwnedMutableFieldCountsAsUnchangeable[2]` | `FrozenInputTests.PureMethodStoresAReadonlyClassWithASettableProperty` |
| `AReadonlyClassHoldingOnlyStableValues_StillCannotChange` | `FrozenInputTests.AReadonlyClassHoldingOnlyStableValues_StillCannotChange` |
| `DefaultableDerivedTypesImplicitConstructorChainsToAnImpureBaseConstructor[1]` | `ConstructorInitializerPurityTests.PureMethodAllocatesADefaultableTypeChainingToAnImpureBase` |
| `DefaultableDerivedTypesImplicitConstructorChainsToAnImpureBaseConstructor[2]` | `ConstructorInitializerPurityTests.ReadonlyMethodAllocatesADefaultableTypeChainingToAnImpureBase` |
| `StaticReadonlyFieldInitializerPerformsIoWhenFirstReadFromAPureMethod` | `StaticInitializationPurityTests.StaticReadonlyFieldInitializerPerformsIoWhenFirstReadFromAPureMethod` |
| `AStaticWhoseInitializersArePure_IsReadable` | `StaticInitializationPurityTests.AStaticWhoseInitializersArePure_IsReadable` |
| `TransparentContextPropagationMakesAParameterlessPureMethodNondeterministic` | `PurityCallContextTests.TransparentContextPropagationMakesAParameterlessPureMethodNondeterministic` |
| `AContextTheScopeDeclares_IsOneOfItsInputs` | `PurityCallContextTests.AContextTheScopeDeclares_IsOneOfItsInputs` |
| `ANonPureFuncValueConvertsToAPureFuncContextBindingUnchecked` | `PureCallableConversionTests.ANonPureFuncValueConvertsToAPureFuncContextBindingUnchecked` |
| `ImplicitUserDefinedConversionsOfExpandedFormParamsElementsRunUnjudged` | `ImplicitCallPurityTests.ExpandedParamsElementConversionsAreJudged` |
| `TheEmitterChainsTheDropOfWhatADropReturns` | `ReleasePurityTests.DropOfReturnedResourceIsJudged` |
| `ADeclaredDropsEmittedBodyAlsoReleasesTheFieldsItDidNotHandOn[1]` | `ReleasePurityTests.DeclaredDropIsJudgedForFieldsItStillOwns[1]` |
| `ADeclaredDropsEmittedBodyAlsoReleasesTheFieldsItDidNotHandOn[2]` | `ReleasePurityTests.DeclaredDropIsJudgedForFieldsItStillOwns[2]` |
| `ALinearContainersSynthesizedDropOfATypeParameterFieldIsJudged` | `ReleasePurityTests.ALinearContainersSynthesizedDropOfATypeParameterFieldIsJudged` |
| `APureTypesSettableAutoPropertyIsWrittenFromOutside` | `PurityStorageWriteTests.APureTypesSettableAutoPropertyIsWrittenFromOutside` |
| `APureTypesInitOnlyAutoProperty_IsWrittenOnlyWhileConstructed` | `PurityStorageWriteTests.APureTypesInitOnlyAutoProperty_IsWrittenOnlyWhileConstructed` |
| `AUniversalExtensionsPlaceholderBody_IsNotWhatRuns` | `ImplicitCallPurityTests.AUniversalExtensionsPlaceholderBody_IsNotWhatRuns` |
| `AnInterpolationHoleOfAReferenceTheProgramCannotSee_IsFormattedByUnknownCode` | `FormattingPurityTests.AnInterpolationHoleOfAReferenceTheProgramCannotSee_IsFormattedByUnknownCode` |
| `AnInterpolationHoleOfATypeDeclaredInMist_PrintsItsTypeName` | `FormattingPurityTests.AnInterpolationHoleOfATypeDeclaredInMist_PrintsItsTypeName` |
| `NewTUnderAConstructorConstraintRunsAnUnmarkedConstructor[1]` | `ConstructorInitializerPurityTests.PureGenericAllocatesItsTypeParameter` |
| `NewTUnderAConstructorConstraintRunsAnUnmarkedConstructor[2]` | `ConstructorInitializerPurityTests.ReadonlyGenericAllocatesItsTypeParameter` |

### PurityRoundFourTests

| Original case | Current case |
| --- | --- |
| `FrozenLocalDeclaredOverAnUnrestrictedInput` | `FrozenInputTests.FrozenLocalDeclaredOverAnUnrestrictedInput` |
| `FrozenLocalDeclaredOverAnOwnedBinding_ReadsWhatTheScopeOwns` | `FrozenInputTests.FrozenLocalDeclaredOverAnOwnedBinding_ReadsWhatTheScopeOwns` |
| `FrozenParameterLentANonLocalArgument[1]` | `FrozenInputTests.FrozenParameterLentAFieldOfAnUnrestrictedInput` |
| `FrozenParameterLentANonLocalArgument[2]` | `FrozenInputTests.FrozenParameterLentACallResult` |
| `FrozenParameterLentANonLocalArgument[3]` | `FrozenInputTests.FrozenParameterLentAReadonlyReference` |
| `FrozenParameterLentAnOwnedBinding_IsALoanTheScopeCanMake` | `FrozenInputTests.FrozenParameterLentAnOwnedBinding_IsALoanTheScopeCanMake` |
| `ASharedAliasDoesNotSatisfyTheFrozenReceiverPurityPremise` | `FrozenInputTests.ASharedAliasDoesNotSatisfyTheFrozenReceiverPurityPremise` |
| `WithFrozenReceiverThroughAFrozenParameter_IsAdmitted` | `FrozenInputTests.WithFrozenReceiverThroughAFrozenParameter_IsAdmitted` |
| `AFunctionReferenceRetainsAFrozenReceiverRequirementOnAnOwnedType[1]` | `PureCallableConversionTests.AFunctionReferenceRetainsAFrozenReceiverRequirementOnAnOwnedType[1]` |
| `AFunctionReferenceRetainsAFrozenReceiverRequirementOnAnOwnedType[2]` | `PureCallableConversionTests.AFunctionReferenceRetainsAFrozenReceiverRequirementOnAnOwnedType[2]` |
| `FrozenParameterErasedByPureFunctionTypeConversion` | `PureCallableConversionTests.FrozenParameterErasedByPureFunctionTypeConversion` |
| `OwnedParameterErasedByPureFunctionTypeConversion` | `PureCallableConversionTests.OwnedParameterErasedByPureFunctionTypeConversion` |
| `ParamsArrayPassedDirectlyReadAsFrozenWithoutAFrozenLend` | `FrozenInputTests.ParamsArrayPassedDirectlyReadAsFrozenWithoutAFrozenLend` |
| `ParamsArrayFilledFromExpandedArguments_IsTheCalleesOwn` | `FrozenInputTests.ParamsArrayFilledFromExpandedArguments_IsTheCalleesOwn` |
| `PatternBindingReassignedKeepsItsScrutineeOrigin` | `FrozenInputTests.PatternBindingReassignedKeepsItsScrutineeOrigin` |
| `RefReturnOnAnOwnedReceiverPointsIntoAFrozenArgument` | `FrozenInputTests.RefReturnOnAnOwnedReceiverPointsIntoAFrozenArgument` |
| `NewtypeCopyConversionReadsMutableStorageUnjudged` | `ProjectedStoragePurityTests.NewtypeCopyConversionJudgesMutableStorage` |
| `LocalReadonlyObjectInitializerStoresUnownedIntoOwnedField` | `StoredAliasOwnershipTests.LocalReadonlyObjectInitializerStoresUnownedIntoOwnedField` |
| `PurityAdmitsAnInitializerStoreOfAValueTheScopeOwns` | `StoredAliasOwnershipTests.PurityAdmitsAnInitializerStoreOfAValueTheScopeOwns` |
| `TypePatternUnboxedStructCopiedIntoAnOwnLocal` | `FrozenInputTests.TypePatternUnboxedStructCopiedIntoAnOwnLocal` |
| `ReadonlyStructLocalCapturedByAPureLambdaMutatedThroughALocalMethod` | `PureCaptureTests.ReadonlyStructLocalCapturedByAPureLambdaMutatedThroughALocalMethod` |
| `ReadonlyStructLocalCapturedByAPureLambda_MayBeReadThroughALocalReadonlyMethod` | `PureCaptureTests.ReadonlyStructLocalCapturedByAPureLambda_MayBeReadThroughALocalReadonlyMethod` |
| `StaticConstructorBodyRunsUnjudged` | `StaticInitializationPurityTests.StaticConstructorCannotWriteAnotherTypesStatic` |
| `StaticConstructorWritingItsOwnStatics_InitializesThem` | `StaticInitializationPurityTests.StaticConstructorWritingItsOwnStatics_InitializesThem` |
| `ImplicitChainToParamsOnlyBaseConstructor` | `ImplicitCallPurityTests.ImplicitChainToParamsOnlyBaseConstructor` |
| `IndexFromEndRunsCountGetterUnjudged` | `ProjectedStoragePurityTests.IndexFromEndJudgesCountGetter` |
| `ListPatternRunsCountAndIndexerGettersUnjudged` | `ProjectedStoragePurityTests.ListPatternJudgesCountAndIndexerGetters` |
| `ForeachCallsEnumeratorDisposeUnjudged` | `ImplicitCallPurityTests.ForeachJudgesEnumeratorDispose` |
| `ListComparisonsDispatchToUnjudgedMistCompareToEquals` | `ImplicitCallPurityTests.ListSortJudgesComparableImplementation` |
| `ListPromisesDispatchIntoElementClrInterfaces` | `ImplicitCallPurityTests.ListPromisesDispatchIntoElementClrInterfaces` |
| `StandardListContainsDeclaredLocalReadonlyReadsArgumentAndElementStateThroughEquals` | `ImplicitCallPurityTests.StandardListContainsDeclaredLocalReadonlyReadsArgumentAndElementStateThroughEquals` |
| `ListContainsOverIntrinsicElements_ComparesNothingItCannotSee` | `ImplicitCallPurityTests.ListContainsOverIntrinsicElements_ComparesNothingItCannotSee` |
| `InterpolationDispatchesToIFormattableToString` | `FormattingPurityTests.InterpolationDispatchesToIFormattableToString` |
| `StringConcatenationFormatsATypeParameterThroughRuntimeToString` | `FormattingPurityTests.StringConcatenationFormatsATypeParameterThroughRuntimeToString` |
| `ConstructorContextClauseReadWithoutDeclaringIt[1]` | `PurityCallContextTests.ConstructorContextClauseReadWithoutDeclaringIt[1]` |
| `ConstructorContextClauseReadWithoutDeclaringIt[2]` | `PurityCallContextTests.ConstructorContextClauseReadWithoutDeclaringIt[2]` |
| `EnumVariantReadRunsMemberValueInitializers` | `StaticInitializationPurityTests.EnumVariantReadRunsMemberValueInitializers` |
| `AnonymousTypeEqualityDispatchesToIEquatable` | `ImplicitCallPurityTests.AnonymousTypeEqualityDispatchesToIEquatable` |
| `SlotImplementationContextClauseHiddenByAbstractDispatch` | `PurityCallContextTests.SlotImplementationContextClauseHiddenByAbstractDispatch` |
| `DerivedDefaultStartsFromTheBaseDefaultNotItsConstructor[1]` | `DefaultInitializerPurityTests.DerivedDefaultStartsFromTheBaseDefaultNotItsConstructor[1]` |
| `DerivedDefaultStartsFromTheBaseDefaultNotItsConstructor[2]` | `DefaultInitializerPurityTests.DerivedDefaultStartsFromTheBaseDefaultNotItsConstructor[2]` |
| `ForeachOverAnExtensionGetEnumeratorIsUnjudged` | `ImplicitCallPurityTests.ForeachRequiresAKnownEnumerator` |
| `IndexingATypeParameterReceiverBindsToErrorTypeSoEveryPurityFindingIsSuppressed` | `PurityInputBindingTests.ConstrainedTypeParameterExposesItsIndexers` |
| `PureGetOnASettableAutoPropertyIsTrustedWithoutBeingJudged` | `PuritySlotPromiseTests.PureGetOnASettableAutoPropertyIsTrustedWithoutBeingJudged` |
| `AbstractSlotAttributedToTheFirstOverloadATypeParameterAgreesWith` | `PuritySlotPromiseTests.AbstractSlotAttributedToTheFirstOverloadATypeParameterAgreesWith` |
| `AbstractSlotAttributedToAnotherConformancesWithMapping` | `PuritySlotPromiseTests.AbstractSlotAttributedToAnotherConformancesWithMapping` |
| `AbstractIndexerImplementedInAGenericBaseClassIsNeverFoundSoTheSlotMeetsToPure` | `PuritySlotPromiseTests.AbstractIndexerUsesTheClosedBaseImplementation` |
| `AbstractMethodImplementedInAGenericBaseClassIsReadThroughItsClosedBase` | `PuritySlotPromiseTests.AbstractMethodImplementedInAGenericBaseClassIsReadThroughItsClosedBase` |
| `PureNonDefaultableTypesImplicitConstructorRunsUnjudgedFieldInitializers` | `ConstructorInitializerPurityTests.PureNonDefaultableTypesImplicitConstructorRunsUnjudgedFieldInitializers` |
| `GenericDefinitionsFieldInitializerIsHeldToADefaultsConsistency` | `DefaultInitializerPurityTests.GenericDefinitionsFieldInitializerIsHeldToADefaultsConsistency` |
| `GenericExtensionDeclaringPureToStringIsTrustedWhileTheRuntimeObjectsToStringRuns` | `ImplicitCallPurityTests.GenericExtensionDeclaringPureToStringIsTrustedWhileTheRuntimeObjectsToStringRuns` |
| `AbstractDefaultMethodsDeclaredPromiseJoinsTheDefaultsInferenceAndSkipsTheImplementationsMeet` | `PuritySlotPromiseTests.AbstractDefaultMethodsDeclaredPromiseJoinsTheDefaultsInferenceAndSkipsTheImplementationsMeet` |
| `ReadonlyDefaultMethodsReplacingMemberIsNeverHeldToReadonly` | `PuritySlotPromiseTests.ReplacingADefaultMethodMustKeepItsReadonlyPromise` |

### PurityRoundFiveTests

| Original case | Current case |
| --- | --- |
| `InsertedCloneCannotReturnItsLeasedReceiver[1]` | `ReturnedAliasOwnershipTests.CloneReturningThisIntoAnOwnedBinding` |
| `InsertedCloneCannotReturnItsLeasedReceiver[2]` | `ReturnedAliasOwnershipTests.CloneReturningThisIntoAnOwnedParameter` |
| `InsertedCloneCannotReturnItsLeasedReceiver[3]` | `ReturnedAliasOwnershipTests.CloneReturningThisInsideAReadonlyMember` |
| `InsertedCloneCannotConsumeAFrozenSource` | `ReturnedAliasOwnershipTests.InsertedCloneCannotConsumeAFrozenSource` |
| `InsertedCloneOfAnOwnedReturningClone_IsFresh` | `ReturnedAliasOwnershipTests.InsertedCloneOfAnOwnedReturningClone_IsFresh` |
| `CapturedStructMutatedThroughARefAliasToOneOfItsFieldsStaysReadable[1]` | `PureCaptureTests.CapturedStructMutatedThroughARefAliasToOneOfItsFieldsStaysReadable[1]` |
| `CapturedStructMutatedThroughARefAliasToOneOfItsFieldsStaysReadable[2]` | `PureCaptureTests.CapturedStructMutatedThroughARefAliasToOneOfItsFieldsStaysReadable[2]` |
| `WriteThroughARefLocalOrARefReturnIntoAnOwnedSlotSkipsTheStoreRule[1]` | `StoredAliasOwnershipTests.WriteThroughARefLocalOrARefReturnIntoAnOwnedSlotSkipsTheStoreRule[1]` |
| `WriteThroughARefLocalOrARefReturnIntoAnOwnedSlotSkipsTheStoreRule[2]` | `StoredAliasOwnershipTests.WriteThroughARefLocalOrARefReturnIntoAnOwnedSlotSkipsTheStoreRule[2]` |
| `ARefLocalCannotAliasAnOwnedFieldInAnUnmarkedScope` | `StoredAliasOwnershipTests.ARefLocalCannotAliasAnOwnedFieldInAnUnmarkedScope` |
| `ReadonlyClassWithAMutableSubclassCountsAsUnchangeable` | `FrozenInputTests.ReadonlyClassWithAMutableSubclassCountsAsUnchangeable` |
| `WithOwnedMethodReturningThisOnAnUnrestrictedAliasGivesAnExternalObjectAsOwn` | `ReturnedAliasOwnershipTests.WithOwnedMethodReturningThisOnAnUnrestrictedAliasGivesAnExternalObjectAsOwn` |
| `OwnedBindingStoredIntoANonOwningFieldIsRefusedAtTheStore` | `StoredAliasOwnershipTests.OwnedBindingStoredIntoANonOwningFieldIsRefusedAtTheStore` |
| `OwnedBindingStoredIntoATupleIsMoved` | `StoredAliasOwnershipTests.OwnedBindingStoredIntoATupleIsMoved` |
| `AnOwnedReturnCannotReuseAValueMovedIntoAField` | `ReturnedAliasOwnershipTests.AnOwnedReturnCannotReuseAValueMovedIntoAField` |
| `StructTypedRefReturnTreatedAsAFreshCopy` | `PurityStorageWriteTests.StructTypedRefReturnTreatedAsAFreshCopy` |
| `StructTypedRefReturnWrittenFromAReadonlyMember` | `PurityStorageWriteTests.StructTypedRefReturnWrittenFromAReadonlyMember` |
| `EnumVariantAnsweredOwnAlthoughASharedStaticInstance` | `ReturnedAliasOwnershipTests.EnumVariantAnsweredOwnAlthoughASharedStaticInstance` |
| `FrozenBindingKeepsItsFrozenOriginAfterReassignment[1]` | `FrozenInputTests.FrozenLocalReassigned` |
| `FrozenBindingKeepsItsFrozenOriginAfterReassignment[2]` | `FrozenInputTests.FrozenParameterReassigned` |
| `FrozenBindingKeepsItsFrozenOriginAfterReassignment[3]` | `FrozenInputTests.ParamsArrayReassigned` |
| `AConstructorCannotPassThisByOwnership` | `ConstructedReceiverEscapeTests.AConstructorCannotPassThisByOwnership` |
| `ConstructionWhoseConstructorKeepsThisToItself_IsFresh` | `ConstructedReceiverEscapeTests.ConstructionWhoseConstructorKeepsThisToItself_IsFresh` |
| `StaticConstructorRunUnjudgedThroughAComputedPropertyAnOperatorAndAConversion[1]` | `StaticInitializationPurityTests.StaticComputedPropertyOfANoisyType` |
| `StaticConstructorRunUnjudgedThroughAComputedPropertyAnOperatorAndAConversion[2]` | `StaticInitializationPurityTests.UserOperatorOfANoisyType` |
| `StaticConstructorRunUnjudgedThroughAComputedPropertyAnOperatorAndAConversion[3]` | `StaticInitializationPurityTests.UserConversionOfANoisyType` |
| `StaticConstructorRunUnjudgedThroughAMethodGroup` | `StaticInitializationPurityTests.MethodGroupConversionJudgesStaticInitializers` |
| `ReadingAStaticComputedPropertyOfATypeWithAStaticConstructor` | `StaticInitializationPurityTests.ReadingAStaticComputedPropertyOfATypeWithAStaticConstructor` |
| `DefaultOfATypeRunsItsStaticConstructorUnjudged` | `StaticInitializationPurityTests.TypeDefaultJudgesStaticInitializers` |
| `DefaultOfADefaultConstrainedTypeParameterRunsTheArgumentsConstructorUnjudged` | `StaticInitializationPurityTests.DefaultOfATypeParameterJudgesTheArgumentsConstructor` |
| `ReadonlyDefaultOfADefaultConstrainedTypeParameter` | `StaticInitializationPurityTests.ReadonlyDefaultOfADefaultConstrainedTypeParameter` |
| `PureStaticMemberOfAGenericTypeRunsAnotherInstantiationsStaticConstructor` | `StaticInitializationPurityTests.PureStaticMemberOfAGenericTypeRunsAnotherInstantiationsStaticConstructor` |
| `StaticCallToTheScopesOwnInstantiation_HasAlreadyRunItsInitializers` | `StaticInitializationPurityTests.StaticCallToTheScopesOwnInstantiation_HasAlreadyRunItsInitializers` |
| `EnumStaticInitializersRunByAConversionFromTheUnderlyingValue` | `StaticInitializationPurityTests.EnumStaticInitializersRunByAConversionFromTheUnderlyingValue` |
| `EnumVariantInAPatternCarriesTheVariantItNames` | `PurityInputBindingTests.EnumVariantInAPatternCarriesTheVariantItNames` |
| `UserImplicitConversionToBoolInAConditionIsRecorded` | `PurityInputBindingTests.UserImplicitConversionToBoolInAConditionIsRecorded` |
| `UserImplicitConversionToIntInAnArrayCreationSizeIsRecorded` | `PurityInputBindingTests.UserImplicitConversionToIntInAnArrayCreationSizeIsRecorded` |
| `PureMethodGroupWithAContextClauseConvertsToAPureFunctionType` | `PureCallableConversionTests.PureMethodGroupWithAContextClauseConvertsToAPureFunctionType` |
| `ClrInterfaceSlotWithNoMistImplementerIsInferredPure` | `UnimplementedSlotPurityTests.ClrInterfaceSlotWithNoMistImplementerIsRefused` |
| `ListOfAnOptionalStructContainsRunsItsIEquatableUnjudged` | `ImplicitCallPurityTests.ListContainsJudgesOptionalStructEquality` |
| `DeconstructionIntoAFreshLocalAliasesAnExternalArgument` | `StoredAliasOwnershipTests.DeconstructionIntoAFreshLocalAliasesAnExternalArgument` |
| `PureMethodWritesAFrozenInputThroughADeconstructionTarget` | `StoredAliasOwnershipTests.PureMethodWritesAFrozenInputThroughADeconstructionTarget` |
| `PureLambdaWritesACapturedVariableThroughDeconstruction` | `PureCaptureTests.PureLambdaWritesACapturedVariableThroughDeconstruction` |
| `CapturedVariableReadByAPureFunctionValueIsReassignedThroughDeconstruction` | `PureCaptureTests.CapturedVariableReadByAPureFunctionValueIsReassignedThroughDeconstruction` |
| `PureMethodRunsAHeldLambdaSwappedByDeconstruction` | `ImplicitCallPurityTests.PureMethodRunsAHeldLambdaSwappedByDeconstruction` |
| `ReadonlyMemberWritesItsOwnFieldThroughDeconstruction` | `PurityStorageWriteTests.ReadonlyMemberWritesItsOwnFieldThroughDeconstruction` |
| `ReadonlyInferenceGrantsConstructorPrivilegeForAnotherInstancesField` | `PurityStorageWriteTests.ReadonlyInferenceGrantsConstructorPrivilegeForAnotherInstancesField` |
| `ReadonlyMemberInterpolatesAMistIFormattableThatWrites` | `ReadonlyFormattingTests.ReadonlyMemberInterpolatesAMistIFormattableThatWrites` |
| `ReadonlyMemberReadingAStaticFieldRunsAnImpureStaticInitializer` | `StaticInitializationPurityTests.ReadonlyMemberReadingAStaticFieldRunsAnImpureStaticInitializer` |
| `DeclaredReadonlyMemberInvokesANonPureFunctionValue` | `ReadonlyCallableTests.DeclaredReadonlyMemberInvokesANonPureFunctionValue` |
| `DeclaredReadonlyMemberInvokingAPureFunctionValue_IsAdmitted` | `ReadonlyCallableTests.DeclaredReadonlyMemberInvokingAPureFunctionValue_IsAdmitted` |
| `ReadonlyEmissionOracleSpellsReadonlyOnAStructMethodAssigningThis` | `ReadonlyReceiverInferenceTests.StructMethodAssigningThisIsInferredMutable` |
| `DeclaredStructMemberAssigningThis[1]` | `PurityStorageWriteTests.ReadonlyStructMemberAssigningThis` |
| `DeclaredStructMemberAssigningThis[2]` | `PurityStorageWriteTests.PureStructMemberAssigningThis` |
| `LocalStructMemberAssigningThis_WritesItsOwnInstance` | `PurityStorageWriteTests.LocalStructMemberAssigningThis_WritesItsOwnInstance` |

### PuritySoundnessRoundTwoTests

| Original case | Current case |
| --- | --- |
| `AStructsLocalReadonlyMember_MayNotReadThroughAnOwnedReferenceFieldOfTheCopy` | `ProjectedStoragePurityTests.AStructsLocalReadonlyMember_MayNotReadThroughAnOwnedReferenceFieldOfTheCopy` |
| `AnUnmarkedStructMemberWritingThroughAnOwnedReferenceField_IsNotLocalToTheHolderOfACopy[1]` | `ProjectedStoragePurityTests.PureMethodCallsAnUnmarkedStructMemberWritingThroughAnOwnedField` |
| `AnUnmarkedStructMemberWritingThroughAnOwnedReferenceField_IsNotLocalToTheHolderOfACopy[2]` | `ProjectedStoragePurityTests.ReadonlyMethodCallsAnUnmarkedStructMemberWritingThroughAnOwnedField` |
| `AStructsLocalMember_MayStillWriteAndReadTheCopysOwnValueFields[1]` | `ProjectedStoragePurityTests.StructLocalMemberWritesTheCopysOwnValueField` |
| `AStructsLocalMember_MayStillWriteAndReadTheCopysOwnValueFields[2]` | `ProjectedStoragePurityTests.StructLocalReadonlyMemberReadsTheCopysOwnValueField` |
| `AStructsLocalMember_MayStillWriteAndReadTheCopysOwnValueFields[3]` | `ProjectedStoragePurityTests.PureMethodCallsAStructsLocalMembersOnAParameter` |
| `AnAbstractAutoGetter_KeepsOnlyWhatEveryImplementationKeeps` | `PuritySlotPromiseTests.AnAbstractAutoGetter_KeepsOnlyWhatEveryImplementationKeeps` |
| `AnAbstractAutoSetter_KeepsOnlyWhatEveryImplementationKeeps` | `PuritySlotPromiseTests.AnAbstractAutoSetter_KeepsOnlyWhatEveryImplementationKeeps` |
| `AnAbstractAutoGetter_EveryImplementationOfWhichIsPure_StaysPure` | `PuritySlotPromiseTests.AnAbstractAutoGetter_EveryImplementationOfWhichIsPure_StaysPure` |
| `AnAbstractDefaultBody_KeptByEveryConformer_StaysPure[1]` | `PuritySlotPromiseTests.AnAbstractDefaultBody_KeptByEveryConformer_StaysPure[1]` |
| `AnAbstractDefaultBody_KeptByEveryConformer_StaysPure[2]` | `PuritySlotPromiseTests.AnAbstractDefaultBody_KeptByEveryConformer_StaysPure[2]` |
| `AnOwnedSlotAnsweredByAnOwnedReturn_IsOwnedByAPureCaller[1]` | `ReturnedAliasOwnershipTests.OwnedSlotAnsweredByAnOwnedReturn` |
| `AnOwnedSlotAnsweredByAnOwnedReturn_IsOwnedByAPureCaller[2]` | `ReturnedAliasOwnershipTests.PureMethodWritesTheOwnedResultOfAnOwnedSlot` |
| `AGenericTypeTest_InstantiatedWithAPureFunctionType_IsUntestable` | `PureCallableRuntimeTests.AGenericTypeTest_InstantiatedWithAPureFunctionType_IsUntestable` |
| `AGenericTypeTest_InstantiatedWithoutAPureFunctionType_IsAdmitted[1]` | `PureCallableRuntimeTests.GenericTypeTestInstantiatedWithInt` |
| `AGenericTypeTest_InstantiatedWithoutAPureFunctionType_IsAdmitted[2]` | `PureCallableRuntimeTests.GenericAsInstantiatedWithString` |
| `AReadonlyTypesSettablePropertyStorage_IsNotStable` | `ProjectedStoragePurityTests.AReadonlyTypesSettablePropertyStorage_IsNotStable` |
| `AReadonlyTypesProperty_IsReadableWhereItsStorageCannotChangeUnderTheReader[1]` | `ProjectedStoragePurityTests.ReadonlyTypeSettablePropertyReadThroughAFrozenReference` |
| `AReadonlyTypesProperty_IsReadableWhereItsStorageCannotChangeUnderTheReader[2]` | `ProjectedStoragePurityTests.ReadonlyTypeInitOnlyPropertyReadThroughAnUnrestrictedReference` |
| `AnInitializerThatIsALambda_IsJudgedWhereItConvertsToAPureFunctionType[1]` | `PureCallableConversionTests.StaticPropertyInitializerLambdaConvertingToAPureFunctionType` |
| `AnInitializerThatIsALambda_IsJudgedWhereItConvertsToAPureFunctionType[2]` | `PureCallableConversionTests.InstanceFieldInitializerLambdaConvertingToAPureFunctionType` |
| `AnInitializerThatIsAPureLambda_IsAdmittedWithoutFaultingTheInference[1]` | `PureCallableConversionTests.StaticFieldInitializerPureLambda` |
| `AnInitializerThatIsAPureLambda_IsAdmittedWithoutFaultingTheInference[2]` | `PureCallableConversionTests.InstanceFieldInitializerPureLambda` |
| `AnInitializerThatIsAPureLambda_IsAdmittedWithoutFaultingTheInference[3]` | `PureCallableConversionTests.SettablePropertyInitializerPureLambda` |
| `ALambdaPassedThroughAParamsParameter_IsJudgedAgainstTheElementType` | `PureCallableConversionTests.ALambdaPassedThroughAParamsParameter_IsJudgedAgainstTheElementType` |
| `PureLambdasPassedThroughAParamsParameter_AreAdmitted` | `PureCallableConversionTests.PureLambdasPassedThroughAParamsParameter_AreAdmitted` |
| `APureMethod_MayIterateItsOwnParamsArray` | `ProjectedStoragePurityTests.APureMethod_MayIterateItsOwnParamsArray` |
| `APureMethod_StillMayNotIterateAnOrdinaryArrayParameter` | `ProjectedStoragePurityTests.APureMethod_StillMayNotIterateAnOrdinaryArrayParameter` |
| `AnImplicitCloneOfAnExternalObject_ReadsItsCurrentState` | `SelectedClonePurityTests.AnImplicitCloneOfAnExternalObject_ReadsItsCurrentState` |
| `AnImplicitCloneOfAFrozenInputThroughACloneThatReadsOnlyItsSource_IsAdmitted` | `SelectedClonePurityTests.AnImplicitCloneOfAFrozenInputThroughACloneThatReadsOnlyItsSource_IsAdmitted` |
| `AnAbstractIndexersPromise_BindsEveryImplementation` | `PuritySlotPromiseTests.AnAbstractIndexersPromise_BindsEveryImplementation` |
| `AnAbstractIndexersPromise_KeptByTheImplementation_IsAdmitted[1]` | `PuritySlotPromiseTests.AbstractPureIndexerImplementedPurely` |
| `AnAbstractIndexersPromise_KeptByTheImplementation_IsAdmitted[2]` | `PuritySlotPromiseTests.AbstractLocalIndexerImplementedLocally` |
| `AnImplicitConstructorWhoseInitializerReadsAStatic_IsImpureToItsCaller` | `ConstructorInitializerPurityTests.AnImplicitConstructorWhoseInitializerReadsAStatic_IsImpureToItsCaller` |
| `AnImplicitConstructorWhoseInitializersArePure_KeepsTheAllocatingMemberPure[1]` | `ConstructorInitializerPurityTests.PureMethodAllocatesThroughAnImplicitConstructorWithPureInitializers` |
| `AnImplicitConstructorWhoseInitializersArePure_KeepsTheAllocatingMemberPure[2]` | `ConstructorInitializerPurityTests.PureCallerOfAnUnmarkedMethodAllocatingThroughAnImplicitConstructorWithPureInitializers` |

### PurityJudgeTests

| Original case | Current case |
| --- | --- |
| `APureMethod_IsJudgedByTheTable[1]` | `PurityWriteTests.WriteFreshReferenceFieldWithReadback` |
| `APureMethod_IsJudgedByTheTable[2]` | `PurityWriteTests.WriteFreshOwnedFieldWithReadback` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[11]` | `PurityWriteTests.WriteFreshReferenceField` |
| `APureMethod_IsJudgedByTheTable[3]` | `PurityWriteTests.WriteFreshArrayElementWithReadback` |
| `ALocalMethod_IsJudgedByTheTable[3]` | `PurityWriteTests.WriteFreshArrayElement[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[12]` | `PurityWriteTests.WriteFreshArrayElement[2]` |
| `APureMethod_IsJudgedByTheTable[4]` | `PurityWriteTests.WriteReceiverFieldWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[1]` | `PurityWriteTests.WriteReceiverField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[9]` | `PurityWriteTests.WriteReceiverField[2]` |
| `ALocalMethod_IsJudgedByTheTable[2]` | `PurityWriteTests.WriteOwnedReceiverField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[10]` | `PurityWriteTests.WriteOwnedReceiverField[2]` |
| `ALocalMethod_IsJudgedByTheTable[4]` | `PurityWriteTests.WriteSharedReceiverField` |
| `APureMethod_IsJudgedByTheTable[5]` | `PurityWriteTests.WriteStaticFieldWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[5]` | `PurityWriteTests.WriteStaticField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[13]` | `PurityWriteTests.WriteStaticField[2]` |
| `APureMethod_IsJudgedByTheTable[6]` | `PurityWriteTests.WriteFrozenArgumentFieldWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[6]` | `PurityWriteTests.WriteFrozenArgumentField` |
| `APureMethod_IsJudgedByTheTable[7]` | `PurityWriteTests.WriteUnrestrictedArgumentFieldWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[7]` | `PurityWriteTests.WriteUnrestrictedArgumentField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[14]` | `PurityWriteTests.WriteUnrestrictedArgumentField[2]` |
| `APureMethod_IsJudgedByTheTable[8]` | `PurityReadTests.ReadReadonlyReceiverField[1]` |
| `ALocalMethod_IsJudgedByTheTable[8]` | `PurityReadTests.ReadReadonlyReceiverField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[3]` | `PurityReadTests.ReadReadonlyReceiverField[3]` |
| `APureMethod_IsJudgedByTheTable[9]` | `PurityReadTests.ReadReadonlyStaticField[1]` |
| `ALocalMethod_IsJudgedByTheTable[9]` | `PurityReadTests.ReadReadonlyStaticField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[4]` | `PurityReadTests.ReadReadonlyStaticField[3]` |
| `APureMethod_IsJudgedByTheTable[10]` | `PurityReadTests.ReadReadonlyFieldOfArgument[1]` |
| `ALocalMethod_IsJudgedByTheTable[10]` | `PurityReadTests.ReadReadonlyFieldOfArgument[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[5]` | `PurityReadTests.ReadReadonlyFieldOfArgument[3]` |
| `ALocalMethod_IsJudgedByTheTable[14]` | `PurityReadTests.ReadStructValueField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[6]` | `PurityReadTests.ReadStructValueField[2]` |
| `APureMethod_IsJudgedByTheTable[11]` | `PurityReadTests.ReadFreshReferenceField[1]` |
| `ALocalMethod_IsJudgedByTheTable[13]` | `PurityReadTests.ReadFreshReferenceField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[7]` | `PurityReadTests.ReadFreshReferenceField[3]` |
| `APureMethod_IsJudgedByTheTable[12]` | `PurityReadTests.ReadFreshArrayElement[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[8]` | `PurityReadTests.ReadFreshArrayElement[2]` |
| `APureMethod_IsJudgedByTheTable[13]` | `PurityReadTests.ReadFrozenArgumentField[1]` |
| `ALocalMethod_IsJudgedByTheTable[15]` | `PurityReadTests.ReadFrozenArgumentField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[15]` | `PurityReadTests.ReadFrozenArgumentField[3]` |
| `APureMethod_IsJudgedByTheTable[14]` | `PurityReadTests.ReadMutableReceiverField[1]` |
| `ALocalMethod_IsJudgedByTheTable[11]` | `PurityReadTests.ReadMutableReceiverField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[1]` | `PurityReadTests.ReadMutableReceiverField[3]` |
| `APureMethod_IsJudgedByTheTable[15]` | `PurityReadTests.ReadMutableStaticField[1]` |
| `ALocalMethod_IsJudgedByTheTable[18]` | `PurityReadTests.ReadMutableStaticField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[18]` | `PurityReadTests.ReadMutableStaticField[3]` |
| `APureMethod_IsJudgedByTheTable[16]` | `PurityReadTests.ReadUnrestrictedArgumentField[1]` |
| `ALocalMethod_IsJudgedByTheTable[16]` | `PurityReadTests.ReadUnrestrictedArgumentField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[16]` | `PurityReadTests.ReadUnrestrictedArgumentField[3]` |
| `APureMethod_IsJudgedByTheTable[17]` | `PurityReadTests.ReadSharedField[1]` |
| `ALocalMethod_IsJudgedByTheTable[17]` | `PurityReadTests.ReadSharedField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[17]` | `PurityReadTests.ReadSharedField[3]` |
| `APureMethod_IsJudgedByTheTable[18]` | `PurityReadTests.ReadOwnedReceiverField[1]` |
| `ALocalMethod_IsJudgedByTheTable[12]` | `PurityReadTests.ReadOwnedReceiverField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[2]` | `PurityReadTests.ReadOwnedReceiverField[3]` |
| `APureMethod_IsJudgedByTheTable[19]` | `PurityMethodCallTests.CallPureMethodOnArgument[1]` |
| `ALocalMethod_IsJudgedByTheTable[19]` | `PurityMethodCallTests.CallPureMethodOnArgument[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[19]` | `PurityMethodCallTests.CallPureMethodOnArgument[3]` |
| `APureMethod_IsJudgedByTheTable[33]` | `PurityMethodCallTests.CallPureMethodOnFreshReceiver[1]` |
| `ALocalMethod_IsJudgedByTheTable[35]` | `PurityMethodCallTests.CallPureMethodOnFreshReceiver[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[33]` | `PurityMethodCallTests.CallPureMethodOnFreshReceiver[3]` |
| `APureMethod_IsJudgedByTheTable[36]` | `PurityReadTests.ReadReadonlyFieldOfFreshValue[1]` |
| `ALocalMethod_IsJudgedByTheTable[38]` | `PurityReadTests.ReadReadonlyFieldOfFreshValue[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[36]` | `PurityReadTests.ReadReadonlyFieldOfFreshValue[3]` |
| `APureMethod_IsJudgedByTheTable[20]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnFreshReceiver[1]` |
| `ALocalMethod_IsJudgedByTheTable[22]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnFreshReceiver[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[22]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnFreshReceiver[3]` |
| `APureMethod_IsJudgedByTheTable[21]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnFrozenArgument[1]` |
| `ALocalMethod_IsJudgedByTheTable[23]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnFrozenArgument[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[23]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnFrozenArgument[3]` |
| `AnImpureCallNamesAReceiverTheScopeCouldHave[4]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnFrozenArgument[4]` |
| `APureMethod_IsJudgedByTheTable[22]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnUnrestrictedArgument[1]` |
| `AnImpureCallNamesAReceiverTheScopeCouldHave[1]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnUnrestrictedArgument[2]` |
| `APureMethod_IsJudgedByTheTable[23]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnOwnedReceiverField[1]` |
| `ALocalMethod_IsJudgedByTheTable[21]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnOwnedReceiverField[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[21]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnOwnedReceiverField[3]` |
| `ALocalMethod_IsJudgedByTheTable[24]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnSharedReceiverField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[24]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnSharedReceiverField[2]` |
| `ALocalMethod_IsJudgedByTheTable[20]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnThis[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[20]` | `PurityMethodCallTests.CallLocalReadonlyMethodOnThis[2]` |
| `APureMethod_IsJudgedByTheTable[24]` | `PurityMethodCallTests.CallLocalMethodOnFreshReceiverWithReadback` |
| `ALocalMethod_IsJudgedByTheTable[27]` | `PurityMethodCallTests.CallLocalMethodOnFreshReceiver[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[27]` | `PurityMethodCallTests.CallLocalMethodOnFreshReceiver[2]` |
| `APureMethod_IsJudgedByTheTable[47]` | `PurityMethodCallTests.CallLocalMethodWithReadonlyStaticArgument` |
| `APureMethod_IsJudgedByTheTable[25]` | `PurityMethodCallTests.CallLocalMethodOnFrozenArgument[1]` |
| `AnImpureCallNamesAReceiverTheScopeCouldHave[3]` | `PurityMethodCallTests.CallLocalMethodOnFrozenArgument[2]` |
| `APureMethod_IsJudgedByTheTable[26]` | `PurityMethodCallTests.CallLocalMethodOnUnrestrictedArgument[1]` |
| `AnImpureCallNamesAReceiverTheScopeCouldHave[2]` | `PurityMethodCallTests.CallLocalMethodOnUnrestrictedArgument[2]` |
| `ALocalMethod_IsJudgedByTheTable[25]` | `PurityMethodCallTests.CallLocalMethodOnThis[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[25]` | `PurityMethodCallTests.CallLocalMethodOnThis[2]` |
| `ALocalMethod_IsJudgedByTheTable[26]` | `PurityMethodCallTests.CallLocalMethodOnOwnedReceiverField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[26]` | `PurityMethodCallTests.CallLocalMethodOnOwnedReceiverField[2]` |
| `ALocalMethod_IsJudgedByTheTable[28]` | `PurityMethodCallTests.CallLocalMethodOnSharedReceiverField` |
| `APureMethod_IsJudgedByTheTable[27]` | `PurityMethodCallTests.CallReadonlyMethodOnFreshReceiver[1]` |
| `ALocalMethod_IsJudgedByTheTable[31]` | `PurityMethodCallTests.CallReadonlyMethodOnFreshReceiver[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[30]` | `PurityMethodCallTests.CallReadonlyMethodOnFreshReceiver[3]` |
| `APureMethod_IsJudgedByTheTable[28]` | `PurityMethodCallTests.CallReadonlyMethodOnFrozenArgument` |
| `APureMethod_IsJudgedByTheTable[29]` | `PurityMethodCallTests.CallReadonlyMethodOnUnrestrictedArgument` |
| `ALocalMethod_IsJudgedByTheTable[29]` | `PurityMethodCallTests.CallReadonlyMethodOnThis[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[28]` | `PurityMethodCallTests.CallReadonlyMethodOnThis[2]` |
| `ALocalMethod_IsJudgedByTheTable[30]` | `PurityMethodCallTests.CallReadonlyMethodOnSharedReceiverField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[29]` | `PurityMethodCallTests.CallReadonlyMethodOnSharedReceiverField[2]` |
| `APureMethod_IsJudgedByTheTable[30]` | `PurityMethodCallTests.CallUnmarkedMethodOnFreshReceiverWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[34]` | `PurityMethodCallTests.CallUnmarkedMethodOnFreshReceiver` |
| `APureMethod_IsJudgedByTheTable[31]` | `PurityMethodCallTests.CallUnmarkedMethodOnFrozenArgument` |
| `APureMethod_IsJudgedByTheTable[32]` | `PurityMethodCallTests.CallUnmarkedMethodOnUnrestrictedArgument` |
| `ALocalMethod_IsJudgedByTheTable[32]` | `PurityMethodCallTests.CallUnmarkedMethodOnThis[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[31]` | `PurityMethodCallTests.CallUnmarkedMethodOnThis[2]` |
| `ALocalMethod_IsJudgedByTheTable[33]` | `PurityMethodCallTests.CallUnmarkedMethodOnSharedReceiverField[1]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[32]` | `PurityMethodCallTests.CallUnmarkedMethodOnSharedReceiverField[2]` |
| `APureMethod_IsJudgedByTheTable[34]` | `PurityFunctionValueTests.EvaluatePureFunctionArgument[1]` |
| `ALocalMethod_IsJudgedByTheTable[36]` | `PurityFunctionValueTests.EvaluatePureFunctionArgument[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[34]` | `PurityFunctionValueTests.EvaluatePureFunctionArgument[3]` |
| `APureMethod_IsJudgedByTheTable[35]` | `PurityFunctionValueTests.EvaluateUnmarkedFunctionArgument[1]` |
| `ALocalMethod_IsJudgedByTheTable[37]` | `PurityFunctionValueTests.EvaluateUnmarkedFunctionArgument[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[35]` | `PurityFunctionValueTests.EvaluateUnmarkedFunctionArgument[3]` |
| `APureMethod_IsJudgedByTheTable[37]` | `PurityAllocationTests.AllocateImplicitConstructorWithNoEffects[1]` |
| `ALocalMethod_IsJudgedByTheTable[39]` | `PurityAllocationTests.AllocateImplicitConstructorWithNoEffects[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[37]` | `PurityAllocationTests.AllocateImplicitConstructorWithNoEffects[3]` |
| `APureMethod_IsJudgedByTheTable[38]` | `PurityAllocationTests.AllocateSizedArray` |
| `APureMethod_IsJudgedByTheTable[39]` | `PurityFunctionValueTests.EvaluateUninvokedLambda` |
| `APureMethod_IsJudgedByTheTable[40]` | `PurityAllocationTests.AllocateConstructorWritingStatic[1]` |
| `ALocalMethod_IsJudgedByTheTable[40]` | `PurityAllocationTests.AllocateConstructorWritingStatic[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[38]` | `PurityAllocationTests.AllocateConstructorWritingStatic[3]` |
| `APureMethod_IsJudgedByTheTable[41]` | `PurityStoreTests.StoreFrozenArgumentIntoOwnedField` |
| `APureMethod_IsJudgedByTheTable[42]` | `PurityStoreTests.StoreFrozenArgumentThroughLocalCallWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[42]` | `PurityStoreTests.StoreFrozenArgumentThroughLocalCall` |
| `APureMethod_IsJudgedByTheTable[43]` | `PurityStoreTests.StoreSharedStaticIntoFreshField` |
| `ALocalMethod_IsJudgedByTheTable[41]` | `PurityStoreTests.StoreSharedStaticIntoReceiverField` |
| `ALocalMethod_IsJudgedByTheTable[44]` | `PurityStoreTests.StoreUnrestrictedArgumentIntoReceiverField` |
| `ALocalMethod_IsJudgedByTheTable[43]` | `PurityStoreTests.StoreBorrowedArgumentIntoOwnedReceiverField` |
| `APureMethod_IsJudgedByTheTable[44]` | `PurityStoreTests.StoreStringArgumentIntoFreshFieldWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[45]` | `PurityStoreTests.StoreStringArgumentIntoFreshField` |
| `APureMethod_IsJudgedByTheTable[45]` | `PurityStoreTests.StoreStructArgumentIntoFreshFieldWithReturn` |
| `ALocalMethod_IsJudgedByTheTable[46]` | `PurityStoreTests.StoreStructArgumentIntoFreshField` |
| `APureMethod_IsJudgedByTheTable[46]` | `PurityStoreTests.StoreStringArgumentThroughLocalCall` |
| `APureMethod_IsJudgedByTheTable[48]` | `PurityIterationTests.IterateFreshArray[1]` |
| `ALocalMethod_IsJudgedByTheTable[47]` | `PurityIterationTests.IterateFreshArray[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[39]` | `PurityIterationTests.IterateFreshArray[3]` |
| `APureMethod_IsJudgedByTheTable[49]` | `PurityIterationTests.IterateArrayArgument[1]` |
| `ALocalMethod_IsJudgedByTheTable[48]` | `PurityIterationTests.IterateArrayArgument[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[40]` | `PurityIterationTests.IterateArrayArgument[3]` |
| `APureMethod_IsJudgedByTheTable[50]` | `PurityIterationTests.IterateFlagsEnum[1]` |
| `ALocalMethod_IsJudgedByTheTable[49]` | `PurityIterationTests.IterateFlagsEnum[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[41]` | `PurityIterationTests.IterateFlagsEnum[3]` |
| `APureMethod_IsJudgedByTheTable[51]` | `PurityReleaseCallTests.ReleaseResourceWithImpureRelease[1]` |
| `ALocalMethod_IsJudgedByTheTable[50]` | `PurityReleaseCallTests.ReleaseResourceWithImpureRelease[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[42]` | `PurityReleaseCallTests.ReleaseResourceWithImpureRelease[3]` |
| `APureMethod_IsJudgedByTheTable[52]` | `PurityInterpolationTests.FormatReadonlyStaticInterpolationHole[1]` |
| `ALocalMethod_IsJudgedByTheTable[51]` | `PurityInterpolationTests.FormatReadonlyStaticInterpolationHole[2]` |
| `ALocalReadonlyMethod_IsJudgedByTheTable[43]` | `PurityInterpolationTests.FormatReadonlyStaticInterpolationHole[3]` |

### DefaultConsistencyTests

| Original case | Current case |
| --- | --- |
| `AConsistentInitializerOrEntry_IsAdmitted[1]` | `DefaultConsistencyTests.InitializerAllocatingThroughAPureConstructorOfAPureType` |
| `AConsistentInitializerOrEntry_IsAdmitted[2]` | `DefaultConsistencyTests.InitializerAllocatingThroughAPureConstructor` |
| `AConsistentInitializerOrEntry_IsAdmitted[3]` | `DefaultConsistencyTests.InitializerAllocatingThroughAnInferredPureConstructor` |
| `AConsistentInitializerOrEntry_IsAdmitted[4]` | `DefaultConsistencyTests.InitializerReadingAReadonlyStatic` |
| `AConsistentInitializerOrEntry_IsAdmitted[5]` | `DefaultConsistencyTests.InitializerAddingTwoLiterals` |
| `AConsistentInitializerOrEntry_IsAdmitted[6]` | `DefaultConsistencyTests.InitializerOfAnArrayLiteral` |
| `AConsistentInitializerOrEntry_IsAdmitted[7]` | `DefaultConsistencyTests.StructInitializerReadingAReadonlyStatic` |
| `AConsistentInitializerOrEntry_IsAdmitted[8]` | `DefaultConsistencyTests.DefaultEntryReadingAReadonlyStatic` |
| `AConsistentInitializerOrEntry_IsAdmitted[9]` | `DefaultConsistencyTests.DefaultEntryAllocatingThroughAPureConstructor` |
| `AnInconsistentInitializerOrEntry_IsRefusedNamingTheFieldAndTheType[1]` | `DefaultConsistencyTests.InitializerReadingAMutableStatic` |
| `AnInconsistentInitializerOrEntry_IsRefusedNamingTheFieldAndTheType[2]` | `DefaultConsistencyTests.InitializerAllocatingThroughAnImpureConstructor` |
| `AnInconsistentInitializerOrEntry_IsRefusedNamingTheFieldAndTheType[3]` | `DefaultConsistencyTests.StructInitializerReadingAMutableStatic` |
| `AnInconsistentInitializerOrEntry_IsRefusedNamingTheFieldAndTheType[4]` | `DefaultConsistencyTests.PropertyInitializerReadingAMutableStatic` |
| `AnInconsistentInitializerOrEntry_IsRefusedNamingTheFieldAndTheType[5]` | `DefaultConsistencyTests.DefaultEntryReadingAMutableStatic` |
| `AnInconsistentInitializerOrEntry_IsRefusedNamingTheFieldAndTheType[6]` | `DefaultConsistencyTests.DefaultEntryAllocatingThroughAnImpureConstructor` |
| `ATypeWithNoDefault_LeavesItsInitializersUnconstrained[1]` | `DefaultConsistencyTests.InitializerOfATypeWithOnlyAnArgumentTakingConstructor` |
| `ATypeWithNoDefault_LeavesItsInitializersUnconstrained[2]` | `DefaultConsistencyTests.ImpureAllocationInAnInitializerOfATypeWithOnlyAnArgumentTakingConstructor` |
| `ATypeWithNoDefault_LeavesItsInitializersUnconstrained[3]` | `DefaultConsistencyTests.StructInitializerOfATypeWithOnlyAnArgumentTakingConstructor` |
| `ATypeWithNoDefault_LeavesItsInitializersUnconstrained[4]` | `DefaultConsistencyTests.StaticInitializerReadingAMutableStatic` |

### OwnedReturnProvenanceTests

| Original case | Current case |
| --- | --- |
| `ReturningALeaseByOwnershipIsRefusedAtTheOperand[1]` | `OwnedReturnProvenanceTests.OwnedReturnOfThis` |
| `ReturningALeaseByOwnershipIsRefusedAtTheOperand[2]` | `OwnedReturnProvenanceTests.OwnedReturnOfABorrowedParameter` |
| `AnOwnedReturnOfWhatTheBodyOwns_IsAdmitted[1]` | `OwnedReturnProvenanceTests.OwnedReturnOfAFreshAllocation` |
| `AnOwnedReturnOfWhatTheBodyOwns_IsAdmitted[2]` | `OwnedReturnProvenanceTests.OwnedReturnOfAnOwnedLocal` |
| `AnOwnedReturnOfWhatTheBodyOwns_IsAdmitted[3]` | `OwnedReturnProvenanceTests.OwnedReturnOfAnOwnedParameter` |

### StablePureGetterTests

| Original case | Current case |
| --- | --- |
| `AGetterCallingAPureMember_IsStableEnoughForAPredicate[1]` | `StablePureGetterTests.GetterCallingADeclaredPureMethod` |
| `AGetterCallingAPureMember_IsStableEnoughForAPredicate[2]` | `StablePureGetterTests.GetterCallingAnInferredPureMethod` |
| `AGetterCallingAPureMember_IsStableEnoughForAPredicate[3]` | `StablePureGetterTests.GetterCallingAMethodThatCallsAnotherPureMethod` |
| `AGetterCallingAPureMember_IsStableEnoughForAPredicate[4]` | `StablePureGetterTests.GetterCallingAStaticPureMethod` |
| `AGetterReadingWhatCanChange_IsRefusedForAPredicate[1]` | `StablePureGetterTests.GetterReadingAMutableField` |
| `AGetterReadingWhatCanChange_IsRefusedForAPredicate[2]` | `StablePureGetterTests.GetterCallingAMethodReadingAMutableField` |
| `AGetterReadingWhatCanChange_IsRefusedForAPredicate[3]` | `StablePureGetterTests.GetterCallingALocalReadonlyMethodReadingAMutableField` |
| `AGetterReadingWhatCanChange_IsRefusedForAPredicate[4]` | `StablePureGetterTests.GetterAddingAMutableStatic` |
| `AGetterReadingWhatCanChange_IsRefusedForAPredicate[5]` | `StablePureGetterTests.GetterCallingAMethodReadingAMutableStatic` |

### PurityInferenceTests

| Original case | Current case |
| --- | --- |
| `AHelperWhoseBodyKeepsPurity_IsCallableFromADeclaredPureMember[1]` | `PurityInferenceTests.HelperReadingAReadonlyStatic` |
| `AHelperWhoseBodyKeepsPurity_IsCallableFromADeclaredPureMember[2]` | `PurityInferenceTests.HelperWritingAnArrayItAllocated` |
| `AHelperWhoseBodyKeepsPurity_IsCallableFromADeclaredPureMember[3]` | `PurityInferenceTests.HelperCallingAPureHelper` |
| `AHelperWhoseBodyBreaksPurity_IsRefusedAtTheCallerNamingIt[1]` | `PurityInferenceTests.HelperReadingAMutableStatic` |
| `AHelperWhoseBodyBreaksPurity_IsRefusedAtTheCallerNamingIt[2]` | `PurityInferenceTests.HelperWritingAStatic` |
| `AHelperWhoseBodyBreaksPurity_IsRefusedAtTheCallerNamingIt[3]` | `PurityInferenceTests.HelperCallingAnImpureHelper` |
| `AnAutoGetter_IsPureOverStableStorageAndLocalReadonlyOverMutable[1]` | `PurityInferenceTests.AutoGetterOverStableStorageReadThroughAnExternalReceiver` |
| `AnAutoGetter_IsPureOverStableStorageAndLocalReadonlyOverMutable[2]` | `PurityInferenceTests.AutoGetterOverMutableStorageReadThroughAFrozenInput` |
| `AnAutoGetter_IsPureOverStableStorageAndLocalReadonlyOverMutable[3]` | `PurityInferenceTests.AutoGetterOverMutableStorageReadThroughAFreshLocal` |
| `AnAutoGetter_IsPureOverStableStorageAndLocalReadonlyOverMutable[4]` | `PurityInferenceTests.AutoGetterOverMutableStorageSetAndReadThroughAnOwnedLocal` |

### PureFunctionConversionTests

| Original case | Current case |
| --- | --- |
| `ALambdaThatKeepsPurity_ConvertsToAPureFunctionType[1]` | `PureFunctionConversionTests.LambdaAddingOneToItsParameter` |
| `ALambdaThatKeepsPurity_ConvertsToAPureFunctionType[2]` | `PureFunctionConversionTests.LambdaReadingAReadonlyStatic` |
| `ALambdaThatKeepsPurity_ConvertsToAPureFunctionType[3]` | `PureFunctionConversionTests.PureLambdaAddingOneToItsParameter` |
| `ALambdaThatKeepsPurity_ConvertsToAPureFunctionType[4]` | `PureFunctionConversionTests.LambdaWritingAnArrayItAllocated` |
| `ALambdaThatKeepsPurity_ConvertsToAPureFunctionType[5]` | `PureFunctionConversionTests.LambdaPassedToAPureFunctionParameter` |
| `ALambdaThatWrites_IsRefusedAtTheOperationInItsBody[1]` | `PureFunctionConversionTests.LambdaWritingAStatic` |
| `ALambdaThatWrites_IsRefusedAtTheOperationInItsBody[2]` | `PureFunctionConversionTests.PureLambdaWritingAStatic` |
| `ALambdaThatWrites_IsRefusedAtTheOperationInItsBody[3]` | `PureFunctionConversionTests.LambdaPassedToAPureFunctionParameterWritingAStatic` |
| `ALambdaThatReadsAMutableStatic_IsRefused[1]` | `PureFunctionConversionTests.LambdaReadingAMutableStatic` |
| `ALambdaThatReadsAMutableStatic_IsRefused[2]` | `PureFunctionConversionTests.PureLambdaReadingAMutableStatic` |
| `ALambdaCapturingALocalNothingReassigns_IsAdmitted[1]` | `PureFunctionConversionTests.LambdaCapturingAReadonlyLocal` |
| `ALambdaCapturingALocalNothingReassigns_IsAdmitted[2]` | `PureFunctionConversionTests.LambdaCapturingALocalNothingReassigns` |
| `ALambdaCapturingALocalNothingReassigns_IsAdmitted[3]` | `PureFunctionConversionTests.PureLambdaCapturingAReadonlyLocal` |
| `ALambdaCapturingAReassignedLocal_IsRefusedAsAMutableRead[1]` | `PureFunctionConversionTests.LambdaCapturingALocalReassignedBeforeTheCapture` |
| `ALambdaCapturingAReassignedLocal_IsRefusedAsAMutableRead[2]` | `PureFunctionConversionTests.LambdaCapturingALocalReassignedAfterTheCapture` |
| `AMethodGroupOfAPureMethod_ConvertsToAPureFunctionType[1]` | `PureFunctionConversionTests.MethodGroupOfADeclaredPureMethod` |
| `AMethodGroupOfAPureMethod_ConvertsToAPureFunctionType[2]` | `PureFunctionConversionTests.MethodGroupOfAnInferredPureMethod` |
| `AMethodGroupOfAPureMethod_ConvertsToAPureFunctionType[3]` | `PureFunctionConversionTests.MethodGroupPassedToAPureFunctionParameter` |
| `AMethodGroupOfAnImpureMethod_IsRefused[1]` | `PureFunctionConversionTests.MethodGroupOfAnImpureMethod` |
| `AMethodGroupOfAnImpureMethod_IsRefused[2]` | `PureFunctionConversionTests.MethodGroupOfAnImpureMethodPassedToAPureFunctionParameter` |

### PurityContractTests

| Original case | Current case |
| --- | --- |
| `AnImplementationThatBreaksTheAbstractsPromise_IsRefusedNamingTheMember[1]` | `PurityContractTests.PureSlotAnsweredByAMethodReadingAMutableStatic` |
| `AnImplementationThatBreaksTheAbstractsPromise_IsRefusedNamingTheMember[2]` | `PurityContractTests.PureSlotAnsweredByAReadonlyMethodReadingAMutableStatic` |
| `AnImplementationThatBreaksTheAbstractsPromise_IsRefusedNamingTheMember[3]` | `PurityContractTests.LocalSlotAnsweredByAMethodWritingAStatic` |
| `AnImplementationThatKeepsTheAbstractsPromise_IsAdmittedWhateverItDeclares[1]` | `PurityContractTests.PureSlotAnsweredByAnUnmarkedMethodReturningALiteral` |
| `AnImplementationThatKeepsTheAbstractsPromise_IsAdmittedWhateverItDeclares[2]` | `PurityContractTests.PureSlotAnsweredByAPureMethodReadingAReadonlyStatic` |
| `AnImplementationThatKeepsTheAbstractsPromise_IsAdmittedWhateverItDeclares[3]` | `PurityContractTests.LocalSlotAnsweredByAMethodWritingItsOwnField` |
| `AnImplementationThatKeepsTheAbstractsPromise_IsAdmittedWhateverItDeclares[4]` | `PurityContractTests.LocalSlotAnsweredByAPureMethodWithAnEmptyBody` |
| `ARuntimeTestAgainstAPureFunctionType_IsRefusedAsUntestable[1]` | `PurityContractTests.PlainFunctionInAnObjectTestedForAPureFunctionType` |
| `ARuntimeTestAgainstAPureFunctionType_IsRefusedAsUntestable[2]` | `PurityContractTests.PlainFunctionInAnObjectConvertedAsAPureFunctionType` |

### PuritySiteTests

| Original case | Current case |
| --- | --- |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[1]` | `PuritySiteTests.PureMethodWritesAStatic` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[2]` | `PuritySiteTests.PureMethodCallsAnUnmarkedMethod` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[3]` | `PuritySiteTests.PureMethodStoresAFrozenReference` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[4]` | `PuritySiteTests.PureLambdaWritesACapturedLocal` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[5]` | `PuritySiteTests.FrozenMethodGroupToPureFunc` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[6]` | `PuritySiteTests.PureMethodHoldsALinearWithAnImpureDrop` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[7]` | `PuritySiteTests.PureConstructorChainsToAnUnmarkedOne` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[8]` | `PuritySiteTests.GenericTypeTestInstantiatedWithAPureFunctionType` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[9]` | `PuritySiteTests.PureAbstractMemberImplementedImpurely` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[10]` | `PuritySiteTests.OwnedSlotAnsweredByAnUnownedReturn` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[11]` | `PuritySiteTests.DefaultEntryNotConsistent` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[12]` | `PuritySiteTests.ReadonlyMethodReadsAMutableGetterInAPropertyPattern` |
| `RefusalPointsAtTheOperationDeclarationClosingConformerEntryOrSubpattern[13]` | `PuritySiteTests.StaticInitializerLambdaConvertingToAPureFunctionType` |

### CountedReadRuleTests

| Original case | Current case |
| --- | --- |
| `TheSliceCallIsJudgedAsTheCallItIs[1]` | `CountedReadRuleTests.PureMethodSlicesThroughAnImpureSlice` |
| `TheSliceCallIsJudgedAsTheCallItIs[2]` | `CountedReadRuleTests.PureMethodSlicesThroughAnImpureCount` |
| `TheSliceCallIsJudgedAsTheCallItIs[3]` | `CountedReadRuleTests.PureMethodMatchesASliceThroughAnImpureSlice` |
| `TheSliceCallIsJudgedAsTheCallItIs[4]` | `CountedReadRuleTests.ReadonlyMethodSlicesThroughAMutableSlice` |
| `TheSliceCallIsJudgedAsTheCallItIs[5]` | `CountedReadRuleTests.ReadonlyMethodMatchesASliceThroughAMutableSlice` |
| `TheSliceCallIsJudgedAsTheCallItIs[6]` | `CountedReadRuleTests.ReadonlyParameterSlicedThroughAMutableSlice` |
| `ASliceWhoseMembersKeepThePromiseIsAdmitted[1]` | `CountedReadRuleTests.PureMethodSlicesThroughAPureSlice` |
| `ASliceWhoseMembersKeepThePromiseIsAdmitted[2]` | `CountedReadRuleTests.ReadonlyMethodSlicesThroughAReadonlySlice` |

### PurityPatternReadTests

| Original case | Current case |
| --- | --- |
| `ACountedListPatternJudgesItsSliceAgainstTheScrutinee[1]` | `PurityPatternReadTests.CountedListPatternSlicesThroughAnImpureSliceMethod` |
| `ACountedListPatternJudgesItsSliceAgainstTheScrutinee[2]` | `PurityPatternReadTests.CountedListPatternSlicesThroughAnImpureRangeIndexer` |
| `TheBackingFieldOfAPropertyWithNoSetterOrAnInitIsStable[1]` | `PurityPatternReadTests.PureGetterReadsTheBackingFieldOfAGetOnlyProperty` |
| `TheBackingFieldOfAPropertyWithNoSetterOrAnInitIsStable[2]` | `PurityPatternReadTests.PureGetterReadsTheBackingFieldOfAnInitOnlyProperty` |
| `TheBackingFieldOfAPropertyWithNoSetterOrAnInitIsStable[3]` | `PurityPatternReadTests.PureGetterReadsTheBackingFieldOfASettableProperty` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[1]` | `PurityPatternReadTests.Allocation` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[2]` | `PurityPatternReadTests.BareStaticField` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[3]` | `PurityPatternReadTests.BareStaticProperty` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[4]` | `PurityPatternReadTests.UnaryOperator` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[5]` | `PurityPatternReadTests.ExplicitConversion` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[6]` | `PurityPatternReadTests.BinaryOperator` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[7]` | `PurityPatternReadTests.ImplicitConversion` |
| `ARefusedStaticInitializerNamesTheOperationThatRunsIt[8]` | `PurityPatternReadTests.EnumLookupCast` |
| `ATypeFormatsByTypeWhenWhatItHoldsDoes[1]` | `PurityPatternReadTests.NamedTupleOfAnIntAndAString` |
| `ATypeFormatsByTypeWhenWhatItHoldsDoes[2]` | `PurityPatternReadTests.NamedTupleOfAnIntAndAClrType` |
| `ATypeFormatsByTypeWhenWhatItHoldsDoes[3]` | `PurityPatternReadTests.AliasOfAnEnum` |
| `ATypeFormatsByTypeWhenWhatItHoldsDoes[4]` | `PurityPatternReadTests.AliasOfAClrType` |
| `ATypeFormatsByTypeWhenWhatItHoldsDoes[5]` | `PurityPatternReadTests.Enum` |
| `ATypeFormatsByTypeWhenWhatItHoldsDoes[6]` | `PurityPatternReadTests.Newtype` |
| `ATypeFormatsByTypeWhenWhatItHoldsDoes[7]` | `PurityPatternReadTests.FunctionType` |

### PuritySoundnessTests

| Original case | Current case |
| --- | --- |
| `APureLambdaCapturingAStructWhoseFieldIsAssigned_IsRefused[1]` | `PuritySoundnessTests.PureLambdaCapturesAStructAssignedAfterTheCapture` |
| `APureLambdaCapturingAStructWhoseFieldIsAssigned_IsRefused[2]` | `PuritySoundnessTests.PureLambdaCapturesAStructAssignedBeforeTheCapture` |

### PurityRefusalTests

| Original case | Current case |
| --- | --- |
| `RefusedFragmentKeepsItsDiagnostic[1]` | `PurityRefusalTests.AbstractAutoGetterAnsweredByAnImpureImplementation` |
| `RefusedFragmentKeepsItsDiagnostic[2]` | `PurityRefusalTests.AbstractDefaultBodyReplacedByAnImpureImplementation` |
| `RefusedFragmentKeepsItsDiagnostic[3]` | `PurityRefusalTests.AbstractPureIndexerImplementedImpurely` |
| `RefusedFragmentKeepsItsDiagnostic[4]` | `PurityRefusalTests.ClrDelegateToPureFunc` |
| `RefusedFragmentKeepsItsDiagnostic[5]` | `PurityRefusalTests.ConstructorAssignsAnotherInstancesReadonlyField` |
| `RefusedFragmentKeepsItsDiagnostic[6]` | `PurityRefusalTests.ConstructorOfAnotherTypeAssignsAReadonlyField` |
| `RefusedFragmentKeepsItsDiagnostic[7]` | `PurityRefusalTests.DefaultEntryNotConsistent` |
| `RefusedFragmentKeepsItsDiagnostic[8]` | `PurityRefusalTests.DefaultInitializerNotConsistent` |
| `RefusedFragmentKeepsItsDiagnostic[9]` | `PurityRefusalTests.FrozenMethodGroupToPureFunc` |
| `RefusedFragmentKeepsItsDiagnostic[10]` | `PurityRefusalTests.GenericTypeTestInstantiatedWithAPureFunctionType` |
| `RefusedFragmentKeepsItsDiagnostic[11]` | `PurityRefusalTests.ImplicitCloneOfAFrozenInputThroughAnImpureClone` |
| `RefusedFragmentKeepsItsDiagnostic[12]` | `PurityRefusalTests.ImpureMethodGroupToPureFunc` |
| `RefusedFragmentKeepsItsDiagnostic[13]` | `PurityRefusalTests.LocalAbstractMemberImplementedImpurely` |
| `RefusedFragmentKeepsItsDiagnostic[14]` | `PurityRefusalTests.LocalMethodReadsThroughAnArgument` |
| `RefusedFragmentKeepsItsDiagnostic[15]` | `PurityRefusalTests.LocalReadonlyMethodWritesItsInstance` |
| `RefusedFragmentKeepsItsDiagnostic[16]` | `PurityRefusalTests.LocalTypeMemberReadsAnArgument` |
| `RefusedFragmentKeepsItsDiagnostic[17]` | `PurityRefusalTests.OwnedReturnOfThis` |
| `RefusedFragmentKeepsItsDiagnostic[18]` | `PurityRefusalTests.OwnedSlotAnsweredByAnUnownedReturn` |
| `RefusedFragmentKeepsItsDiagnostic[19]` | `PurityRefusalTests.PlainFuncToPureFunc` |
| `RefusedFragmentKeepsItsDiagnostic[20]` | `PurityRefusalTests.PureAbstractMemberImplementedImpurely` |
| `RefusedFragmentKeepsItsDiagnostic[21]` | `PurityRefusalTests.PureConstructorChainsToAnUnmarkedOne` |
| `RefusedFragmentKeepsItsDiagnostic[22]` | `PurityRefusalTests.PureFunctionTypeTestedAtRuntime` |
| `RefusedFragmentKeepsItsDiagnostic[23]` | `PurityRefusalTests.PureLambdaWritesACapturedLocal` |
| `RefusedFragmentKeepsItsDiagnostic[24]` | `PurityRefusalTests.PureMethodAllocatesThroughAnImplicitConstructorWithAnImpureInitializer` |
| `RefusedFragmentKeepsItsDiagnostic[25]` | `PurityRefusalTests.PureMethodAwaitsAnImpureCall` |
| `RefusedFragmentKeepsItsDiagnostic[26]` | `PurityRefusalTests.PureMethodCallsAnImpureConversion` |
| `RefusedFragmentKeepsItsDiagnostic[27]` | `PurityRefusalTests.PureMethodCallsAnImpureOperator` |
| `RefusedFragmentKeepsItsDiagnostic[28]` | `PurityRefusalTests.PureMethodCallsAnUnmarkedMethod` |
| `RefusedFragmentKeepsItsDiagnostic[29]` | `PurityRefusalTests.PureMethodCallsConsole` |
| `RefusedFragmentKeepsItsDiagnostic[30]` | `PurityRefusalTests.PureMethodHoldsALinearWithAnImpureDrop` |
| `RefusedFragmentKeepsItsDiagnostic[31]` | `PurityRefusalTests.PureMethodInvokesAPlainFunctionValue` |
| `RefusedFragmentKeepsItsDiagnostic[32]` | `PurityRefusalTests.PureMethodIteratesAnImpureCollection` |
| `RefusedFragmentKeepsItsDiagnostic[33]` | `PurityRefusalTests.PureMethodLaundersAWriteThroughNestedLambdas` |
| `RefusedFragmentKeepsItsDiagnostic[34]` | `PurityRefusalTests.PureMethodReadsAMutableField` |
| `RefusedFragmentKeepsItsDiagnostic[35]` | `PurityRefusalTests.PureMethodReadsASpanParameter` |
| `RefusedFragmentKeepsItsDiagnostic[36]` | `PurityRefusalTests.PureMethodReadsAnImpureIndexer` |
| `RefusedFragmentKeepsItsDiagnostic[37]` | `PurityRefusalTests.PureMethodReadsTheCountOfAnUnrestrictedList` |
| `RefusedFragmentKeepsItsDiagnostic[38]` | `PurityRefusalTests.PureMethodRunsAnAsyncBlock` |
| `RefusedFragmentKeepsItsDiagnostic[39]` | `PurityRefusalTests.PureMethodStoresAFrozenReference` |
| `RefusedFragmentKeepsItsDiagnostic[40]` | `PurityRefusalTests.PureMethodWritesASpanParameter` |
| `RefusedFragmentKeepsItsDiagnostic[41]` | `PurityRefusalTests.PureMethodWritesAStatic` |
| `RefusedFragmentKeepsItsDiagnostic[42]` | `PurityRefusalTests.PureMethodWritesAnElementOfAFrozenList` |
| `RefusedFragmentKeepsItsDiagnostic[43]` | `PurityRefusalTests.PureTypeMemberWrites` |
| `RefusedFragmentKeepsItsDiagnostic[44]` | `PurityRefusalTests.ReadonlyFieldPassedByRef` |
| `RefusedFragmentKeepsItsDiagnostic[45]` | `PurityRefusalTests.ReadonlyMethodCallsAMutableConversionOperator` |
| `RefusedFragmentKeepsItsDiagnostic[46]` | `PurityRefusalTests.ReadonlyMethodIteratesAnImpureCollection` |
| `RefusedFragmentKeepsItsDiagnostic[47]` | `PurityRefusalTests.ReadonlyMethodReadsAMutableGetterInAPropertyPattern` |
| `RefusedFragmentKeepsItsDiagnostic[48]` | `PurityRefusalTests.ReadonlyMethodRunsAMutableSetterThroughAnObjectInitializer` |
| `RefusedFragmentKeepsItsDiagnostic[49]` | `PurityRefusalTests.ReadonlyMethodWritesAnElementOfAnArrayParameter` |
| `RefusedFragmentKeepsItsDiagnostic[50]` | `PurityRefusalTests.ReadonlyMethodWritesThroughARefParameter` |
| `RefusedFragmentKeepsItsDiagnostic[51]` | `PurityRefusalTests.ReadonlyTypeSettablePropertyReadThroughAnUnrestrictedReference` |
| `RefusedFragmentKeepsItsDiagnostic[52]` | `PurityRefusalTests.StaticInitializerLambdaConvertingToAPureFunctionType` |
| `RefusedFragmentKeepsItsDiagnostic[53]` | `PurityRefusalTests.StructLocalMemberWritesThroughAnOwnedFieldOfACopy` |
