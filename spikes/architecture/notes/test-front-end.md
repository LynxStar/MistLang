# MIST-4679 · Rule inputs in tests

The old flow and refinement fixtures invoked `ProgramModelProbe` for 273
cases. Their replacements construct the bound values, storage, bodies and
selected members that each analyzer reads. In particular, `DefiniteAssignmentAnalyzer`
receives bound statements, `Stampability.WhyNotStampable` receives element
types, `StampabilityAnalyzer` receives allocation nodes, and
`RefinementAnalyzer` receives the bound targets and expressions for proof.
`RefinementDecision.Satisfies` owns the scalar and literal checks.

`ClosingQualifierParseTests` previously ran the lexer and parser 25 times
for 20 Tier 1 cases. Thirteen Tier 2 cases project hand-built method and
property nodes through the printer. Four Tier 4 cases retain five parses in
total for the token-to-tree distinction and the print-to-parse round trip.
The separate Tier 4 `SequenceLengthBindingBoundaryTests` binds a hand-built
array literal and hands that bound expression to the refinement rule. A
three-element literal admits position 2 and reports MIST0274 for position 3.
The analyzer cannot recover that contract from a made-up length in this check.

| Effective tier | Old runner cases | Replacement runner cases |
| --- | ---: | ---: |
| Unclassified | 273 | 0 |
| 1 | 20 | 18 |
| 2 | 0 | 155 |
| 4 | 0 | 5 |
| **Total** | **293** | **178** |

Several old snippets asserted the same rule input through different surrounding
code. The map below records each old theory row in declaration order at
`4baf0dbe8`. A fact has row 1. Each destination names the replacement check
or the existing focused check that still owns the assertion. Where a row
exercised multiple decisions, the destinations give their individual checks.

## Flow cases

| Old method | Rows | Check now |
| --- | --- | --- |
| `ALocalAssignedOnEveryPathToItsRead_IsAdmitted` | 1 | `FlowDecisionTests.AProducedLocalIsAssignedAtDeclarationAndAnUnresolvedReadHasNoLocalSlot` |
| | 2, 8 | `FlowDecisionTests.ACopyReadsTheFirstLocalAfterAssignmentAndAssignsTheSecond` |
| | 3–5 | `FlowDecisionTests.AReadOnlyNeedsAssignmentOnPathsThatReachIt`, with neither, the second, or the first branch returning |
| | 6, 11 | `FlowDecisionTests.ALoopReadCanUseAssignmentOnTheCurrentIterationOrAtBreak`, exits and body-local rows respectively |
| | 7, 12, 16 | `FlowDecisionTests.ABindingIsAssignedOnTheSuccessfulPatternPath`, copy, direct and short-circuit rows respectively |
| | 9, 10, 18 | `FlowDecisionTests.NestedBodiesCanReadAssignedCapturesOrAssignBeforeReading`, lambda capture, async capture and nested write respectively |
| | 13–15 | `FlowDecisionTests.IntroducedForeachAndForVariablesAndDeconstructionTargetsAreAssigned`, at the corresponding introducer |
| | 17 | `StructAssignmentAdmissionTests.SubtreeWritesAssignLeavesAndAllLeavesAssignTheSubtree`, direct point |
| | 19 | `FlowDecisionTests.AConstantReturnMakesTheFollowingReadUnreachable` |
| `WritingOneStructFieldDoesNotAssignItsSibling` | 1 | `StructAssignmentAdmissionTests.MissingSiblingStorageIsReportedOnceAcrossReadForms`, direct field first, MIST0220 |
| `AStructFieldAssignedOnEveryPathToItsRead_IsAdmitted` | 1–3, 5–7 | `StructAssignmentAdmissionTests.SubtreeWritesAssignLeavesAndAllLeavesAssignTheSubtree`, direct leaf, update, whole copy, whole write, argument, and local-function return |
| | 4 | `StructAssignmentAdmissionTests.ConstructedStorageAndAnEmptyStructAreReadableAsValues`, whole initialization and leaf read |
| | 8, 11–15 | `StructAssignmentAdmissionTests.AFieldReadRequiresAssignmentOnItsOwnReachablePaths`, branches, return, breaks, preserved before loop, breaks and declared in loop respectively |
| | 9, 10, 17–22 | `StructAssignmentAdmissionTests.SubtreeWritesAssignLeavesAndAllLeavesAssignTheSubtree`, branch leaf and whole writes for points and nested points, followed by reads of the leaf, subtree or whole local |
| | 16 | `StructAssignmentAdmissionTests.TwoInstancesHaveIndependentFieldState` |
| | 23, 24, 29 | `StructAssignmentAdmissionTests.LambdaAndAsyncCanReadTheAssignedLeafWithoutItsSiblings`, direct lambda, nested lambda and async respectively |
| | 25–28 | `StructAssignmentAdmissionTests.LocalFunctionEntranceReadsOnlyTheCapturedPath`, direct, delegate, forward and nested rows respectively |
| `RelevantStructStorageIsAssigned` | 1–6, 9 | `StructAssignmentAdmissionTests.ConstructedInheritedReferenceAndStaticStorageUseTheirActualLayout`, reference, constructed point leaf and whole, constructed int, inherited whole and leaf, and excluded static field |
| | 7, 8, 10 | `StructAssignmentAdmissionTests.ConstructedStorageAndAnEmptyStructAreReadableAsValues`, auto-property, initialized field and empty value respectively |
| `AnUnassignedStructFieldIsReportedOnce` | 1–3 | `StructAssignmentAdmissionTests.MissingSiblingStorageIsReportedOnceAcrossReadForms`, direct field, nested field and whole first respectively |
| | 4 | `StructAssignmentAdmissionTests.LocalFunctionEntranceReadsOnlyTheCapturedPath`, repeated direct use with an unassigned captured leaf |
| `AConstructorClassicAdmits_IsAdmitted` | 1–6, 10, 17, 22 | `ConstructorAssignmentAdmissionTests.InstanceStorageIsOwedAtExitAndExplicitReadsUseTheCurrentPolicy`, bare read, instance call, this value, lambda, both branches, explicit write, this chain, early return and explicit write respectively |
| | 7–9, 11, 13–16 | `ConstructorAssignmentAdmissionTests.StorageDefaultsAndComputedGettersCanBeReadInTheConstructor`, scalar defaults, initialized field, inherited field, optional field, scalar auto-property, initialized auto-property, assigned auto-property and computed getter |
| | 12 | `ConstructorAssignmentAdmissionTests.InstanceStorageIsOwedAtExitAndExplicitReadsUseTheCurrentPolicy`, explicit constructor write. A later ordinary member has no constructor exit obligation. |
| | 18 | `ConstructorStorageAssignmentTests.AFieldInheritedWithoutADefault_IsOwedByTheConstructorOverABaseThatDeclaresNone`, the base with no constructor leaves the obligation to an explicit derived constructor. The old row had no constructor body for the rule to judge. |
| | 19 | `ConstructorAssignmentAdmissionTests.ReferenceStorageInAStructCanBeAssignedAfterAnUnrelatedStep` |
| | 20, 21 | `ConstructorStorageAssignmentTests.AFieldOfAnOpenType_IsOwedUnlessItsConstraintPromisesADefault`, default with no write and pack assigned on every branch |
| `AnElementTypeThatStamps_IsAdmitted` | 1–9 | `StampabilityAdmissionTests.AStampableElementHasNoReasonForRefusal`, Int32, Boolean, Char, Point, Nested, Index, Int32, Point and Nested. Both bare allocation forms read the same element judgment. |
| | 10, 11 | `StampabilityAdmissionTests.PopulatedArraysAndUnresolvedElementTypesOweNoStampabilityProof`, array literal and factory construction |
| `AFindingIsReportedOnce` | 1, 2 | `FlowDecisionTests.RepeatedReadsOfAnUnassignedLocalReportOnce`, straight-line and partially assigned branch |
| | 3 | `StampabilityAdmissionTests.OneAllocationGetsOneFindingEvenWhenItsValueIsReadAgain` |
| `AValueThatAlreadyFailed_IsNotReportedAgain` | 1 | `FlowDecisionTests.AProducedLocalIsAssignedAtDeclarationAndAnUnresolvedReadHasNoLocalSlot` |
| | 2 | `StampabilityAdmissionTests.PopulatedArraysAndUnresolvedElementTypesOweNoStampabilityProof`, unresolved element |

## Refinement cases

| Old method | Rows | Check now |
| --- | --- | --- |
| `AValueThatSatisfiesTheRefinement_IsAdmitted` | 1, 2 | `RefinementLiteralAdmissionTests.TheInclusiveLowerLimitAdmitsItsEndpointAndGreaterValues`, 18 and 65 |
| | 3–9 | `RefinementLiteralAdmissionTests.AScalarCanSatisfyACompoundOrConvertedRequirement`, percent endpoints, disjunction, negation, character, boolean, convertible byte, and two union alternatives |
| | 10–15 | `RefinementDecisionTests.ADeclaredSubsetOrAnExactLocalMeetsTheTarget`, same type, stronger type, bounded subset, base, refined call result and exact local |
| `ANarrowingTheFlowEstablishes_IsAdmitted` | 1–4 | `RefinementDecisionTests.EitherOperandOfAComparisonCanSupplyTheLowerBound`, same operator and bound per row |
| | 5, 6 | `RefinementDecisionTests.AComparisonOrATypePatternProvesThePassingValue` |
| | 7, 13 | `RefinementDecisionTests.AnEarlyReturnAndANegatedGuardBothExcludeTheFailedComparison` |
| | 8–10 | `RefinementDecisionTests.ConjunctionsInAnExpressionPatternOrNestedBranchesNarrowBothEnds` |
| | 11, 12 | `RefinementDecisionTests.AlternativeGuardsAndLoopReentryPreserveTheRequiredLowerBound` |
| `AnIndexTheFlowProves_IsAdmitted` | 1, 11, 12, 16, 17 | `RefinementIndexAdmissionTests.IntrinsicReadOrWriteUsesTheAllocationLength`, first/last, from-end endpoints, from-end write, array write and span write |
| | 2, 3, 24 | `RefinementIndexAdmissionTests.ALoopInductionVariableStaysInsideItsBounds`, literal and receiver-length bounds. The literal-backed receiver is checked at the binding seam. |
| | 4 | `RefinementIndexAdmissionTests.ADescendingLoopCanIndexDownToZero` |
| | 5, 7, 10, 13, 15, 25 | `RefinementIndexAdmissionTests.ListLiteralRefinedIndexAndSizedCallSupplyDifferentSourcesOfBounds`, literal first, digit interval, from-end literal, from-end local, literal last, and sized return. `SequenceLengthBindingBoundaryTests.ArrayLiteralLengthReachesTheIndexRuleThroughItsBoundType` proves the literal handoff. |
| | 6 | `RefinementIndexAdmissionTests.ALoopInductionVariableStaysInsideItsBounds` and `NestedAndShortCircuitGuardsCanProveAnIndexReadAndWrite` for the two callee bodies. `CaptureClosingOverloadDecisionTests.ASizedArrayForAnUnsizedOneOnlyErasesItsLengthAndOwesNoProof` covers passing the sized array to an unsized parameter. |
| | 8, 9 | `RefinementMemberAdmissionTests.AUserIndexerReadAndWriteUseItsRecordedParameterPredicate`, literal read/write and the guarded parameter. |
| | 14 | `RefinementMemberAdmissionTests.FromEndUsesTheSelectedCountAndTheSelectedIndexersRequirement`, length 3 and offset 1 |
| | 18, 19 | `RefinementIndexAdmissionTests.SliceExpressionsAndListPatternRemaindersExposeTheirOwnLength`, range slice and list remainder respectively |
| | 20 | `RefinementIndexAdmissionTests.SpanSliceChecksTheStartAgainstTheReceiverAndKeepsItsResultLength` |
| | 21 | `RefinementIndexAdmissionTests.NestedAndShortCircuitGuardsCanProveAnIndexReadAndWrite`, nested read |
| | 22, 23 | `RefinementIndexAdmissionTests.InnerAndOuterLengthsAreAvailableForJaggedIteration`, fixed inner position and nested induction |
| `AnIndexIntoAFieldHeldArrayTheFlowProves_IsAdmitted` | 1–3 | `RefinementIndexAdmissionTests.AFieldBoundWorksForReadWriteAndEitherReceiverForm`, bare and explicit field loop and guard |
| | 4 | `FieldFactRetentionTests.ASymbolicFieldBoundSurvivesOnlyAStepProvenNotToWriteAField`, inferred readonly call |
| | 5, 6 | `RefinementIndexAdmissionTests.AReadonlyFieldKeepsTheGuardAcrossConstructionAndUnrelatedAccessors`, call and construction |
| `AnIndexALengthGuardProves_IsAdmitted` | 1, 2 | `RefinementIndexAdmissionTests.NonemptyLengthProvesTheFirstAndLastPosition`, zero-based first and from-end last |
| | 3, 12–14 | `RefinementIndexAdmissionTests.OnlyThePositionsExcludedByTheEarlyReturnNeedNoProof`, less-than limit, equal to zero, else branch and mirrored equality |
| | 4, 5 | `RefinementIndexAdmissionTests.AMirroredComparisonOfTheLengthProvesTwoZeroBasedReads` and `GreaterLengthProvesAllOffsetsInAFromEndInterval` |
| | 6–8, 10 | `RefinementIndexAdmissionTests.AFieldBoundWorksForReadWriteAndEitherReceiverForm` and `AReadonlyFieldKeepsTheGuardAcrossConstructionAndUnrelatedAccessors`, covering field reads, from-end reads and new allocation after reassignment |
| | 9, 11 | `RefinementIndexAdmissionTests.AReadonlyFieldKeepsTheGuardAcrossConstructionAndUnrelatedAccessors` and `FieldFactRetentionTests.AFieldLengthGuardSurvivesOnlyAStepProvenNotToWriteAField`, readonly call and the getter/setter rows |
| `AnIndexALengthGuardLeavesOpen_IsRefused` | 1, 2 | `RefinementIndexAdmissionTests.OnlyThePositionsExcludedByTheEarlyReturnNeedNoProof`, index 1 after excluding length 0 and index 0 after excluding length 1, both MIST0275 |
| `AnIndexWriteTheFlowProves_IsAdmitted` | 1–4 | `RefinementIndexAdmissionTests.IntrinsicReadOrWriteUsesTheAllocationLength`, `ALoopInductionVariableStaysInsideItsBounds`, `NestedAndShortCircuitGuardsCanProveAnIndexReadAndWrite`, and `RefinementMemberAdmissionTests.AUserIndexerReadAndWriteUseItsRecordedParameterPredicate` for the selected user indexer parameter |
| `AnIndexWriteIntoAFieldHeldArrayTheFlowProves_IsAdmitted` | 1, 2 | `RefinementIndexAdmissionTests.AFieldBoundWorksForReadWriteAndEitherReceiverForm`, loop write and explicit receiver guard write |
| `AnArgumentTheProverDischarges_IsAdmitted` | 1–4, 6–10, 13–15 | `RefinementDecisionTests.ArgumentProofUsesTheClosedTargetAndFlowAtTheCall`, literal, same/stronger type, exact local, ordered guard, matching type, literal/subset, bounded local, forwarded subset, alias plus where, and selected plain or refined target. `ConjunctionsInAnExpressionPatternOrNestedBranchesNarrowBothEnds` and `UnseenWriteFlowTests.OnlyAClosuresWriteToStorageOutsideItEndsAFact` cover the nested bounds and new assignment facts. |
| | 5 | `RefinementDecisionTests.AComparisonOrATypePatternProvesThePassingValue`, type pattern argument |
| | 11, 12, 16 | `RefinementTargetAdmissionTests.ASelectedConstructorOrChainCanDischargeItsArgumentContract`, selected constructor argument and chain argument |
| | 17 | `RefinementDecisionTests.ArgumentProofUsesTheClosedTargetAndFlowAtTheCall` for call proof and `RealImplementationDecisionTests.ASameLooserOrUnconstrainedRealImplementation_IsAdmitted` for matching a parameter contract |
| | 18 | `WhereRefinementFlowTests.ALengthTheWhereProvesIsAdmittedInAMethod` and `WrittenClosingFlowTests.AMethodsWhereCanProveTheOwnersForwardedSlot`, use of a dependent bound and forwarding |
| `AWhereOverATypeParameterTheReceiverClosed_IsProvenAgainstTheArgument` | 1, 4–6 | `RefinementTargetAdmissionTests.AClosedWhereUsesItsNewBaseButKeepsItsDeclarationEvidence`, Int32 and Int64 closed contracts. Explicit and inferred argument syntax both yield the closed parameter. |
| | 2, 3 | `RefinementDecisionTests.ArgumentProofUsesTheClosedTargetAndFlowAtTheCall`, exact local and not-equal guard |
| `AWhereRefusedAtItsDeclaration_IsNotProvenAgainAtTheClosedReceiver` | 1, 2 | `RefinementTargetAdmissionTests.AClosedWhereUsesItsNewBaseButKeepsItsDeclarationEvidence`, declaration failure with Int32 and String closed bases |
| `ACastTheProverDischarges_IsAdmitted` | 1–8 | `RefinementDecisionTests.CastsProveTheRuntimeTargetOrSelectedOperatorInput`, literal, guard, base, stronger type, byte, exact local, union and selected cast operator respectively |
| `AValueAMembersReturnsLift_IsAdmitted` | 1–10 | `RefinementMemberAdmissionTests.AUseCanReadTheRangeLiftedFromTheSelectedMember`, corresponding literal, refined parameter, branch returns, forwarding, nested lambda, getter, indexer, copied getter, widened field and widened byte rows |
| | 11 | `RefinementMemberAdmissionTests.AGetterReturningASizedFieldsLengthSuppliesAnIndexFact` |
| `APositionTheCountProves_IsAdmitted` | 1, 2 | `RefinementMemberAdmissionTests.AFromEndReadUsesTheCountMemberRecordedForThatIndexer` and `FromEndUsesTheSelectedCountAndTheSelectedIndexersRequirement` (length 3, offset 3) |
| | 3–6 | `RefinementMemberAdmissionTests.OnlyTheListPositionsThatCanBeReadOweTheIndexersRequirement`, tail, fixed prefix that cannot match, discard-only pattern, and first plus remainder respectively |
| `APredicateTheBinderUsedToDrop_IsProvenWhereItHolds` | 1 | `RefinementDecisionTests.ADeclaredSubsetOrAnExactLocalMeetsTheTarget`, nested refined base, and `CompoundRefinementBindingTests.ALeadingAndPredicateBindsItsOperandsInWrittenOrder` at binding |
| | 2–5 | `RefinementDecisionTests.ArgumentProofUsesTheClosedTargetAndFlowAtTheCall` and `RefinementTargetAdmissionTests.AClosedWhereUsesItsNewBaseButKeepsItsDeclarationEvidence` for literal, known local, declared refinement, and substituted constraint. `RefinementClosingSubstitutionTests.ARefinementWhosePredicateIsNotBoundYet_ClosesOverTheParametersItsSyntaxCompares` checks the stored predicate across closing. |
| | 6 | `ConstraintClauseTargetTests.AnAdhocClauseOverADependentTypeParameterStashesItsPredicateThere` at declaration binding and `WrittenClosingFlowTests.AMethodsWhereCanProveTheOwnersForwardedSlot` for consuming the contract |
| `AnUnreadablePredicate_IsMetByAValueOfItsOwnType` | 1–3 | `RefinementTargetAdmissionTests.AValueAlreadyOfAnOpaqueRefinementNeedsNoReinterpretation`, type-pattern binding, call/return of a refined value, and int alternative |
| `AMemberBoundReadThroughItsSignature_IsAdmitted` | 1–4 | `RefinementMemberAdmissionTests.FromEndUsesTheSelectedCountAndTheSelectedIndexersRequirement`, `OnlyTheListPositionsThatCanBeReadOweTheIndexersRequirement`, and `TheIndexerAndMethodCanBothReadTheLowerBoundOfAGetterResult` for the fixed and multi-return bound |
| `ALocalEveryWriteToWhichTheFlowSees_KeepsWhatTheFlowLearned` | 1, 3 | `UnseenWriteFlowTests.OnlyAClosuresWriteToStorageOutsideItEndsAFact`, read-only capture and lambda's own local |
| | 2, 4, 5 | `RefinementDecisionTests.CallsAndClosuresThatDoNotWriteALocalPreserveItsValue`, unrelated closure write, by-value call, and readonly ref |
| `AFindingIsReportedPerSite` | 1, 3, 4 | `RefinementDecisionTests.DistinctSitesGetDistinctFindings`, declaration, call and cast, two MIST0271 at separate columns |
| | 2 | `RefinementIndexAdmissionTests.EqualBadPositionsAtDistinctSitesAreBothReported`, two MIST0274 |
| `AValueThatAlreadyFailed_IsNotReportedAgain` | 1–4 | `RefinementDecisionTests.AnIndeterminateOperandDoesNotRequireRefinementOrIndexProof`, declaration, index, invocation and cast |
| `AValueAssignabilityRefuses_IsLeftToAssignability` | 1 | `RefinementTargetAdmissionTests.ACharRefinementDoesNotRejudgeAnIntThatCannotConvertToChar` |
| | 2–13 | `RefinementTargetAdmissionTests.AnIncompatibleBaseConversionOwesNoRefinementProof`, declaration, assignment, union, named argument, where argument, symbolic where argument, parameter reassignment, return, construction, chain, index and symbolic index respectively |
| `AnIndexIsHeldOnlyToThePredicateOfTheIndexerItSelects` | 1 | `RefinementMemberAdmissionTests.AnIndexOwesOnlyTheSelectedOverloadsContract` |

## Qualifier cases

| Old method | Rows | Check now |
| --- | --- | --- |
| `AQualifiedMethodNamesItsClosingAndKeepsItsName` | 1–7 | `MethodProjectionPutsTheClosingBeforeTheMemberName` and `SourceToMethodAstDistinguishesQualifiersFromTypeAndMethodArguments`, same seven qualifiers and names |
| `AQualifiedBlockPropertyNamesItsClosing` | 1, 2 | `PropertyProjectionUsesTheClosingForEitherBodyForm` and `SourceToPropertyAstDistinguishesTheClosingFromThePropertyType`, bare Count and generic Label |
| `AQualifiedExpressionPropertyNamesItsClosing` | 1 | The same two checks for dependent Count with an expression body |
| `AnUnqualifiedMemberHasNoClosing` | 1–5 | `SourceToUnqualifiedMemberAstKeepsOrdinaryGenericAndDottedReturnTypes`, all five signatures, with unqualified projection controls in both printer tests |
| `PrintingAQualifiedMemberAndParsingItBackIsTheSameTree` | 1–5 | `QualifiedMemberSyntaxSurvivesThePrintToParserBoundary`, original five members combined into one class, tree shape and qualifier data on both parses |

## The other probe classes

The survey listed 17 direct subclasses. The two changed here account for 273
cases. The remaining 15 classes still reach the same lexer/parser/model helper
for single-stage assertions. The numbers are the survey's row counts. Mixed
classes can also contain genuine handoff checks, so these are class-level
observations. Their tests are outside this task.

| Classes | What they currently ask the probe for |
| --- | --- |
| `AccessorDecisionTests` (25), `CastDecisionTests` (23), `OperatorDecisionTests` (27) | Accessor use, casts and operator decisions |
| `ConformanceDecisionTests` (16), `DeclarationShapeDecisionTests` (146) | Conformance, declaration diagnostics and related provenance |
| `ExhaustivenessDecisionTests` (19), `PatternDecisionTests` (30) | Pattern completeness, reachability and refusals |
| `FlowGraphTests` (15), `InequalityGuardDecisionTests` (21), `ReadonlyContextDecisionTests` (13) | Flow graph, narrowing and readonly rules |
| `LiteralPredicateDecisionTests` (81), `LocalFunctionDecisionTests` (28), `NewtypeConversionDecisionTests` (67) | Literal proof, local function decisions and newtype conversion |
| `ParamsLambdaBindingTests` (2), `PurityBindingRefusalTests` (5) | Bound lambda target and binding refusals |

## Scope

There are no compiler changes, new fields or settable properties in compiler
source, changes to diagnostic text, or correction programs in this task.
Fixture state added by these tests is initialized at declaration, construction
or object initialization. Each constructed member or syntax record is local
to its case. No thread-static, thread-local or async-local fields were found
under `Source/Mist`.

## Program comparison

The built .NET 10 CLI ran 125 sample projects, 293 staged programs, 39 staged
fact programs, and 13 architecture programs before and after the test changes
on the original base. Libraries used `mist build`, the Testing sample used
`mist test`, and executables used `mist run`. Both passes produced the same
exit codes (388 zero, 80 one, one seven, and one 134) and stderr. All captured
stdout matched after substituting the scratch output path and the restore time
printed by `samples/Testing`. The two `AllFeaturesV2` stdout captures matched
`samples/__baselines__/AllFeaturesV2.out` byte for byte. Rebasing preserved
concurrent production changes through the delivery parent.

## For the owner

No open questions.
