# What the spikes prove and how the sample record changed

Audited `main` at `a5bcd8bc25e348b19d7da10531ef6c9539214c61` for MIST-4734. Method from `spikes/architecture/AUDIT.md` at `6addb8eaa`.

**The two checks that matter most for sample integrity** are the query substitution in `48c1338b1` and the full Razor rollback in `bd904e377`. Both change what a passing suite can prove. I found no unexplained example of an unchanged calculation being silently given a worse expected value. I did find old expectations replaced without an owner or spec citation. Part 2 puts those cases first and explains the expected results independently. A ticket number by itself does not establish approval.

[Program results](#part-1-program-audit) · [Sample plan](#counts-and-sample-plan) · [Sample history](#part-2-sample-history) · [For the owner](#for-the-owner)

## Part 1. Program audit

### Execution and reading

I initialized the pinned Storm generator, built `Source/Mist.CLI` once with SDK 11.0.101 (zero errors and warnings), and built the four receiver projects’ shared WaitReceiver fixture as described in `facts/CALLS.md` with SDK 10.0.113 and the 10.0.13 reference pack. I used the same Debug net10.0/osx-arm64 mist executable sequentially with `--quiet`, `build` on the seven library manifests and `run` on the 142 others. The three manifest-only projects fail before source loading. Top-level statements count as executable inputs.

The 95 refusals exited 1 with empty stdout. All 54 programs that reached the runtime initially exited 150 because generated projects requested Microsoft.NETCore.App 10.0.16 and the host had 10.0.13 and 11.0.1. I repeated those runs sequentially with `DOTNET_ROLL_FORWARD=Major`. All 54 exited 0 with empty stderr. The outputs below therefore establish execution on .NET 11, with no claim about running on 10.0.16. Slashes separate stdout lines. “Silent” means an empty stream. Diagnostic counts include repeated sites.

I read project sources, the architecture notes and staged facts surveys, sample sources and their bank, and the named tests and tier metadata. I did not run the tests, the sample suite, historical compilers or historical samples. A test link names the decision or body check I found, sometimes on a different input. It does not assert that the exact combination is tested. The unreachable examples in particular combine an entry path with an independent rule. “After” means after return and “Dead” generally means inside a false branch. The abstract field cases use the same reporting branch as the operator row at `Source/Mist/ProgramModel/Construction/Types/AbstractTypeBuilder.cs:94–99`. Parser arrow tests alone would miss that refusal.

**Reading the last column** — “New” means I found no sample printing the distinguishing behavior. “Covered” cites the same behavior even where the numbers differ. “Control” means no additional runtime observation. For refusals, T1 and T2 link to the method in Test. Where more than one decision matters I give both or flag the missing one.

### Architecture programs (110)

| Project | Result | What it probes | Coverage |
|---|---|---|---|
| [AbstractFieldEmptyLambda](../../../spikes/architecture/programs/AbstractFieldEmptyLambda) | Build refused `MIST0335` | Abstract field with empty-parameter lambda | [T2 `DeclarationBindingRefusalTests.DeclarationBuilderReportsItsRefusal`](../../../Test/Mist.Tests/ProgramAnalysis/DeclarationBindingRefusalTests.cs#L125) |
| [AbstractFieldLiteral](../../../spikes/architecture/programs/AbstractFieldLiteral) | Build refused `MIST0335` | Abstract field with a literal initializer | [T2 `DeclarationBindingRefusalTests.DeclarationBuilderReportsItsRefusal`](../../../Test/Mist.Tests/ProgramAnalysis/DeclarationBindingRefusalTests.cs#L125) |
| [AbstractFieldNamedLambda](../../../spikes/architecture/programs/AbstractFieldNamedLambda) | Build refused `MIST0335` | Abstract field with a named-parameter lambda | [T2 `DeclarationBindingRefusalTests.DeclarationBuilderReportsItsRefusal`](../../../Test/Mist.Tests/ProgramAnalysis/DeclarationBindingRefusalTests.cs#L125) |
| [AbstractIndexerDefault](../../../spikes/architecture/programs/AbstractIndexerDefault) | Refused `MIST0127` ×4 | Abstract indexer and property bodies, with and without attributes | [T2 `ParserTokenScanTests.AbstractIndexerAndPropertyBodiesAreRefusedWithOrWithoutAttributes`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L325) |
| [AbstractPropertyEmptyLambda](../../../spikes/architecture/programs/AbstractPropertyEmptyLambda) | Build refused `MIST0127` | Abstract property default with empty-parameter lambda | [T2 `ParserTokenScanTests.OnlyThePropertyBodyIntroducesADefault`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L129) |
| [AbstractPropertyLiteral](../../../spikes/architecture/programs/AbstractPropertyLiteral) | Build refused `MIST0127` | Abstract property default with literal | [T2 `ParserTokenScanTests.AbstractIndexerAndPropertyBodiesAreRefusedWithOrWithoutAttributes`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L325) |
| [AbstractPropertyNamedLambda](../../../spikes/architecture/programs/AbstractPropertyNamedLambda) | Build refused `MIST0127` | Abstract property default with named-parameter lambda | [T2 `ParserTokenScanTests.OnlyThePropertyBodyIntroducesADefault`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L129) |
| [AfterAssignment](../../../spikes/architecture/programs/AfterAssignment) | Refused `MIST0220` | After return. Read an unassigned local | [T2 `FlowDecisionTests.AReadAfterAConstantReturnStillNeedsAssignment`](../../../Test/Mist.Tests/ProgramAnalysis/FlowDecisionTests.cs#L33) |
| [AfterError](../../../spikes/architecture/programs/AfterError) | Refused `MIST0482` | After return. Treat a pattern-bound error as a plain success | [T2 `ResultFlowTests.AProvenErrorCannotBecomeIdentityThroughACopyButReassignmentInvalidatesThatFact`](../../../Test/Mist.Tests/ProgramAnalysis/ResultFlowTests.cs#L359) |
| [AfterEscape](../../../spikes/architecture/programs/AfterEscape) | Refused `MIST0266` | After return. Store inner stack memory in an outer local | [T2 `FrameEscapeSiteTests.AViewOfAnInnerBlocksStorageIsNotStoredWhereItOutlivesTheBlock`](../../../Test/Mist.Tests/ProgramAnalysis/FrameEscapeSiteTests.cs#L127) |
| [AfterExchange](../../../spikes/architecture/programs/AfterExchange) | Refused `MIST0519` | After return. Take a slot into its own alias | [T2 `ExchangeRefusalTests.TakeRequiresDistinctStorageAtTheJoin`](../../../Test/Mist.Tests/ProgramAnalysis/ExchangeRefusalTests.cs#L46) |
| [AfterHandling](../../../spikes/architecture/programs/AfterHandling) | Refused `MIST0710` | After return. Write a readonly object through a second name | [T2 `ReadonlyValueUseTests.ReadonlyValueUnderAnotherNameKeepsTheRule`](../../../Test/Mist.Tests/ProgramAnalysis/ReadonlyValueUseTests.cs#L42) |
| [AfterInitialized](../../../spikes/architecture/programs/AfterInitialized) | Refused `MIST0271` | After return. Lambda returns zero as positive after an initialized local | [T2 `RefinedPositionProofTests.ADeadLambdaOwesItsResultRegardlessOfNeighbouringDeclarations`](../../../Test/Mist.Tests/ProgramAnalysis/RefinedPositionProofTests.cs#L135) |
| [AfterLength](../../../spikes/architecture/programs/AfterLength) | Refused `MIST0272` | After return. Array length may be zero | [T2 `UnreachableProofTests.AnUnknownLengthInAFalseBranchIsNotProvenPositive`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L25) |
| [AfterLengthRead](../../../spikes/architecture/programs/AfterLengthRead) | Refused `MIST0272` | After return. Length captured before the return is still only nonnegative | [T2 `UnreachableProofTests.AnUnknownLengthInAFalseBranchIsNotProvenPositive`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L25) |
| [AfterLiteral](../../../spikes/architecture/programs/AfterLiteral) | Refused `MIST0271` | After return. Literal zero cannot meet a positive bound | [T2 `UnreachableProofTests.LiteralInFalseBranchMustSatisfyTheRefinement`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L18) |
| [AfterLocal](../../../spikes/architecture/programs/AfterLocal) | Refused `MIST0271` | After return. Lambda after an uninitialized refined local | [T2 `RefinedPositionProofTests.ADeadLambdaOwesItsResultRegardlessOfNeighbouringDeclarations`](../../../Test/Mist.Tests/ProgramAnalysis/RefinedPositionProofTests.cs#L135) |
| [AfterMove](../../../spikes/architecture/programs/AfterMove) | Refused `MIST0227` | After return. Pass a moved token again | [T2 `OwnershipRefusalTests.AMovedDisciplinedBindingRefusesAnotherPass`](../../../Test/Mist.Tests/ProgramAnalysis/OwnershipRefusalTests.cs#L99) |
| [AfterOptional](../../../spikes/architecture/programs/AfterOptional) | Refused `MIST0639` | After return. Loop can clear the optional before the next read | [T2 `OptionalNarrowingTests.ALoopReadNeedsTheValueOnEveryIteration`](../../../Test/Mist.Tests/ProgramAnalysis/OptionalNarrowingTests.cs#L26) |
| [AfterSuspension](../../../spikes/architecture/programs/AfterSuspension) | Refused `MIST0679` | After return. Relevant ref struct pattern binding held across await | [T2 `PatternSuspensionTests.IfCleanupConflictsOnlyWhileTheNamedBindingIsLive`](../../../Test/Mist.Tests/ProgramAnalysis/PatternSuspensionTests.cs#L25) |
| [AfterTag](../../../spikes/architecture/programs/AfterTag) | Refused `MIST0482` | After return. Unwrap the payload as success under a failure tag | [T2 `ResultTagProvenanceTests.AFalseTagRefusesIdentityOnlyForTheTestedResult`](../../../Test/Mist.Tests/ProgramAnalysis/ResultTagProvenanceTests.cs#L32) |
| [ArmConversion](../../../spikes/architecture/programs/ArmConversion) | Refused `MIST0157` | String arm lacks a proven conversion to IComparable | [T2 `AssignabilitySiteTests.RefusalIsAtTheValueForEveryKindOfSlot`](../../../Test/Mist.Tests/ProgramAnalysis/AssignabilitySiteTests.cs#L49) |
| [AttributeChoice](../../../spikes/architecture/programs/AttributeChoice) | Refused `MIST0731` | Attribute overload leaves an obsolete flags literal | [T2 `FlagsMigrationTests.AttributeFlagLiteralsAreRefusedAtTheirWrittenValue`](../../../Test/Mist.Tests/ProgramAnalysis/FlagsMigrationTests.cs#L47) |
| [AttributeNarrow](../../../spikes/architecture/programs/AttributeNarrow) | Run silent | Attribute constructor ranking, byte over long. Empty Main cannot expose the winner. AttributeFlagsBindingTests.TheAttributeRecordsTheNarrowestProvenTarget does. | Control. No printed behavior |
| [AttributePossible](../../../spikes/architecture/programs/AttributePossible) | Refused `MIST0390` | Attribute argument lacks proof of byte range. Test covers failed constructor selection on another input. | [T2 `AttributeFlagsBindingTests.ALiteralNoConstructorTakesStaysAnArrayWhereTheyDisagree`](../../../Test/Mist.Tests/Semantics/AttributeFlagsBindingTests.cs#L289) |
| [AttributeTie](../../../spikes/architecture/programs/AttributeTie) | Refused `MIST0386` | Equal byte and signed-byte attribute choices | [T2 `AttributeFlagsBindingTests.SignedAndUnsignedAttributeConstructorsTie`](../../../Test/Mist.Tests/Semantics/AttributeFlagsBindingTests.cs#L315) |
| [BrokenArgument](../../../spikes/architecture/programs/BrokenArgument) | Refused `MIST0124`, `MIST0123` | Broken generic stack allocation plus absent size | [T2 `ParserTokenScanTests.MalformedTypeArgumentsNeedAClosingAngleBeforeAnEmptySizeIsReported`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L94) |
| [Collision](../../../spikes/architecture/programs/Collision) | Refused `MIST0138` | Open caller context does not supply the callee’s int | [T2 `PurityJudgeCallDecisionTests.AGenericCallRequiresTheInputBoundAtTheCall`](../../../Test/Mist.Tests/ProgramAnalysis/PurityJudgeCallDecisionTests.cs#L48) |
| [ComparableConstant](../../../spikes/architecture/programs/ComparableConstant) | Refused `MIST0197` | Integer pattern lacks a proven conversion to optional IComparable | [T1 `PatternConstantConversionTests.AnOptionalOfADeclaredTypeNeedsAProvenLiteralConversion`](../../../Test/Mist.Tests/ProgramAnalysis/PatternConstantConversionTests.cs#L97) |
| [CompoundGetter](../../../spikes/architecture/programs/CompoundGetter) | Refused `MIST0272` | Compound getter changes a field before the right operand | [T2 `FactHolderFlowTests.ACompoundGetterThatWritesEndsTheFieldProofBeforeTheRightOperand`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L21) |
| [CompoundReceiver](../../../spikes/architecture/programs/CompoundReceiver) | Refused `MIST0272` | Same invalidation on a named receiver under a guard | [T2 `FactHolderFlowTests.ACompoundGetterEndsOnlyItsOwnFreshReceiversGuard`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L32) |
| [ConstraintDynamic](../../../spikes/architecture/programs/ConstraintDynamic) | Run silent | Uncalled constraint passes Box of int to Box of unknown. Ordinary widening prints in samples/AllFeaturesV2/UnknownType.mist:86–89, the constrained route is silent. | Control. No printed behavior |
| [ConstraintOrder](../../../spikes/architecture/programs/ConstraintOrder) | Refused `MIST0386` | Signed and unsigned constructor constraints tie beside an array | [T2 `TypeParameterConstructionSelectionTests.SignedAndUnsignedTargetsTieBesideASizedArray`](../../../Test/Mist.Tests/Semantics/TypeParameterConstructionSelectionTests.cs#L155) |
| [ConstraintPointerByte](../../../spikes/architecture/programs/ConstraintPointerByte) | Run `2` | IntPtr cannot prove byte. Object and regex constructor wins. | New → `ConstructorConstraintSignatures` |
| [ConstraintPointerLong](../../../spikes/architecture/programs/ConstraintPointerLong) | Run `2` | IntPtr cannot prove long. Object and regex constructor wins. | New → `ConstructorConstraintSignatures` |
| [ConstraintPointerOnly](../../../spikes/architecture/programs/ConstraintPointerOnly) | Refused `MIST0699` | Sole long constructor lacks conversion proof | [T2 `TypeParameterConstructionBindingTests.AnUnprovenSoleConstraintIsRefusedAtTheExpression`](../../../Test/Mist.Tests/Semantics/TypeParameterConstructionBindingTests.cs#L342) |
| [ConstraintTrial](../../../spikes/architecture/programs/ConstraintTrial) | Run silent | Only the proven constructor trial survives. Generic body never called. | Control. No printed behavior |
| [DeadAlternatives](../../../spikes/architecture/programs/DeadAlternatives) | Refused `MIST0272` | Join two untaken alternatives, only one positive | [T2 `UnreachableProofTests.BothUntakenAlternativesContributeAtTheirJoin`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L87) |
| [DeadAssignment](../../../spikes/architecture/programs/DeadAssignment) | Refused `MIST0220` | False branch. Read an unassigned local | [T2 `FlowDecisionTests.AReadAfterAConstantReturnStillNeedsAssignment`](../../../Test/Mist.Tests/ProgramAnalysis/FlowDecisionTests.cs#L33) |
| [DeadContradiction](../../../spikes/architecture/programs/DeadContradiction) | Refused `MIST0271` | Impossible positive guard supplies its fact but cannot prove a separate zero | [T2 `UnreachableProofTests.AContradictoryGuardEstablishesItsBoundWithoutProvingEverything`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L59) |
| [DeadError](../../../spikes/architecture/programs/DeadError) | Refused `MIST0482` | False branch. Treat a pattern-bound error as a plain success | [T2 `ResultFlowTests.AProvenErrorCannotBecomeIdentityThroughACopyButReassignmentInvalidatesThatFact`](../../../Test/Mist.Tests/ProgramAnalysis/ResultFlowTests.cs#L359) |
| [DeadEscape](../../../spikes/architecture/programs/DeadEscape) | Refused `MIST0266` | False branch. Store inner stack memory in an outer local | [T2 `FrameEscapeSiteTests.AViewOfAnInnerBlocksStorageIsNotStoredWhereItOutlivesTheBlock`](../../../Test/Mist.Tests/ProgramAnalysis/FrameEscapeSiteTests.cs#L127) |
| [DeadExchange](../../../spikes/architecture/programs/DeadExchange) | Refused `MIST0519` | False branch. Take a slot into its own alias | [T2 `ExchangeRefusalTests.TakeRequiresDistinctStorageAtTheJoin`](../../../Test/Mist.Tests/ProgramAnalysis/ExchangeRefusalTests.cs#L46) |
| [DeadHandling](../../../spikes/architecture/programs/DeadHandling) | Refused `MIST0710` | False branch. Write a readonly object through a second name | [T2 `ReadonlyValueUseTests.ReadonlyValueUnderAnotherNameKeepsTheRule`](../../../Test/Mist.Tests/ProgramAnalysis/ReadonlyValueUseTests.cs#L42) |
| [DeadInitialized](../../../spikes/architecture/programs/DeadInitialized) | Refused `MIST0271` | False branch. Lambda returns zero as positive after an initialized local | [T2 `RefinedPositionProofTests.ADeadLambdaOwesItsResultRegardlessOfNeighbouringDeclarations`](../../../Test/Mist.Tests/ProgramAnalysis/RefinedPositionProofTests.cs#L135) |
| [DeadKnown](../../../spikes/architecture/programs/DeadKnown) | Refused `MIST0271` | A known false flag still leaves the zero literal to check | [T2 `UnreachableProofTests.LiteralInFalseBranchMustSatisfyTheRefinement`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L18) |
| [DeadLength](../../../spikes/architecture/programs/DeadLength) | Refused `MIST0272` | False branch. Array length may be zero | [T2 `UnreachableProofTests.AnUnknownLengthInAFalseBranchIsNotProvenPositive`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L25) |
| [DeadLiteral](../../../spikes/architecture/programs/DeadLiteral) | Refused `MIST0271` | False branch. Literal zero cannot meet a positive bound | [T2 `UnreachableProofTests.LiteralInFalseBranchMustSatisfyTheRefinement`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L18) |
| [DeadLocal](../../../spikes/architecture/programs/DeadLocal) | Refused `MIST0271` | False branch. Lambda after an uninitialized refined local | [T2 `RefinedPositionProofTests.ADeadLambdaOwesItsResultRegardlessOfNeighbouringDeclarations`](../../../Test/Mist.Tests/ProgramAnalysis/RefinedPositionProofTests.cs#L135) |
| [DeadMove](../../../spikes/architecture/programs/DeadMove) | Refused `MIST0227` | False branch. Pass a moved token again | [T2 `OwnershipRefusalTests.AMovedDisciplinedBindingRefusesAnotherPass`](../../../Test/Mist.Tests/ProgramAnalysis/OwnershipRefusalTests.cs#L99) |
| [DeadNested](../../../spikes/architecture/programs/DeadNested) | Refused `MIST0271` | Nested contradictory bounds cannot justify literal zero | [T2 `UnreachableProofTests.AContradictoryGuardEstablishesItsBoundWithoutProvingEverything`](../../../Test/Mist.Tests/ProgramAnalysis/UnreachableProofTests.cs#L59) |
| [DeadOnly](../../../spikes/architecture/programs/DeadOnly) | Refused `MIST0271` | False branch. Isolated lambda in an untaken block still owes its result proof | [T2 `RefinedPositionProofTests.ADeadLambdaOwesItsResultRegardlessOfNeighbouringDeclarations`](../../../Test/Mist.Tests/ProgramAnalysis/RefinedPositionProofTests.cs#L135) |
| [DeadOptional](../../../spikes/architecture/programs/DeadOptional) | Refused `MIST0639` | False branch. Loop can clear the optional before the next read | [T2 `OptionalNarrowingTests.ALoopReadNeedsTheValueOnEveryIteration`](../../../Test/Mist.Tests/ProgramAnalysis/OptionalNarrowingTests.cs#L26) |
| [DeadSuspension](../../../spikes/architecture/programs/DeadSuspension) | Refused `MIST0679` | False branch. Relevant ref struct pattern binding held across await | [T2 `PatternSuspensionTests.IfCleanupConflictsOnlyWhileTheNamedBindingIsLive`](../../../Test/Mist.Tests/ProgramAnalysis/PatternSuspensionTests.cs#L25) |
| [DeadTag](../../../spikes/architecture/programs/DeadTag) | Refused `MIST0482` | False branch. Unwrap the payload as success under a failure tag | [T2 `ResultTagProvenanceTests.AFalseTagRefusesIdentityOnlyForTheTestedResult`](../../../Test/Mist.Tests/ProgramAnalysis/ResultTagProvenanceTests.cs#L32) |
| [DirectTask](../../../spikes/architecture/programs/DirectTask) | Run silent | Uncalled direct task return, forwarding control for TaskReturn | Control. No printed behavior |
| [DropOverload](../../../spikes/architecture/programs/DropOverload) | Refused `MIST0737` | Parameterized Drop beside the genuine cleanup | [T2 `DropDeclarationTests.ReportsTheNameTokenOfTheDeclaration`](../../../Test/Mist.Tests/ProgramAnalysis/DropDeclarationTests.cs#L36) |
| [DropParameters](../../../spikes/architecture/programs/DropParameters) | Build refused `MIST0737` ×4 | Parameterized Drop on instance, static, extension and abstract declarations | [T2 `DropDeclarationTests.ReportsTheNameTokenOfTheDeclaration`](../../../Test/Mist.Tests/ProgramAnalysis/DropDeclarationTests.cs#L36) |
| [EnumEquality](../../../spikes/architecture/programs/EnumEquality) | Run `False` | Newtype over int versus an equal-number enum pattern | New → `Newtypes` |
| [GuardedDrops](../../../spikes/architecture/programs/GuardedDrops) | Refused `MIST0139` ×6 | Impure cleanup in nested guarded switch arms | [T2 `PurityRefusalTests.PureMethodHoldsALinearWithAnImpureDrop`](../../../Test/Mist.Tests/ProgramAnalysis/PurityRefusalTests.cs#L188) |
| [LambdaField](../../../spikes/architecture/programs/LambdaField) | Refused `MIST0335`, `MIST0108` | Abstract field lambda in an executable without Main. Operator row reaches the same refusal as the field. | [T2 `DeclarationBindingRefusalTests.DeclarationBuilderReportsItsRefusal`](../../../Test/Mist.Tests/ProgramAnalysis/DeclarationBindingRefusalTests.cs#L125)<br>[T2 `EntryPointAnalyzerTests.AnIndependentAnalysisRefusalDoesNotHideTheMissingEntryPoint`](../../../Test/Mist.Tests/ProgramAnalysis/EntryPointAnalyzerTests.cs#L76) |
| [ManifestNamespaceRoot](../../../spikes/architecture/programs/ManifestNamespaceRoot) | Refused `MIST0057` | Non-ASCII namespace root | [T1 `ManifestNameValidationTests.RejectedNamesIncludeTheirDistinctInvalidCharacters`](../../../Test/Mist.Tests/Driver/ManifestNameValidationTests.cs#L27) |
| [ManifestPackageName](../../../spikes/architecture/programs/ManifestPackageName) | Refused `MIST0084`, `MIST0087` | Non-ASCII package key, also an empty sibling version. No Tier 1–2 test found for MIST0087. | [T1 `ManifestNameValidationTests.RejectedNamesIncludeTheirDistinctInvalidCharacters`](../../../Test/Mist.Tests/Driver/ManifestNameValidationTests.cs#L27) |
| [ManifestProjectName](../../../spikes/architecture/programs/ManifestProjectName) | Refused `MIST0054` | Non-ASCII project name | [T1 `ManifestNameValidationTests.RejectedNamesIncludeTheirDistinctInvalidCharacters`](../../../Test/Mist.Tests/Driver/ManifestNameValidationTests.cs#L27) |
| [MissingConstructor](../../../spikes/architecture/programs/MissingConstructor) | Refused `MIST0385` | No one-argument constructor on Math | [T2 `ImplicitConstructorArgumentBindingTests.MissingConstructorEvidenceIsRefused`](../../../Test/Mist.Tests/Semantics/ImplicitConstructorArgumentBindingTests.cs#L58) |
| [MixedJoin](../../../spikes/architecture/programs/MixedJoin) | Run `2` | One arm assigns the whole struct, the other both fields | New → `DefiniteAssignment` |
| [NestedLambda](../../../spikes/architecture/programs/NestedLambda) | Refused `MIST0127` | Nested lambda arrow inside an abstract default property | [T2 `ParserTokenScanTests.OnlyThePropertyBodyIntroducesADefault`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L129) |
| [NumericNamespace](../../../spikes/architecture/programs/NumericNamespace) | Refused `MIST0123` | Numeric namespace segment | [T2 `ParserTokenScanTests.NumericNamespaceSegmentIsRefusedAtTheLiteral`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L171) |
| [OnlySelection](../../../spikes/architecture/programs/OnlySelection) | Run silent | Uncalled task forwarding through both switch arms. TaskReturn exercises that path. | Control. No printed behavior |
| [ParamIndex](../../../spikes/architecture/programs/ParamIndex) | Run `1` | Expand one argument to a params indexer | New → `OverloadedIndexers` |
| [ParamIndexInherited](../../../spikes/architecture/programs/ParamIndexInherited) | Run `1 / 11` | Dispatch two inherited generic params indexers | New → `OverloadedIndexers` |
| [ParamIndexInvalid](../../../spikes/architecture/programs/ParamIndexInvalid) | Refused `MIST0157` | String supplied to an expanded int index | [T2 `AssignabilitySiteTests.RefusalIsAtTheValueForEveryKindOfSlot`](../../../Test/Mist.Tests/ProgramAnalysis/AssignabilitySiteTests.cs#L49) |
| [ParamIndexLeading](../../../spikes/architecture/programs/ParamIndexLeading) | Run `4 / 7` | Fixed leading key, empty and multiple trailing keys | New → `OverloadedIndexers` |
| [ParamIndexThree](../../../spikes/architecture/programs/ParamIndexThree) | Run `3` | Expand three keys | New → `OverloadedIndexers` |
| [ParamIndexTuple](../../../spikes/architecture/programs/ParamIndexTuple) | Run `3` | Pack two keys into a tuple | New → `OverloadedIndexers` |
| [ParamIndexWhole](../../../spikes/architecture/programs/ParamIndexWhole) | Run `2` | Pass the complete array as one index | New → `OverloadedIndexers` |
| [ParamIndexWrite](../../../spikes/architecture/programs/ParamIndexWrite) | Run `11 / 17` | Assignment and compound read/write include the expanded key count | New → `OverloadedIndexers` |
| [ParamsElement](../../../spikes/architecture/programs/ParamsElement) | Run `cast / 1` | Convert an array to one variadic element | New → `Variadics` |
| [ParamsGroupGeneric](../../../spikes/architecture/programs/ParamsGroupGeneric) | Run `2` | Resolve two method groups after generic inference | New → `Variadics` |
| [ParamsIndexElement](../../../spikes/architecture/programs/ParamsIndexElement) | Run `cast / 1` | Convert array to a single index element | New → `OverloadedIndexers` |
| [ParamsIndexGroupGeneric](../../../spikes/architecture/programs/ParamsIndexGroupGeneric) | Run `2` | Select the int overload and target two method groups | New → `OverloadedIndexers` |
| [ParamsIndexWhole](../../../spikes/architecture/programs/ParamsIndexWhole) | Run `cast / 2` | Convert one key to the whole index array | New → `OverloadedIndexers` |
| [ParamsIndexWrap](../../../spikes/architecture/programs/ParamsIndexWrap) | Run `1` | Wrap array as one Result index element | New → `OverloadedIndexers` |
| [ParamsRetype](../../../spikes/architecture/programs/ParamsRetype) | Run `2` | Retarget array literal to byte params beside a generic overload | New → `Variadics` |
| [ParamsWhole](../../../spikes/architecture/programs/ParamsWhole) | Run `cast / 2` | Convert one argument to the complete params array | New → `Variadics` |
| [ParamsWrap](../../../spikes/architecture/programs/ParamsWrap) | Run `1` | Wrap an array as a single Result argument | New → `Variadics` |
| [PureAllocationContext](../../../spikes/architecture/programs/PureAllocationContext) | Run silent | Pure generic allocation uses its closed context. Empty Main, see PurityJudgeCallDecisionTests.APureAllocationUsesItsBoundConstructorInputs. | Control. No printed behavior |
| [PureBaseChainContext](../../../spikes/architecture/programs/PureBaseChainContext) | Run silent | Pure base chain substitutes its context. Empty Main, see PurityJudgeCallDecisionTests.APureBaseChainUsesTheInputForItsClosedBase. | Control. No printed behavior |
| [PureGenericContext](../../../spikes/architecture/programs/PureGenericContext) | Run silent | Pure generic call uses the closed key. Empty Main, see PurityJudgeCallDecisionTests.AGenericCallRequiresTheInputBoundAtTheCall. | Control. No printed behavior |
| [PureGenericSlotContext](../../../spikes/architecture/programs/PureGenericSlotContext) | Run silent | Renamed method type parameters still agree on context. Declaration only. | Control. No printed behavior |
| [PureInheritedSlotContext](../../../spikes/architecture/programs/PureInheritedSlotContext) | Run silent | Pure inherited implementation supplies the closed key. Declaration only, see PuritySlotContextTests. | Control. No printed behavior |
| [PureOverload](../../../spikes/architecture/programs/PureOverload) | Refused `MIST0737`, `MIST0139` | Pure overload does not excuse an impure exit cleanup | [T2 `DropDeclarationTests.ReportsTheNameTokenOfTheDeclaration`](../../../Test/Mist.Tests/ProgramAnalysis/DropDeclarationTests.cs#L36)<br>[T2 `ReleasePurityTests.APureMemberCallLeavesTheImpureExitDropToBeJudged`](../../../Test/Mist.Tests/ProgramAnalysis/ReleasePurityTests.cs#L15) |
| [PureQualifiedSlotContext](../../../spikes/architecture/programs/PureQualifiedSlotContext) | Run silent | Qualified inherited implementation closes its key. Declaration only, now accepted despite the intermediate effects-keys note. | Control. No printed behavior |
| [PureQualifiedSlotContextMismatch](../../../spikes/architecture/programs/PureQualifiedSlotContextMismatch) | Refused `MIST0144` ×2, `MIST0133` ×2 | Qualified inherited implementation declares string instead of the slot’s int. Both purity and context contracts fail. | [T2 `PuritySlotContextTests.ASlotsInferredPromiseUsesTheClosedInputsOfItsInheritedImplementation`](../../../Test/Mist.Tests/ProgramAnalysis/PuritySlotContextTests.cs#L17)<br>[T2 `StructuredContextRefusalTests.AMemberFillingASlotDeclaresTheSlotsClausesExactly`](../../../Test/Mist.Tests/ProgramAnalysis/StructuredContextRefusalTests.cs#L244) |
| [RefTextChoice](../../../spikes/architecture/programs/RefTextChoice) | Run `2` | Interpolation chooses between numeric conversions on a ref struct | New → `RefStructs` |
| [RefTextVariance](../../../spikes/architecture/programs/RefTextVariance) | Refused `MIST0200` | Unproven array variance cannot rank text conversions | [T1 `RefStructConcatenationDecisionTests.ConversionsWithoutAProvenOrderLeaveTheOperatorRefused`](../../../Test/Mist.Tests/Semantics/RefStructConcatenationDecisionTests.cs#L119) |
| [RuntimeSpan](../../../spikes/architecture/programs/RuntimeSpan) | Refused `MIST0390` | String construction lacks a proven span conversion | [T2 `ImplicitConstructorArgumentBindingTests.RuntimeConstructorsRequireProofAtEveryPosition`](../../../Test/Mist.Tests/Semantics/ImplicitConstructorArgumentBindingTests.cs#L193) |
| [RuntimeValue](../../../spikes/architecture/programs/RuntimeValue) | Refused `MIST0736` | Char and count reach a bodyless String member. Test covers the backend guard only. | [T1 `AnalysisHandoffTests.BodyRequestsIdentifyMissingBodiesBeforeAskingForAPlan`](../../../Test/Mist.Tests/Backend/Emitter/Requests/AnalysisHandoffTests.cs#L16) |
| [SelectedOwner](../../../spikes/architecture/programs/SelectedOwner) | Run `last / take / drop` | Switch-selected owner, trailing argument, call, then single cleanup | New → `ResourceTransfer` |
| [ShapeConstant](../../../spikes/architecture/programs/ShapeConstant) | Refused `MIST0736` | Folded five fits optional byte but the emitter cannot construct the shape | None found on this emitter decision |
| [ShapePointer](../../../spikes/architecture/programs/ShapePointer) | Refused `MIST0380` | IntPtr cannot prove the present long value | [T1 `ShapeConstructionTests.AnOptionalIsConstructedFromWhatCSharpConvertsToItsValue`](../../../Test/Mist.Tests/Semantics/ShapeConstructionTests.cs#L63) |
| [StackallocEmptyTupleSize](../../../spikes/architecture/programs/StackallocEmptyTupleSize) | Refused `MIST0124`, `MIST0123` | Tuple stack allocation with no size | [T2 `ParserTokenScanTests.EmptySizeAfterTupleReportsAtStackallocAndKeepsTheParseFailure`](../../../Test/Mist.Tests/Parsing/ParserTokenScanTests.cs#L77) |
| [StackallocNestedType](../../../spikes/architecture/programs/StackallocNestedType) | Refused `MIST0298` | Nested stack allocation has a size but no outer type | [T2 `ScopeResolverNamedLookupFallbackTests.AnUnresolvedOuterDefinitionReportsOnlyTheFirstMissingSegment`](../../../Test/Mist.Tests/Semantics/ScopeResolverNamedLookupFallbackTests.cs#L254) |
| [TaskReturn](../../../spikes/architecture/programs/TaskReturn) | Run `7` | Return a live task through a switch and await it | New → `StructuredConcurrency` |
| [TupleRivals](../../../spikes/architecture/programs/TupleRivals) | Run silent | Tuple literal has competing numeric union targets. No read of the chosen arm. | Control. No printed behavior |
| [TwoWidths](../../../spikes/architecture/programs/TwoWidths) | Run silent | Stored pair can widen to rival tuple widths. Uncalled body, no observation. | Control. No printed behavior |
| [UnionPointer](../../../spikes/architecture/programs/UnionPointer) | Run silent | IntPtr enters the proven object alternative. No read of the chosen arm. | Control. No printed behavior |
| [UnknownWidening](../../../spikes/architecture/programs/UnknownWidening) | Run silent | Assignment widens a generic argument to unknown. Silent control. The read after widening already prints in samples/AllFeaturesV2/UnknownType.mist:86–89. | Control. No printed behavior |
| [UnusedTask](../../../spikes/architecture/programs/UnusedTask) | Run silent | Uncalled task parameter left unused, counterpart to direct return | Control. No printed behavior |
| [ValueSlot](../../../spikes/architecture/programs/ValueSlot) | Run `value` | Value in a dependent slot wins over a same-named inaccessible nested type | New → `RuntimeDependentValues` |

### Staged facts programs (39)

| Project | Result | What it probes | Coverage |
|---|---|---|---|
| [AbstractAfterRebind](../../../spikes/backend/staged/facts/programs/AbstractAfterRebind) | Refused `MIST0649` | Rebound alias overwrites the exact generic argument before abstract dispatch | [T2 `AbstractArgumentValueTests.AnAbstractCallNeedsAnExactValueEvenWhenTheLocalTypeMatches`](../../../Test/Mist.Tests/ProgramAnalysis/AbstractArgumentValueTests.cs#L23) |
| [AbstractRefBind](../../../spikes/backend/staged/facts/programs/AbstractRefBind) | Refused `MIST0649` | Same loss of exactness through an alias originally bound to the target | [T2 `AbstractArgumentValueTests.AnAbstractCallNeedsAnExactValueEvenWhenTheLocalTypeMatches`](../../../Test/Mist.Tests/ProgramAnalysis/AbstractArgumentValueTests.cs#L23) |
| [ArgumentContextPack](../../../spikes/backend/staged/facts/programs/ArgumentContextPack) | Run `1 / 0 / 2` | Context values as pack inputs beside a writable suffix at widths one, zero and two | New → `Variadics` |
| [ArgumentContextPackSuffix](../../../spikes/backend/staged/facts/programs/ArgumentContextPackSuffix) | Refused `MIST0132` | Empty pack leaves the context name as a forbidden ref argument | [T2 `StructuredContextRefusalTests.ANameStandingForAnAmbientValueIsNeverGivenAnother`](../../../Test/Mist.Tests/ProgramAnalysis/StructuredContextRefusalTests.cs#L191) |
| [ArgumentFrozenPackControl](../../../spikes/backend/staged/facts/programs/ArgumentFrozenPackControl) | Refused `MIST0138` | Pure call cannot lend borrowed storage as frozen after one pack value | [T2 `FrozenInputTests.FrozenParameterLentAReadonlyReference`](../../../Test/Mist.Tests/ProgramAnalysis/FrozenInputTests.cs#L90)<br>[T2 `FlowContentTests.BothDirectionsKeepTheRefOrFrozenSuffix`](../../../Test/Mist.Tests/ProgramAnalysis/FlowContentTests.cs#L46) |
| [ArgumentFrozenPackSuffix](../../../spikes/backend/staged/facts/programs/ArgumentFrozenPackSuffix) | Refused `MIST0138` | Same frozen parameter immediately after an empty pack | [T2 `FrozenInputTests.FrozenParameterLentAReadonlyReference`](../../../Test/Mist.Tests/ProgramAnalysis/FrozenInputTests.cs#L90)<br>[T2 `FlowContentTests.BothDirectionsKeepTheRefOrFrozenSuffix`](../../../Test/Mist.Tests/ProgramAnalysis/FlowContentTests.cs#L46) |
| [ArgumentIndexerRef](../../../spikes/backend/staged/facts/programs/ArgumentIndexerRef) | Run `2 / 2` | Writable ref index key changes caller storage without a written ref marker | New → `OverloadedIndexers` |
| [ArgumentPackControl](../../../spikes/backend/staged/facts/programs/ArgumentPackControl) | Run `0 / 1 / 2` | Ordinary pack followed by ref output at widths zero, one and two | New → `Variadics` |
| [ArgumentRefReturnControl](../../../spikes/backend/staged/facts/programs/ArgumentRefReturnControl) | Refused `MIST0657` | Ref result pointing into a shorter block | [T2 `RefRebindAnalysisTests.StorageMustOutliveTheAliasAndMayBeUsedFromAnInnerBlock`](../../../Test/Mist.Tests/ProgramAnalysis/RefRebindAnalysisTests.cs#L66) |
| [ArgumentRefReturnPack](../../../spikes/backend/staged/facts/programs/ArgumentRefReturnPack) | Refused `MIST0657` | Same escaping ref return after an empty pack | [T2 `RefLocalScopesTests.EmptyPackDoesNotHideAnEscapingRefReturn`](../../../Test/Mist.Tests/ProgramAnalysis/RefLocalScopesTests.cs#L24) |
| [CallDiscardedIndex](../../../spikes/backend/staged/facts/programs/CallDiscardedIndex) | Run `True / length / True / length / index / True` | Rest, discard and constant require different length and element reads | New → `PatternMatching` |
| [CallDiscardedIndexPure](../../../spikes/backend/staged/facts/programs/CallDiscardedIndexPure) | Run `True` | Pure discard needs length but skips an impure indexer | New → `PatternMatching` |
| [CallDiscardedProperty](../../../spikes/backend/staged/facts/programs/CallDiscardedProperty) | Run `True / getter / True` | Property getter skipped for discard, invoked for constant | New → `PatternMatching` |
| [CallDiscardedPropertyPure](../../../spikes/backend/staged/facts/programs/CallDiscardedPropertyPure) | Run `True` | Pure discard skips an impure getter | New → `PatternMatching` |
| [CallNestedProperty](../../../spikes/backend/staged/facts/programs/CallNestedProperty) | Run `True / 0` | Nested struct getter mutates the matched copy, outer state stays zero | New → `PatternMatching` |
| [CallSwitchObservation](../../../spikes/backend/staged/facts/programs/CallSwitchObservation) | Run `guard / getter / 30` | Guard before getter, one observed read across later switch arms | New → `PatternMatching` |
| [CallTupleSetter](../../../spikes/backend/staged/facts/programs/CallTupleSetter) | Refused `MIST0210`, `MIST0209` | Tuple setter target refused. Extra wait finding on selected ref receiver is suspect per CALLS C18. | [T2 `AssignmentTargetSiteTests.ATupleOfExistingLocationsIsRefusedOnlyForItsTarget`](../../../Test/Mist.Tests/ProgramAnalysis/AssignmentTargetSiteTests.cs#L37)<br>[T1 `ReferenceReceiverTests.ASelectionCannotBeHeldAcrossAMemberThatAwaits`](../../../Test/Mist.Tests/ProgramAnalysis/ReferenceReceiverTests.cs#L175) |
| [CallWaitingConstructor](../../../spikes/backend/staged/facts/programs/CallWaitingConstructor) | Refused `MIST0277` | Constructor wait prevents a local function proving a captured list index | [T2 `GuardedIndexerTests.ALocalReadonlyFunctionProvesItsOwnGuardOverAnObjectTheBodyStillControls`](../../../Test/Mist.Tests/ProgramAnalysis/GuardedIndexerTests.cs#L153) |
| [CallWaitingConstructorControl](../../../spikes/backend/staged/facts/programs/CallWaitingConstructorControl) | Refused `MIST0277` | Direct wait control for the same Count guard | [T2 `GuardedIndexerTests.ALocalReadonlyFunctionProvesItsOwnGuardOverAnObjectTheBodyStillControls`](../../../Test/Mist.Tests/ProgramAnalysis/GuardedIndexerTests.cs#L153) |
| [CallWaitingExtension](../../../spikes/backend/staged/facts/programs/CallWaitingExtension) | Refused `MIST0209` | Selected ref receiver held across an extension getter wait | [T1 `ReferenceReceiverTests.ASelectionCannotBeHeldAcrossAMemberThatAwaits`](../../../Test/Mist.Tests/ProgramAnalysis/ReferenceReceiverTests.cs#L175) |
| [CallWaitingPattern](../../../spikes/backend/staged/facts/programs/CallWaitingPattern) | Refused `MIST0209` | Same across a demanded property pattern | [T1 `ReferenceReceiverTests.ASelectionCannotBeHeldAcrossAMemberThatAwaits`](../../../Test/Mist.Tests/ProgramAnalysis/ReferenceReceiverTests.cs#L175) |
| [CallWaitingPatternControl](../../../spikes/backend/staged/facts/programs/CallWaitingPatternControl) | Refused `MIST0209` | Same across an ordinary getter | [T1 `ReferenceReceiverTests.ASelectionCannotBeHeldAcrossAMemberThatAwaits`](../../../Test/Mist.Tests/ProgramAnalysis/ReferenceReceiverTests.cs#L175) |
| [CompoundReceiverAlias](../../../spikes/backend/staged/facts/programs/CompoundReceiverAlias) | Refused `MIST0272` | Compound operator aliases the receiver, ending its zero proof | [T2 `PlaceFlowTests.ACompoundStoreEndsTheFreshReceiverProof`](../../../Test/Mist.Tests/ProgramAnalysis/PlaceFlowTests.cs#L44)<br>[T2 `FlowWriteContentTests.CompoundInstallsTheOperatorResultBeforeTheNextFieldWrite`](../../../Test/Mist.Tests/ProgramAnalysis/FlowWriteContentTests.cs#L125)<br>[T2 `FactHolderFlowTests.AFieldHandedOutByRefEndsAtAWriteThroughARefParameterThatMayNameIt`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L190) |
| [FromEndPlace](../../../spikes/backend/staged/facts/programs/FromEndPlace) | Run `9` | Write through a from-end array reference | New → `RefParameters` |
| [OutInitializes](../../../spikes/backend/staged/facts/programs/OutInitializes) | Run `9` | CLR out initializes a previously unassigned local | New → `ClrRefInterop` |
| [OutOverwrite](../../../spikes/backend/staged/facts/programs/OutOverwrite) | Run `9` | CLR out overwrites an initialized local on a successful lookup | Covered [`samples/ClrRefInterop/Program.mist:39–41`](../../../samples/ClrRefInterop/Program.mist#L39) |
| [PackRefTail](../../../spikes/backend/staged/facts/programs/PackRefTail) | Refused `MIST0272` | Captured local changed through a ref suffix after two arguments | [T2 `FlowWriteContentTests.RefTailAfterTwoPackArgumentsNamesTheCapturedLocal`](../../../Test/Mist.Tests/ProgramAnalysis/FlowWriteContentTests.cs#L82)<br>[T2 `FactHolderFlowTests.ALocalALocalFunctionWritesKeepsOnlyItsTypeWhetherOrNotTheFunctionIsCalled`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L116) |
| [PackRefTailSingle](../../../spikes/backend/staged/facts/programs/PackRefTailSingle) | Refused `MIST0272` | One-argument control for the same captured write | [T2 `FlowWriteContentTests.RefTailAfterTwoPackArgumentsNamesTheCapturedLocal`](../../../Test/Mist.Tests/ProgramAnalysis/FlowWriteContentTests.cs#L82)<br>[T2 `FactHolderFlowTests.ALocalALocalFunctionWritesKeepsOnlyItsTypeWhetherOrNotTheFunctionIsCalled`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L116) |
| [PlainReceiverAlias](../../../spikes/backend/staged/facts/programs/PlainReceiverAlias) | Refused `MIST0272` | Plain assignment control for loss of the receiver’s zero proof. Test covers field invalidation via aliasing, no exact plain operator row found. | [T2 `FactHolderFlowTests.AFieldHandedOutByRefEndsAtAWriteThroughARefParameterThatMayNameIt`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L190) |
| [RefRebind](../../../spikes/backend/staged/facts/programs/RefRebind) | Run `1 9` | Rebind an existing ref and write only the second local | New → `RefParameters` |
| [RefReturn](../../../spikes/backend/staged/facts/programs/RefReturn) | Run `9` | Write through a ref returned for a class field | Covered [`samples/RefParameters/Program.mist:103–111`](../../../samples/RefParameters/Program.mist#L103) |
| [ReturnedAfterAssignment](../../../spikes/backend/staged/facts/programs/ReturnedAfterAssignment) | Refused `MIST0272` | Direct reassignment redirects a returned field to the caller | [T2 `PlaceFlowTests.AStoreThroughAReboundAliasCanRedirectTheReturnedField`](../../../Test/Mist.Tests/ProgramAnalysis/PlaceFlowTests.cs#L69)<br>[T2 `FactHolderFlowTests.AWriteThroughAReferenceACallHandsBackEndsWhatTheCallWasHandedByRef`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L271) |
| [ReturnedAfterRebind](../../../spikes/backend/staged/facts/programs/ReturnedAfterRebind) | Refused `MIST0272` | Write through a rebound alias redirects the returned field | [T2 `PlaceFlowTests.AStoreThroughAReboundAliasCanRedirectTheReturnedField`](../../../Test/Mist.Tests/ProgramAnalysis/PlaceFlowTests.cs#L69)<br>[T2 `FlowWriteContentTests.ReboundAliasWritesTheParameterCellBeforeItsFieldIsReturned`](../../../Test/Mist.Tests/ProgramAnalysis/FlowWriteContentTests.cs#L162)<br>[T2 `FactHolderFlowTests.AWriteThroughAReferenceACallHandsBackEndsWhatTheCallWasHandedByRef`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L271) |
| [ReturnedPackTail](../../../spikes/backend/staged/facts/programs/ReturnedPackTail) | Refused `MIST0272` | Returned ref uses the suffix after a two-element pack | [T2 `PlaceFlowTests.AReturnedFieldUsesTheSuffixBeyondThePack`](../../../Test/Mist.Tests/ProgramAnalysis/PlaceFlowTests.cs#L56)<br>[T2 `FactHolderFlowTests.AWriteThroughAReferenceACallHandsBackEndsWhatTheCallWasHandedByRef`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L271) |
| [ReturnedPackTailSingle](../../../spikes/backend/staged/facts/programs/ReturnedPackTailSingle) | Refused `MIST0272` | Single-element control for the same returned location | [T2 `PlaceFlowTests.AReturnedFieldUsesTheSuffixBeyondThePack`](../../../Test/Mist.Tests/ProgramAnalysis/PlaceFlowTests.cs#L56)<br>[T2 `FactHolderFlowTests.AWriteThroughAReferenceACallHandsBackEndsWhatTheCallWasHandedByRef`](../../../Test/Mist.Tests/ProgramAnalysis/FactHolderFlowTests.cs#L271) |
| [TakeRefAlias](../../../spikes/backend/staged/facts/programs/TakeRefAlias) | Refused `MIST0519` | Take from the destination’s own ref alias | [T2 `ExchangeRefusalTests.TakeRequiresDistinctStorageAtTheJoin`](../../../Test/Mist.Tests/ProgramAnalysis/ExchangeRefusalTests.cs#L46) |
| [TakeSameIndex](../../../spikes/backend/staged/facts/programs/TakeSameIndex) | Refused `MIST0519` | Folded zero and literal zero select the same element | [T2 `ExchangeRefusalTests.ATakeFromItselfIsRefusedAndADistinctOneIsNot`](../../../Test/Mist.Tests/ProgramAnalysis/ExchangeRefusalTests.cs#L32)<br>[T1 `ExchangeDecisionTests.ElementsMatchAtEqualConstantsOrTheSameLocalIndex`](../../../Test/Mist.Tests/ProgramAnalysis/ExchangeDecisionTests.cs#L245) |
| [TakeSameIndexLiteral](../../../spikes/backend/staged/facts/programs/TakeSameIndexLiteral) | Refused `MIST0519` | Identical literal indices for the same take | [T2 `ExchangeRefusalTests.ATakeFromItselfIsRefusedAndADistinctOneIsNot`](../../../Test/Mist.Tests/ProgramAnalysis/ExchangeRefusalTests.cs#L32)<br>[T1 `ExchangeDecisionTests.ElementsMatchAtEqualConstantsOrTheSameLocalIndex`](../../../Test/Mist.Tests/ProgramAnalysis/ExchangeDecisionTests.cs#L245) |
| [TupleTarget](../../../spikes/backend/staged/facts/programs/TupleTarget) | Refused `MIST0210` | Tuple of existing locals as an assignment target | [T2 `AssignmentTargetSiteTests.ATupleOfExistingLocationsIsRefusedOnlyForItsTarget`](../../../Test/Mist.Tests/ProgramAnalysis/AssignmentTargetSiteTests.cs#L37) |

### Counts and sample plan

| Set | Already covered | New valid behavior | Refused with rule tests | Refused with a gap | Nothing new | All |
|---|---:|---:|---:|---:|---:|---:|
| Architecture | 0 | 24 | 68 | 2 | 16 | 110 |
| Facts | 2 | 12 | 25 | 0 | 0 | 39 |
| Both | 2 | 36 | 93 | 2 | 16 | 149 |

Count each project once. Of 95 refused projects, 94 have a test on the primary decision. I count ManifestPackageName with the gaps because one of its two independent refusals lacks a low-tier test. The 16 silent successes serve as comparison controls. I classified these by what the project actually prints, even when a related sample runs a fuller example. They can still catch a compile failure, but none shows a result a sample could bank as written. For example, the empty task mains say nothing about which task completes. TaskReturn actually awaits the selected task.

Expand these existing samples by feature. Keep each feature together and leave existing output intact. The plan names 36 projects, including controls with distinct observable calls or argument widths.

- **OverloadedIndexers** — Exercise indexer selection, expansion, conversion and write-back together. Distinguish whole-array from single-element conversion by both cast count and resulting length. Include a ref key separately. `ParamIndex`, `ParamIndexInherited`, `ParamIndexLeading`, `ParamIndexThree`, `ParamIndexTuple`, `ParamIndexWhole`, `ParamIndexWrite`, `ParamsIndexElement`, `ParamsIndexGroupGeneric`, `ParamsIndexWhole`, `ParamsIndexWrap`, `ArgumentIndexerRef`.
- **Variadics** — Use one method-call section for whole arrays, converted elements, contextual method groups and Result wrapping. A second section should show where the ref suffix lands at three widths, with and without context. `ParamsElement`, `ParamsGroupGeneric`, `ParamsRetype`, `ParamsWhole`, `ParamsWrap`, `ArgumentContextPack`, `ArgumentPackControl`.
- **ConstructorConstraintSignatures** — Print the selected constructor for each competing pointer conversion. `ConstraintPointerByte`, `ConstraintPointerLong`.
- **Newtypes** — Compare the newtype with the enum pattern even though the underlying numbers coincide. `EnumEquality`.
- **DefiniteAssignment** — Read the struct after both the whole-value and per-field assignment paths. `MixedJoin`.
- **RefStructs** — Expose which numeric conversion supplies the interpolation. `RefTextChoice`.
- **ResourceTransfer** — Show the order of argument evaluation, handoff and cleanup for a switch-selected owner. `SelectedOwner`.
- **StructuredConcurrency** — Carry a task through a selected return and observe its awaited value. `TaskReturn`.
- **RuntimeDependentValues** — Demonstrate that a failed type interpretation leaves the selected value interpretation usable. `ValueSlot`.
- **PatternMatching** — Trace demanded reads and skipped getters in both pure and ordinary matches, a guard followed by repeated reads, and the separately stored outer value after a nested match. `CallDiscardedIndex`, `CallDiscardedIndexPure`, `CallDiscardedProperty`, `CallDiscardedPropertyPure`, `CallNestedProperty`, `CallSwitchObservation`.
- **RefParameters** — Show which storage changes after a from-end reference and a ref reassignment. `FromEndPlace`, `RefRebind`.
- **ClrRefInterop** — Keep the initialized out test and add the case whose local receives its first value from the call. `OutInitializes`.

### Refusals with no Tier 1 or 2 test found on the rule

- **ShapeConstant** — MIST0736 at `Source/Mist/Backends/CSharpTranspiler/Emitter/Steps/BodyLowering.Calls.cs:379`. The frontend’s `ShapeConstructionTests.AnOptionalIsConstructedFromWhatCSharpConvertsToItsValue` admits the folded five. It does not test the emitter’s refusal to construct the non-class shape. The generic unsupported-message test cannot settle this. RuntimeValue hits a different MIST0736 guard, which AnalysisHandoffTests does exercise. Both are emission limits, so neither belongs among intentionally invalid samples.
- **ManifestPackageName** — MIST0087 on the empty version of Other. `ProjectFileParserPackagesTests.PackageWithEmptyVersion_ReportsError` is Tier 3. The alphabet test covers MIST0084 only.

There are also narrower blind spots within tested rules. In particular the operator row cannot catch removing the field case from abstract-member dispatch. The guard and receiver tests do not prove every path to a wait. In CallTupleSetter, CALLS C18 describes the extra MIST0209 as spurious because the target does not need its getter. The independent MIST0210 remains. No recommendation here to require both errors.

## Part 2. Sample history

### First, the changes without a cited requirement to replace the old result

The clearest concern is **DropSemantics §13**. The new output is consistent with the new program, but the query now reaches a field through a different route. The old and new assertions can disagree. Second, **RazorComponents** was taken out entirely. That withdrawal was explicit. For the other review cases, the programs themselves explain the new numbers. Neither changed inputs nor a ticket number proves that removing the former observation was necessary.

I used `git log --cc --numstat --since=2026-10-01T00:00:00` on the baseline and separately on all of `samples/`, at the audited commit. I inspected the relevant parent diffs, messages, provenance, program bodies and specs. Dates are committer dates. The supplied grant covers this task only, so cited task IDs below come from those records. I could not check other Carbonek discussions. “No citation” concerns the inspected evidence. It makes no claim about intent or private approvals.

| Baseline path history | Changes | Changes with removals | Minus lines |
|---|---:|---:|---:|
| Oct 1 through audit | 130 | 22 | 164 |
| Dec 1 through audit | 71 | 17 | 119 |

Of those 164 minus lines, **21** accompany eight changes of experiment without a cited requirement to replace the old result, **11** are the Razor withdrawal, **19** are corrections, **95** follow recorded decisions or contracts and **18** repeat earlier edits. These are my readings. I found no basis to attribute intent. The two corrections most like accepting new compiler output on unchanged expressions are `58f2676df` and `205b978c8`. Both follow directly from the program. The enum and flags changes also deserve scrutiny because the expected results change on existing expressions. The corresponding requirements settle them.

The 164 include 144 lines in 19 non-merge changes, two new lines replaced at the readonly foreach merge, and 18 repeated deletions at the flags and Razor merges. A minus line can be a blank, a heading or half of a replacement. Only **RazorComponents** lost its V2 reference and RunDemo call. Adding after an unterminated final line explains the other apparent reference deletions.

The directory scan gives **65 entries** including conservative extras such as comment edits, end-of-file changes, merges and the retired sample harness. It excludes policy and documentation, the separate retired AllFeatures.out and pure additions. A merge can take an entire file unchanged from one parent. I count the originating edit once in that case and identify the additional directory-level integrations below. I also checked combined merge patches for independent resolutions.

The following extracts are historical evidence from Git. Each heading links to the commit. Minus lines belong to parent one, plus lines to the commit. The two ranges in each hunk give the old and new line numbers and counts. Zero means no counterpart at that point. I show hunks with removals and include relocated replacements where needed. In source extracts paths are relative to samples. Expand the source to check a reading. Purely repeated merges point back to the original edits.


#### 2026-12-25 · [`48c1338b1`](https://github.com/LynxStar/MistLang/commit/48c1338b1fe116202f31bb8f564e589d6f7fac5a) · Review

**MIST-4507: Leave a query main binds to Enumerable as it is**

MIST-4507 says forcing previously delegate-bound queries into trees broke valid programs. The DropSemantics §13 provenance and the same commit’s drop-semantics example record the replacement. Neither requires removing the old check. The preceding 63d7aaddb explicitly promised to keep the field open and retain an expression tree. In the parent’s DropSemantics/Program.mist:303–321, isSecond tests for held-2. The captured field is named field, so only the fallback for held-1 matches. I expect the parent’s True, count 1, released False and one release after leaving. Drop-semantics §6.5 requires that lifetime but does not choose the LINQ binding. Under Enumerable the tree check would instead be False even if count and lifetime were right. The new predicate takes the sole holder’s intact field directly. Expect a visible tree, count 1, Broken false and one Seal release after leaving. This changes what the sample can catch. Keep the old route in view separately.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -1634 +1634 @@
-  query passing a field: True 1, released False
+  query passing a field: True 1, broken False
@@ -1636 +1636 @@
-  SharedResource(field).Drop() called
+  Seal.Drop() called
```

<details>
<summary>Source changes · DropSemantics</summary>

```diff
DropSemantics/Program.mist
@@ -90 +90 @@
-public relevant class ResourceHolder
+public relevant class Seal
@@ -92 +92,15 @@
-    public SharedResource Held = new SharedResource("field");
+    public bool Broken;
+
+    public void Drop()
+    {
+        if(!Broken)
+        {
+            Broken = true;
+            Console.WriteLine("  Seal.Drop() called");
+        }
+    }
+}
+
+public relevant class SealHolder
+{
+    public Seal Held = new Seal();
@@ -319,3 +333,5 @@
-        var holder = new ResourceHolder();
-        var passing = Queryable.AsQueryable<SharedResource>(native).Where((r) => isSecond(holder.Held) || r.GetId() == "held-1");
-        Console.WriteLine($"  query passing a field: {passing.ToString().Contains("Where(r => ")} {passing.Count()}, released {holder.Held.IsReleased()}");
+        var holder = new SealHolder();
+        var holders = new System.Collections.Generic.List<SealHolder>();
+        holders.Add(holder);
+        var passing = Queryable.AsQueryable<SealHolder>(holders).Where((h) => IsIntact(h.Held));
+        Console.WriteLine($"  query passing a field: {passing.ToString().Contains("Where(h => ")} {passing.Count()}, broken {holder.Held.Broken}");
```

</details>

#### 2026-12-19 · [`68e7dab72`](https://github.com/LynxStar/MistLang/commit/68e7dab72a696e8e2400dc15a13065907b4f1545) · Review

**Prove transitive lease ancestry for whole loans and returned holders**

The subject says transitive lease ancestry. QualifiedArrayStorage provenance mentions retained loans. Neither calls the old 30 wrong. ReturnBorrowingList adds a write of 111 through Forward(page), then moves a second list returned via an alias. Both borrowing lists should end with an item. The caller should see 111 and drop 111 once. Correct for the added write, but it displaced the untouched-page control.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -2832,2 +2833,3 @@
-caller resumed 30
-drop 30
+list dropped with item
+caller resumed 111
+drop 111
```

#### 2026-12-14 · [`461095090`](https://github.com/LynxStar/MistLang/commit/461095090a9d393e808b95ff6ba079fdc1644016) · Review

**Check qualified storage, conditional extraction and retained loan provenance**

The subject names qualified storage, extraction and loan provenance. No decision requires changing the two labels. UserList.Drop now says item for any occupied first slot. Both lists gain a second page and reverse. Expect both additions to succeed, the occupied message twice, the owning list to release 10 then 8, and borrowed 9 and 11 to remain the callers’ responsibility. This retires the single-page observations here.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -2766 +2766,3 @@
-list dropped with page
+owning list added second page True
+list dropped with item
+drop 10
@@ -2770 +2772,2 @@
-list dropped with page
+list added second page True
+list dropped with item
```

<details>
<summary>Source changes · QualifiedArrayStorage</summary>

```diff
QualifiedArrayStorage/UserList.mist
@@ -5 +5 @@
-public @discipline class UserList<@discipline T> where T : class, linear
+public @discipline class UserList<@discipline T>
@@ -15 +15 @@
-    public bool Add(T value) with borrowed with @discipline(value)
+    public bool Add(T value) with @discipline(value)
@@ -20 +20 @@
-            this.backing[index] = value;
+            this.StoreAt(index, value);
@@ -36 +69 @@
-            Console.WriteLine("list dropped with page");
+            Console.WriteLine("list dropped with item");
```

</details>

#### 2026-12-12 · [`29ed405e8`](https://github.com/LynxStar/MistLang/commit/29ed405e8933c56c135483a303c5103a9b93d62b) · Review

**Bank routed evaluation and closing witness behavior (MIST-2700)**

MIST-2700 and RuntimeDependentValues provenance say to observe payloads, evaluation count and order. No old value is identified as wrong. ClosingArrays formerly read the size 15 three times. It now writes and reads 4, 5 and 6 for each of the six explicit/inferred paths. ClosingContracts increments once, giving two lengths of 16, a first element of 1 and one evaluation. The new Contextual call evaluates Earlier twice before Carry and yields 7 − 1 + 2 + 2 + 3 + 15 = 28. The old pair and arguments gave 27. These are changed experiments.

The same edit replaces direct static writes of 5 and 6 with a static constructor increment and additions of 4 and 5. The old output now checks one initialization per closing.

**AllFeaturesV2.out** · 8 removed
```diff
@@ -2872,2 +2872,2 @@
-literal explicit array arguments: 15, 15, 15
-literal inferred array arguments: 15, 15, 15
+literal explicit array arguments: 4, 5, 6
+literal inferred array arguments: 4, 5, 6
@@ -2883,2 +2883,2 @@
-forwarded literal explicit array arguments: 15, 15, 15
-forwarded literal inferred array arguments: 15, 15, 15
+forwarded literal explicit array arguments: 4, 5, 6
+forwarded literal inferred array arguments: 4, 5, 6
@@ -2889,2 +2889,2 @@
-forwarded capture explicit array arguments: 15, 15, 15
-forwarded capture inferred array arguments: 15, 15, 15
+forwarded capture explicit array arguments: 4, 5, 6
+forwarded capture inferred array arguments: 4, 5, 6
@@ -2925 +2925 @@
-return length expression: 16, 1
+return length expression: 16, 16, 1, 1 evaluation(s)
@@ -3054 +3068,8 @@
-target types in a routed call: carry (27)
+routed ref-returning argument: place carry (35)
+target types in a routed call: earlier earlier carry (28)
+routed generic unit group: pick carry load 0/15 (15)
+routed generic unit group statement: pick carry load 0/15
+routed dependent default: slot carry touch (30)
+routed value before a unit in its carrier: earlier mark carry (17, 1)
+routed span before its carrier: 18 carry
+routed unit in loop headers and lambda: carry start/15 body carry step/15 carry lambda/15
```

<details>
<summary>Source changes · RuntimeDependentValues</summary>

```diff
RuntimeDependentValues/ClosingArrays.mist
@@ -18,2 +18,3 @@
-        var rings = new Array<GridRing<N>, 1>(i => new GridRing<N>());
-        var sizes = new Array<GridSized<N>, 1>(i => new GridFixed<N>());
+        cells[0].count = 4;
+        var rings = new Array<GridRing<N>, 1>(i => new GridRing<N> { count = 5 });
+        var sizes = new Array<GridSized<N>, 1>(i => new GridFixed<N> { Tag = 6 });
@@ -22,2 +23,2 @@
-        Console.WriteLine($"{source} explicit array arguments: {GridCells.FirstOf<N>(cells).Size()}, {GridRings.FirstOf<N>(rings).Size()}, {GridSizedValues.FirstOf<N>(sizes).Size()}");
-        Console.WriteLine($"{source} inferred array arguments: {GridCells.FirstOf(cells).Size()}, {GridRings.FirstOf(rings).Size()}, {GridSizedValues.FirstOf(sizes).Size()}");
+        Console.WriteLine($"{source} explicit array arguments: {GridCells.FirstOf<N>(cells).count}, {GridRings.FirstOf<N>(rings).count}, {GridSizedValues.FirstOf<N>(sizes).ReadTag()}");
+        Console.WriteLine($"{source} inferred array arguments: {GridCells.FirstOf(cells).count}, {GridRings.FirstOf(rings).count}, {GridSizedValues.FirstOf(sizes).ReadTag()}");
@@ -54,2 +55,3 @@
-        var rings = new Array<GridRing<15>, 1>(i => new GridRing<15>());
-        var sizes = new Array<GridSized<15>, 1>(i => new GridFixed<15>());
+        cells[0].count = 4;
+        var rings = new Array<GridRing<15>, 1>(i => new GridRing<15> { count = 5 });
+        var sizes = new Array<GridSized<15>, 1>(i => new GridFixed<15> { Tag = 6 });
@@ -58,2 +60,2 @@
-        Console.WriteLine($"literal explicit array arguments: {GridCells.FirstOf<15>(cells).Size()}, {GridRings.FirstOf<15>(rings).Size()}, {GridSizedValues.FirstOf<15>(sizes).Size()}");
-        Console.WriteLine($"literal inferred array arguments: {GridCells.FirstOf(cells).Size()}, {GridRings.FirstOf(rings).Size()}, {GridSizedValues.FirstOf(sizes).Size()}");
+        Console.WriteLine($"literal explicit array arguments: {GridCells.FirstOf<15>(cells).count}, {GridRings.FirstOf<15>(rings).count}, {GridSizedValues.FirstOf<15>(sizes).ReadTag()}");
+        Console.WriteLine($"literal inferred array arguments: {GridCells.FirstOf(cells).count}, {GridRings.FirstOf(rings).count}, {GridSizedValues.FirstOf(sizes).ReadTag()}");
RuntimeDependentValues/ClosingComposition.mist
@@ -195 +194,0 @@
-        // A boxed derived struct currently misses the unrefined ancestor pattern under Requirement 9.2.
@@ -353 +351,0 @@
-        // MIST0193 rejects holder.P is PointAboveZero and PointBelowTen with type PointBelowTen = SlotPoint { X: < 10 };
RuntimeDependentValues/ClosingContracts.mist
@@ -173 +173,2 @@
-        var first = S.Ones(n + 1);
+        var evaluations = 0;
+        var first = S.Ones(n + ++evaluations);
@@ -176 +177 @@
-        Console.WriteLine($"return length expression: {next.Length}, {next[0]}");
+        Console.WriteLine($"return length expression: {first.Length}, {next.Length}, {next[0]}, {evaluations} evaluation(s)");
RuntimeDependentValues/ClosingOperations.mist
@@ -203,2 +275,9 @@
-        PerClosing<Ring<15>>.Hits = 5;
-        PerClosing<Ring<16>>.Hits = 6;
+        var seven = Blank<WitnessCell<7>>();
+        var captured = Blank<WitnessCell<n>>();
+        Console.WriteLine($"witnessed element storage: {seven[0].Size()}, {seven[1].Value}, {captured[0].Size()}, {captured[1].Value}");
+        var stack = BlankStack<WitnessCell<n>>();
+        Console.WriteLine($"witnessed stack element: {stack.Size()}, {stack.Value}");
+
+        Console.WriteLine($"forwarded closing witness: {ForwardWitness<Ring<15>>(ring)}, {ForwardWitness<Ring<16>>(ring)}");
+        PerClosing<Ring<15>>.Hits += 4;
+        PerClosing<Ring<16>>.Hits += 5;
RuntimeDependentValues/ClosingRoutedCalls.mist
@@ -85 +149 @@
-        ref int place = source.Refer(source.Earlier(), source.Carry(data));
+        ref int place = ForwardResult(source, data);
@@ -91 +155,5 @@
-        var contextual = Contextual(7, (2, void), () => 3, source.Carry(data));
+        Change(ref source.ValuePlace(), source.Carry(data));
+        Console.WriteLine($"routed ref-returning argument:{source.Trace} ({source.Value})");
+
+        source.Trace = "";
+        var contextual = Contextual(7, (-1), (source.Earlier(), (void, source.Earlier())), () => 3, default(string?), source.Carry(data));
@@ -95 +163 @@
-    private static int Contextual<N:ZeroOrPositiveInt>(byte first, (int, string?) pair, func<int> read, int[N] data)
+    private static ref int ForwardResult(RoutedCallSource source, int[] data)
@@ -97 +165,6 @@
-        if (pair.Item2 is void) { return first + pair.Item1 + read() + N; }
+        return ref source.Refer(source.Earlier(), source.Carry(data));
+    }
+
+    private static int Contextual<N:ZeroOrPositiveInt>(byte first, short offset, (int, (string?, int)) pair, func<int> read, string? absent, int[N] data)
+    {
+        if (pair.Item2.Item1 is void && absent is void) { return first + offset + pair.Item1 + pair.Item2.Item2 + read() + N; }
```

</details>

#### 2026-12-12 · [`dab322eb4`](https://github.com/LynxStar/MistLang/commit/dab322eb413e7c933e69979d49dec21e5b14c8f5) · Review

**Bank observable runtime closing dispatch and conversions (MIST-2700)**

MIST-2700 wants distinguishable dispatch and conversions. The RuntimeDependentValues provenance confirms added specialized cases. No ruling against the previous four 15s. The call now supplies 16 to the captured case while the literal stays 15. Size and SlotSize should agree within each pair, hence 15, 15, 16, 16.

**AllFeaturesV2.out** · 1 removed
```diff
@@ -3022 +3066,3 @@
-specialized closing: 15, 15, 15, 15
+specialized closing: 15, 15, 16, 16
+specialized union closings: 5, 7, False, False
+specialized static local function: 5, 16
```

<details>
<summary>Source changes · RuntimeDependentValues</summary>

```diff
RuntimeDependentValues/ClosingUnions.mist
@@ -12,2 +12,6 @@
-type LeftSized = ISized<1>;
-type RightSized = ISized<2>;
+type LeftSized = ISiblingSlot<1>;
+type RightSized = ISiblingSlot<2>;
+
+public abstract ISiblingSlot<N:int> { }
+public class BothSiblings : ISiblingSlot<1>, ISiblingSlot<2> { }
+public class LeftSibling : ISiblingSlot<1> { }
@@ -116 +135 @@
-        LeftSized left = new Both();
+        LeftSized left = new BothSiblings();
RuntimeDependentValues/Program.mist
@@ -293 +311,3 @@
-        ClosingUnions.Specialization(15);
+        ClosingUnions.CoveredWidening(true);
+        ClosingUnions.CoveredWidening(false);
+        ClosingUnions.Specialization(16);
```

</details>

#### 2026-12-12 · [`053997cd3`](https://github.com/LynxStar/MistLang/commit/053997cd39dc725be4193e888a9ccd97bf77c41b) · Review

**Exercise closing conversions and guarded reads in the sample (MIST-2700)**

MIST-2700 and RuntimeDependentValues provenance cite guarded reads and both switch arms. No ruling against the earlier values. Separate pattern and copy reads should each give 4, then 12 on the extra input. Only 4 passes the small conjunction. Each true/false receiver run should give 15 twice. The observations are more discriminating.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -2957 +2972,12 @@
-stampable refinement through pattern and copy: 4
+nested alias allocated on heap and stack: 2, 17, 2, 19
+stampable refinement through pattern: 4
+stampable refinement from a slot copy: 4
+stampable refinements from both conjuncts: 4, 4
+stampable refinement shared by alternatives: 4
+stampable refinement after either guard (True): 4
+stampable refinement after either guard (False): 4
+stampable refinement through pattern: 12
+stampable refinement from a slot copy: 12
+stampable refinement shared by alternatives: 12
+stampable refinement after either guard (True): 12
+stampable refinement after either guard (False): 12
@@ -2970 +2996 @@
-receiver slot through optional and switch: 15, 15
+receiver slot through optional and switch (True): 15, 15
```

<details>
<summary>Source changes · RuntimeDependentValues</summary>

```diff
RuntimeDependentValues/ClosingComposition.mist
@@ -250,5 +268,31 @@
-            var copy = read;
-            if (copy.X > 0 && matched.P.X > 0)
-            {
-                Console.WriteLine($"stampable refinement through pattern and copy: {copy.X}");
-            }
+            Console.WriteLine($"stampable refinement through pattern: {read.X}");
+        }
+
+        PointMark<unknown> holder = new PointMark<point>();
+        GuardedPoint(holder);
+        JoinedPoint(holder, true);
+        JoinedPoint(holder, false);
+    }
+
+    private static void GuardedPoint(PointMark<unknown> holder)
+    {
+        SlotPoint first = holder.P;
+        SlotPoint copy = first;
+        if (copy is PointAboveZero)
+        {
+            PointMark<PointAboveZero> narrowed = holder;
+            Console.WriteLine($"stampable refinement from a slot copy: {narrowed.Read()}");
+        }
+
+        // MIST0193 rejects holder.P is PointAboveZero and PointBelowTen with type PointBelowTen = SlotPoint { X: < 10 };
+        if (holder.P is PointAboveZero and SmallPositivePoint)
+        {
+            PointMark<PointAboveZero> positive = holder;
+            PointMark<SmallPositivePoint> small = holder;
+            Console.WriteLine($"stampable refinements from both conjuncts: {positive.Read()}, {small.Read()}");
+        }
+
+        if (copy is SmallPositivePoint or PointAboveZero)
+        {
+            PointMark<PointAboveZero> shared = holder;
+            Console.WriteLine($"stampable refinement shared by alternatives: {shared.Read()}");
RuntimeDependentValues/ClosingOperations.mist
@@ -128 +128 @@
-        Console.WriteLine($"receiver slot through optional and switch: {optionalLength}, {called}");
+        Console.WriteLine($"receiver slot through optional and switch ({first}): {optionalLength}, {called}");
@@ -132 +132 @@
-        CoalescedDestinations<n>();
+        if (first) { CoalescedDestinations<n>(); }
```

</details>

#### 2026-12-12 · [`09168b139`](https://github.com/LynxStar/MistLang/commit/09168b1394dae336384bc5dc92469cc9c7356868) · Review

**Make runtime-dependent sample coverage observable (MIST-2700)**

MIST-2700 says to expose entry copying and both coalesce destinations. RuntimeDependentValues provenance agrees. No old result is called wrong. The old tuple observation should show changed local copy 9, row value 15, second item 1. The new loop initially split those into 9 and 1, then 15, with 0 and 0 for unfilled storage. See 4461b7359 for the later readonly decision. The receiver still gives 15 twice. The former third 15 becomes a separate destination check, 7 and 0 when present, 7 and 8 when absent.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -2939 +2938,0 @@
-boxed tuple copy: 9, 15, 1
@@ -2944,0 +2944,3 @@
+foreach boxed tuple copy: 9, 1
+foreach source value: 15
+foreach unfilled tuple slot: 0, 0
@@ -2966 +2969,2 @@
-receiver slot through optional, switch and coalesce: 15, 15, 15
+typed with capture: 15
+receiver slot through optional and switch: 15, 15
@@ -2967,0 +2972,2 @@
+coalesced blit with a present target: 7, 0
+coalesced blit with an absent target: 7, 8
```

<details>
<summary>Source changes · RuntimeDependentValues</summary>

```diff
RuntimeDependentValues/ClosingComposition.mist
@@ -131,8 +137,0 @@
-        var pairs = [(ancestor, 1)];
-        foreach ((BaseTag<unknown>, int) row in pairs)
-        {
-            var copy = row.Item1;
-            copy.Value = 9;
-            Console.WriteLine($"boxed tuple copy: {copy.Value}, {row.Item1.Value}, {row.Item2}");
-        }
-
RuntimeDependentValues/ClosingOperations.mist
@@ -125,5 +128 @@
-        var matching = new int[n];
-        int[n]? maybe = matching;
-        S.Blit(matching, maybe ?? matching);
-        var coalesced = matching.Length;
-        Console.WriteLine($"receiver slot through optional, switch and coalesce: {optionalLength}, {called}, {coalesced}");
+        Console.WriteLine($"receiver slot through optional and switch: {optionalLength}, {called}");
```

</details>

#### 2026-11-01 · [`9e9e19449`](https://github.com/LynxStar/MistLang/commit/9e9e19449d5f192c0fcb6c122f768292df4112f9) · Review

**Infer local loans and track mixed selection ownership**

The subject says inferred loans. No decision cited here, though owned-fields §18.4 supports the new loan. The old “copy” was a summary string, so the original and saved text should both show 100. Now the local names the account and Inspect deposits 1 through a loan. Copy first and original second should both show 101. This tests aliasing where the old claim did not.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -1984,2 +1984,2 @@
-[inference] original still live=Account(Original, balance=100)
-[inference] copy=Account(Original, balance=100)
+[inference] copy=Account(Original, balance=101)
+[inference] original still live=Account(Original, balance=101)
```

<details>
<summary>Source changes · Ownership</summary>

```diff
Ownership/Program.mist
@@ -850,3 +849,0 @@
-// PROOF: var infers 'owned' when initialized with new and used for ownership operations
-// PROOF: var infers 'shared' when no ownership operations are needed
-// PROOF: var downgrades from owned to borrowed when the original is still used after
@@ -857 +859,0 @@
-        // 'var x = new Account(...)' — inferred as owned (new yields ownership, Deposit needs borrowed)
@@ -859 +861 @@
-        inferred.Deposit(25);  // requires borrowed → var infers at least owned (satisfies borrowed)
+        inferred.Deposit(25);
@@ -862,2 +864 @@
-        // 'var copy = existingOwned' — would be move if owned, but existingOwned is used later
-        // → inference downgrades copy to clone (shared), existingOwned stays live
+        // The inferred loan aliases the account; its mutation survives the inner scope.
@@ -865 +866,4 @@
-        var copy = original.Summary();  // Summary() returns string (readonly ref on this, no move)
+        {
+            var copy = original;
+            Inspect(copy);
+        }
@@ -867 +870,0 @@
-        Console.WriteLine($"[inference] copy={copy}");
@@ -869 +871,0 @@
-        // 'var simple' — no ownership operations → inferred as shared
@@ -871 +873 @@
-        var alias = simple;  // no move, both can coexist → shared
+        var alias = simple;
```

</details>

#### 2026-11-02 · [`bd904e377`](https://github.com/LynxStar/MistLang/commit/bd904e3776c5619f010a2ae9dd7ffa35d60fb78a) · Rollback

**Revert the Razor components landing (6395c484..54877832)**

The message explicitly withdraws the whole 6395c484..54877832 landing for a compiler-level redesign. No owner or requirement is cited to invalidate the output. The removed Program rendered Counter at zero, two buttons and the nested greeting with zero displays between headings. Those eleven lines including whitespace are expected for the old program. The new orchestrator should print none of them because the call, reference and project are gone. A deliberate loss of coverage, with a recorded engineering reason.

**AllFeaturesV2.out** · 11 removed
```diff
@@ -2586,11 +2585,0 @@
-=== Razor Components ===
-
-
-<h1>Counter</h1>
-
-<p role="status">Current count: 0</p>
-<p>The count is a Int32.</p><p>Never reset.</p><button class="btn btn-primary">Click me</button>
-<button class="btn btn-secondary">Reset</button>
-
-<section class="greeting"><h2>Counter says</h2><div class="body"><em>Nested from the counter.</em></div><p>Shown 0 times.</p></section>
-=== Razor Components Done ===
```

<details>
<summary>Source changes · AllFeaturesV2, RazorComponents</summary>

```diff
AllFeaturesV2/Program.mist
@@ -124 +123,0 @@
-        RazorComponents.Program.RunDemo();
AllFeaturesV2/mist.toml
@@ -106 +105,0 @@
-RazorComponents = { path = "../RazorComponents" }
RazorComponents/Components/Counter.razor
@@ -1,45 +0,0 @@
-@page "/counter"
-
-<PageTitle>Counter</PageTitle>
-
-<h1>Counter</h1>
-
-<p role="status">Current count: @count</p>
-<p>The count is a @(int.Name).</p>
-
-@if (lastReset is void)
-{
-    <p>Never reset.</p>
-}
-else
-{
-    <p>Last reset at count @lastReset.</p>
-}
-
-<button class="btn btn-primary" @onclick="Increment">Click me</button>
-<button class="btn btn-secondary" @onclick="Reset">Reset</button>
-
-<Greeting Title="Counter says" Count="count">
-    <em>Nested from the counter.</em>
-</Greeting>
-
-@code {
-    private int count = 0;
-    private int? lastReset = void;
-
-    private pure int Next(int value)
-    {
-        return value + 1;
-    }
-
-    private void Increment()
-    {
-        count = Next(count);
-    }
-
-    private void Reset()
-    {
-        lastReset = count;
-        count = 0;
-    }
-}
RazorComponents/Components/Greeting.razor
@@ -1,19 +0,0 @@
-<section class="greeting">
-    <h2>@Title</h2>
-    @if (ChildContent is RenderFragment body)
-    {
-        <div class="body">@body</div>
-    }
-    <p>Shown @Count times.</p>
-</section>
-
-@code {
-    [Parameter]
-    public string Title { get; set; } = "Hello";
-
-    [Parameter]
-    public int Count { get; set; }
-
-    [Parameter]
-    public RenderFragment? ChildContent { get; set; }
-}
RazorComponents/Components/_Imports.razor
@@ -1,2 +0,0 @@
-@using Microsoft.AspNetCore.Components.Web
-@using RazorComponents.Components
RazorComponents/Program.mist
@@ -1,40 +0,0 @@
-// RazorComponents -- the razor-components fixture banked as a sample (Requirement 13.6): the C# backend
-// translates Components/*.razor into Mist ComponentBase subclasses, and HtmlRenderer renders Counter,
-// with Greeting nested under it, to the HTML a C# Blazor component of the same markup renders.
-// V2-ONLY: written after classic was retired; its lines were captured from v2 and read against the
-// components by hand.
-
-using System;
-using Standard;
-using Microsoft.AspNetCore.Components.Web;
-using Microsoft.Extensions.DependencyInjection;
-using Microsoft.Extensions.Logging;
-using RazorComponents.Components;
-
-namespace RazorComponents;
-
-public class Program
-{
-    public static void RunDemo()
-    {
-        Console.WriteLine("=== Razor Components ===");
-
-        var services = new ServiceCollection();
-        services.AddLogging();
-        var provider = services.BuildServiceProvider();
-        var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
-        var html = await renderer.Dispatcher.InvokeAsync(async () =>
-        {
-            var output = await renderer.RenderComponentAsync<Counter>();
-            return output.ToHtmlString();
-        });
-        Console.WriteLine(html);
-
-        Console.WriteLine("=== Razor Components Done ===");
-    }
-
-    public static void Main(string[] args)
-    {
-        RunDemo();
-    }
-}
RazorComponents/mist.toml
@@ -1,4 +0,0 @@
-name = "RazorComponents"
-
-[framework_references]
-"Microsoft.AspNetCore.App" = true
```

</details>

### Corrections that the programs support

#### 2026-12-12 · [`58f2676df`](https://github.com/LynxStar/MistLang/commit/58f2676df00cf7dfbeaf16675209cc9cc938860e) · Correction

**Record corrected awaiting optional sample output (MIST-2672)**

MIST-2672 and RuntimeDependentValues provenance call these corrected. See also 910b2e72d and 4156e234f on retaining writes. The original 053997cd3 banked the stale values. No separate owner ruling cited. ClosingAsync.mist lines 5–35 mutate the same narrowed struct slot and return its new value. The direct await, awaited lambda and lift finish before the read, so both columns should give 9, 11 and 17 respectively. The old second column kept 5, 5 and 13. The unchanged synchronous control gives 13 twice.

**AllFeaturesV2.out** · 3 removed
```diff
@@ -3054,2 +3054,2 @@
-narrowed optional across await: 9, 5
-narrowed optional in async lambda: 11, 5
+narrowed optional across await: 9, 9
+narrowed optional in async lambda: 11, 11
@@ -3057 +3057 @@
-narrowed optional in async lift: 17, 13
+narrowed optional in async lift: 17, 17
```

#### 2026-12-12 · [`205b978c8`](https://github.com/LynxStar/MistLang/commit/205b978c872529c7468ce2b09352bc85ef45a4f3) · Correction

**Bank routed call order and locations after MIST-1621 delivery**

The message ties the bank to MIST-1621. RuntimeDependentValues provenance specifies reading the capture only on the present path. The old version came from dab322eb4. No owner ruling cited. ClosingEvaluation resets Trace before UseConditional with void. That call must skip both the Size getter and TouchAfterDelay. Finish still appends use. Only the present path should say slot async use. The old extra slot on the absent path exposed eager evaluation.

**AllFeaturesV2.out** · 1 removed
```diff
@@ -3050 +3050,5 @@
-promoted conditional unit captures: slot async use | slot use
+promoted conditional unit captures: slot async use | use
+routed receiver across await: select earlier await (17, 17, 0)
+routed ref argument across await: select await (19, 19, 8)
+routed ref result: earlier carry (17, 20)
+target types in a routed call: carry (27)
```

#### 2026-11-15 · [`dc116a46b`](https://github.com/LynxStar/MistLang/commit/dc116a46bc92f41da55aaed5610fa15975b3fbf0) · Correction

**Make three samples build standalone and make two sample proofs real**

MIST-1424 and NestedScoping provenance replace canned descriptions with values from real members. Rule 2 requires this proof. The earlier text described declarations even if execution was broken. Expect the two point coordinates, actual action and description, named bolt, both nested factory/configuration results, distinct wrappers, enum and qualified calls shown below. MIST-1418 also replaces a Mist helper with a real CLR in-parameter call in ClrRefInterop. Three standalone Main additions leave RunDemo intact.

**AllFeaturesV2.out** · 15 removed
```diff
@@ -380 +380 @@
-  Outer.NestedPoint(x, y) struct nested in class
+  Outer.NestedPoint x=3, y=4
@@ -382 +382 @@
-  Outer.IAction abstract type nested in class
+  Outer.IAction.Execute() = moved to (1, 2)
@@ -384 +384 @@
-  Outer.Describable abstract type nested in class
+  Outer.Describable.Describe() = Move by 11 steps
@@ -388 +388 @@
-  ContainerStruct.Item declared (see NestedInStruct.mist, readonly emitter limitation)
+  ContainerStruct.Item named bolt
@@ -390 +390 @@
-  IFactory.DefaultProduct declared (see NestedInAbstract.mist)
+  IFactory.DefaultProduct (class in abstract type)
@@ -392 +392 @@
-  Serializable.Config declared (see NestedInAbstract.mist)
+  Serializable.Config (class in abstract type)
@@ -396 +396,2 @@
-  Box<T>.Wrapper nested in generic parent (exercised internally via DemoWrapper)
+  Box<Int32>.Wrapper holding 42
+  Box<String>.Wrapper holding text
@@ -405,8 +406,8 @@
-  NestedScoping.Outer contains Inner, NestedPoint, IAction, Describable, Status
-  Verified via Outer.DemoClassInClass(): Outer.Inner (class in class)
---- 15. Qualified name references from within parent ---
-  Inner.Hello() called from Outer.DemoClassInClass()
-  Status.Active called from Outer.DemoEnumInClass()
-  Entry.Kind(), Metadata.Kind(), Category.System called from Registry.DemoSiblings()
-  Level4.Depth() called from Level3.UseLevel4()
-  All verified: Outer.Inner (class in class)
+  NestedScoping.Outer.Inner.Hello() = Outer.Inner (class in class)
+  NestedScoping.Outer.Status.Pending = Pending
+--- 15. Qualified name references from outside the parent ---
+  Outer.Inner.Hello() = Outer.Inner (class in class)
+  Outer.Status.Active = Active
+  Outer.NestedPoint x=7, y=8; Outer.IAction moved to (7, 8)
+  Registry.Entry.Kind() = Registry.Entry, Registry.Category.Plugin = Plugin
+  Level1.Level2.Level3.Level4.Depth() = Level1.Level2.Level3.Level4 (4 levels deep)
```

<details>
<summary>Source changes · ClrRefInterop, NestedScoping</summary>

```diff
ClrRefInterop/Program.mist
@@ -28 +29 @@
-        // [in-param] Call a method with in parameter (projected as ref)
+        // [in-param] Call InParamFixture.DoubleValue(in int) — projected as ref, emitter writes 'in'
@@ -30 +31 @@
-        int doubled = ReadAndDouble(ref x);
+        int doubled = new InParamFixture().DoubleValue(ref x);
@@ -50,6 +50,0 @@
-    // Helper that wraps a CLR 'in' parameter method for demonstration
-    private static int ReadAndDouble(ref int val)
-    {
-        return val * 2;
-    }
-
NestedScoping/NestedInAbstract.mist
@@ -1,5 +0,0 @@
-// These declarations are in a separate file because having top-level
-// abstract types with nested types in the same file as the Program class
-// triggers the entry point detection bug (MIST_TC_0017). In a separate file,
-// they compile and emit correctly, proving the parser and C# emitter handle
-// these patterns.
NestedScoping/NestedInStruct.mist
@@ -2,4 +1,0 @@
-// NOTE: The C# emitter incorrectly marks methods on nested classes inside
-// structs with the `readonly` modifier. To work around this, the nested class
-// only declares fields (no methods). The nested class is correctly parsed,
-// registered in the semantic model, and emitted inside the struct in C#.
NestedScoping/Program.mist
@@ -6 +6 @@
-//   6. Class in struct (see NestedInStruct.mist — readonly emitter limitation)
+//   6. Class in struct (see NestedInStruct.mist)
@@ -72,2 +83,2 @@
-        // Proves the struct is registered in the parent's scope
-        return "Outer.NestedPoint(x, y) struct nested in class";
+        NestedPoint p = new NestedPoint(3, 4);
+        return $"Outer.NestedPoint x={p.x}, y={p.y}";
@@ -78,2 +89,2 @@
-        // Proves the abstract type is registered in the parent's scope
-        return "Outer.IAction abstract type nested in class";
+        IAction action = new Move(new NestedPoint(1, 2));
+        return $"Outer.IAction.Execute() = {action.Execute()}";
@@ -84,2 +95,2 @@
-        // Proves the abstract type (formerly interface) is registered in the parent's scope
-        return "Outer.Describable abstract type nested in class";
+        Describable described = new Move(new NestedPoint(5, 6));
+        return $"Outer.Describable.Describe() = {described.Describe()}";
@@ -126,3 +136,0 @@
-// NOTE: Calling Box<int>.DemoWrapper() from outside triggers a pre-existing
-// entry point detection bug with constructed generic types. The nested type
-// is exercised from within the parent's own static method.
@@ -134 +142,9 @@
-        public static string Info() { return "Box<T>.Wrapper (nested in generic parent, T accessible via scope chain)"; }
+        private T held;
+
+        public Wrapper(T value) { held = value; }
+
+        public string Info()
+        {
+            Type parameter = T;
+            return $"Box<{parameter.Name}>.Wrapper holding {held}";
+        }
@@ -137 +153 @@
-    public static string DemoWrapper()
+    public static string DemoWrapper(T value)
@@ -139 +155 @@
-        return Wrapper.Info();
+        return new Wrapper(value).Info();
@@ -273 +289 @@
-        Console.WriteLine("  ContainerStruct.Item declared (see NestedInStruct.mist, readonly emitter limitation)");
+        Console.WriteLine($"  {new ContainerStruct("bolt").Held().Label()}");
@@ -277 +293 @@
-        Console.WriteLine("  IFactory.DefaultProduct declared (see NestedInAbstract.mist)");
+        Console.WriteLine($"  {IFactory.DefaultProduct.Label()}");
@@ -281 +297 @@
-        Console.WriteLine("  Serializable.Config declared (see NestedInAbstract.mist)");
+        Console.WriteLine($"  {Serializable.Config.Format()}");
@@ -289 +305,2 @@
-        Console.WriteLine("  Box<T>.Wrapper nested in generic parent (exercised internally via DemoWrapper)");
+        Console.WriteLine($"  {Box<int>.DemoWrapper(42)}");
+        Console.WriteLine($"  {Box<string>.DemoWrapper("text")}");
@@ -306,2 +323,2 @@
-        Console.WriteLine("  NestedScoping.Outer contains Inner, NestedPoint, IAction, Describable, Status");
-        Console.WriteLine($"  Verified via Outer.DemoClassInClass(): {Outer.DemoClassInClass()}");
+        Console.WriteLine($"  NestedScoping.Outer.Inner.Hello() = {NestedScoping.Outer.Inner.Hello()}");
+        Console.WriteLine($"  NestedScoping.Outer.Status.Pending = {NestedScoping.Outer.Status.Pending}");
@@ -310,6 +327,8 @@
-        Console.WriteLine("--- 15. Qualified name references from within parent ---");
-        Console.WriteLine("  Inner.Hello() called from Outer.DemoClassInClass()");
-        Console.WriteLine("  Status.Active called from Outer.DemoEnumInClass()");
-        Console.WriteLine("  Entry.Kind(), Metadata.Kind(), Category.System called from Registry.DemoSiblings()");
-        Console.WriteLine("  Level4.Depth() called from Level3.UseLevel4()");
-        Console.WriteLine($"  All verified: {Outer.DemoClassInClass()}");
+        Console.WriteLine("--- 15. Qualified name references from outside the parent ---");
+        Outer.NestedPoint corner = new Outer.NestedPoint(7, 8);
+        Outer.IAction move = new Outer.Move(corner);
+        Console.WriteLine($"  Outer.Inner.Hello() = {Outer.Inner.Hello()}");
+        Console.WriteLine($"  Outer.Status.Active = {Outer.Status.Active}");
+        Console.WriteLine($"  Outer.NestedPoint x={corner.x}, y={corner.y}; Outer.IAction {move.Execute()}");
+        Console.WriteLine($"  Registry.Entry.Kind() = {Registry.Entry.Kind()}, Registry.Category.Plugin = {Registry.Category.Plugin}");
+        Console.WriteLine($"  Level1.Level2.Level3.Level4.Depth() = {Level1.Level2.Level3.Level4.Depth()}");
```

</details>

### Changes supported by a requirement or recorded decision

#### 2026-12-24 · [`fa8f2703e`](https://github.com/LynxStar/MistLang/commit/fa8f2703e9d07507e99295e14a0bfe91f45c037b) · Contract

**Emit integral constant enums natively and preserve Mist conversions and defaults**

The subject cites native storage. The old identity-preserving JSON contract at 359aa5d83 was revised the same day. The first-match rule is explicit in enums §9.7 at 5cf686886, already present at this commit, and §§9.1, 9.4 in the later native documentation e767d68a3. No owner attribution in the message. Settings should serialize Mode and Door as 2 and 1, Heading as a Value object. The input now supplies numeric 1. Again on equal-valued Level.Base must return Low and both serialized Twin points select Left. The prior Member distinction is lost by specification. The EnumObjects provenance claim about distinguishing equal members by name is misleading for JSON.

**AllFeaturesV2.out** · 4 removed
```diff
@@ -3422 +3422 @@
-json {"Mode":{"Value":2},"Heading":{"Value":"N"},"Door":{"Value":1}}
+json {"Mode":2,"Heading":{"Value":"N"},"Door":1}
@@ -3428 +3428 @@
-again {"Value":1,"Member":"Base"} Base
+again {"Value":1} Low
@@ -3430,2 +3430,2 @@
-again {"Value":{"X":1},"Member":"Left"} Left
-again {"Value":{"X":1},"Member":"Right"} Right
+again {"Value":{"X":1}} Left
+again {"Value":{"X":1}} Left
```

<details>
<summary>Source changes · EnumObjects</summary>

```diff
EnumObjects/Program.mist
@@ -97 +97 @@
-        if(JsonSerializer.Deserialize<List<Mode?>>("[null,{\"Value\":1}]") is List<Mode?> modes)
+        if(JsonSerializer.Deserialize<List<Mode?>>("[null,1]") is List<Mode?> modes)
```

</details>

#### 2026-12-25 · [`3d0d53bc0`](https://github.com/LynxStar/MistLang/commit/3d0d53bc0709237ae148f18b7731e4679c8d1f3d) · Contract

**Match flags by containment and analyze their pattern spaces (MIST-4396)**

MIST-4396 implements packed-types §9.1 and §9.5. The old flags-enums exact-match rule is superseded. ReadWrite contains Read, so is succeeds and the first Read arm wins twice. Its “read only” label now overstates the test. Exactness needs §9.7. No change to the sample source in this commit.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -3386 +3386 @@
-is Read: False, Read is on: True
+is Read: True, Read is on: True
@@ -3388 +3388 @@
-switch: read only, can write, something else
+switch: read only, read only, something else
```

#### 2026-12-25 · [`f92af5a8c`](https://github.com/LynxStar/MistLang/commit/f92af5a8cc91b2e552b301056e329a2491461d67) · Contract

**Complete packed enum storage, migration, newtypes, samples and book (MIST-4396)**

MIST-4396 migrates ClrFlags under packed-types §§9–12 and the replacement banner on flags-enums. The old singleton flag array spelling is retired. An empty array still selects many, the written Read value selects one. The old labels described old syntax. The old ClrFlags provenance still describes brackets.

**AllFeaturesV2.out** · 1 removed
```diff
@@ -3341 +3341 @@
-overloads: [] gives many, [Read] gives one
+overloads: [] gives many, Read gives one
```

<details>
<summary>Source changes · ClrFlags</summary>

```diff
ClrFlags/Program.mist
@@ -1,4 +1 @@
-// ClrFlags -- a .NET enum marked [Flags] holds several answers in one number (flags-enums Requirements 2 to 11).
-// An array literal builds a value, brackets read or change one flag, and foreach visits the flags that are on.
-// V2-ONLY: written after classic was retired; its lines were captured from v2 and read against the
-// program by hand. It opens no file, and every number it prints is formatted alike in every culture.
+// Flag updates select the containing value; no individual bit is a reference.
@@ -14 +11 @@
-[AttributeUsage([AttributeTargets.Class, AttributeTargets.Method], Inherited = false)]
+[AttributeUsage((AttributeTargets.Class | AttributeTargets.Method), Inherited = false)]
@@ -17 +14 @@
-    public FileAccess Access = [];
+    public FileAccess Access = default;
@@ -26 +23 @@
-[Mark([FileAccess.Read, FileAccess.Write, FileAccess.Read], Access = [FileAccess.Write, [FileAccess.Read]])]
+[Mark([FileAccess.Read, FileAccess.Write, FileAccess.Read], Access = FileAccess.Write | FileAccess.Read)]
@@ -33 +30 @@
-    private FileAccess rights = [FileAccess.Read];
+    private FileAccess rights = (FileAccess.Read);
@@ -49 +46 @@
-    public FileAccess Plain { get; set; } = [];
+    public FileAccess Plain { get; set; } = default;
@@ -103 +100 @@
-        return [FileAccess.Read, FileAccess.Write];
+        return (FileAccess.Read | FileAccess.Write);
@@ -110,6 +107,6 @@
-        FileAttributes both = [FileAttributes.ReadOnly, FileAttributes.Hidden];
-        FileAttributes more = [both, FileAttributes.System];
-        FileAttributes nested = [[FileAttributes.System, FileAttributes.Hidden], FileAttributes.Hidden];
-        FileAttributes none = [];
-        FileAccess unnamedNone = [];
-        FileAccess combined = [FileAccess.ReadWrite];
+        FileAttributes both = (FileAttributes.ReadOnly | FileAttributes.Hidden);
+        FileAttributes more = (both | FileAttributes.System);
+        FileAttributes nested = FileAttributes.System | FileAttributes.Hidden;
+        FileAttributes none = default;
+        FileAccess unnamedNone = default;
+        FileAccess combined = (FileAccess.ReadWrite);
@@ -124 +121 @@
-        FileAccess spoken = [Say("write", FileAccess.Write), Say("read", FileAccess.Read)];
+        FileAccess spoken = Say("write", FileAccess.Write) | Say("read", FileAccess.Read);
@@ -132,2 +129,2 @@
-        var typed = (FileAccess)[FileAccess.Read, FileAccess.Write];
-        FileAccess? present = [FileAccess.Write];
+        var typed = FileAccess.Read | FileAccess.Write;
+        FileAccess? present = (FileAccess.Write);
@@ -135,5 +132,5 @@
-        FileAccess fallback = missing ?? [FileAccess.Read, FileAccess.Write];
-        FileAccess kept = present ?? [FileAccess.Read];
-        FileAccess[] rows = [[FileAccess.Read, FileAccess.Write], []];
-        string | FileAccess either = [FileAccess.Read, FileAccess.Write];
-        func<FileAccess> make = () => [FileAccess.Write, FileAccess.Read];
+        FileAccess fallback = missing ?? (FileAccess.Read | FileAccess.Write);
+        FileAccess kept = present ?? (FileAccess.Read);
+        FileAccess[] rows = [FileAccess.Read | FileAccess.Write, default];
+        string | FileAccess either = (FileAccess.Read | FileAccess.Write);
+        func<FileAccess> make = () => (FileAccess.Write | FileAccess.Read);
@@ -142 +139 @@
-        Console.WriteLine($"argument: {Text([FileAccess.Write, FileAccess.Read])}");
+        Console.WriteLine($"argument: {Text((FileAccess.Write | FileAccess.Read))}");
@@ -159,3 +156,3 @@
-            0 => [],
-            1 => [FileAccess.Read],
-            _ => [FileAccess.Read, FileAccess.Write]
+            0 => default,
+            1 => (FileAccess.Read),
+            _ => (FileAccess.Read | FileAccess.Write)
@@ -187 +184 @@
-        FileAccess joined = [];
+        FileAccess joined = default;
@@ -190 +187 @@
-            joined[one] = true;
+            joined |= one;
@@ -198 +195 @@
-        Console.WriteLine($"overloads: [] gives {Show([])}, [Read] gives {Show([FileAccess.Read])}");
+        Console.WriteLine($"overloads: [] gives {Show([])}, Read gives {Show(FileAccess.Read)}");
@@ -205,2 +202,2 @@
-        FileAccess access = [FileAccess.Read];
-        FileAccess nothing = [];
+        FileAccess access = (FileAccess.Read);
+        FileAccess nothing = default;
@@ -208 +205 @@
-        vault.Plain = [FileAccess.Write];
+        vault.Plain = (FileAccess.Write);
@@ -210,5 +207,5 @@
-        Console.WriteLine($"Read: {access[FileAccess.Read]}, Write: {access[FileAccess.Write]}");
-        Console.WriteLine($"ReadWrite needs both: {access[FileAccess.ReadWrite]}, {Both()[FileAccess.ReadWrite]}");
-        Console.WriteLine($"a literal index: {access[[FileAccess.Read, FileAccess.Write]]}");
-        Console.WriteLine($"a property: {vault.Plain[FileAccess.Write]}");
-        Console.WriteLine($"an index with nothing on: {access[nothing]}");
+        Console.WriteLine($"Read: {access is FileAccess.Read}, Write: {access is FileAccess.Write}");
+        Console.WriteLine($"ReadWrite needs both: {access is FileAccess.ReadWrite}, {Both() is FileAccess.ReadWrite}");
+        Console.WriteLine($"a literal index: {access is FileAccess.ReadWrite}");
+        Console.WriteLine($"a property: {vault.Plain is FileAccess.Write}");
+        Console.WriteLine($"an index with nothing on: {(access & nothing) == nothing}");
@@ -217 +214,3 @@
-        bool on = Say("value", FileAccess.ReadWrite)[Say("index", FileAccess.Write)];
+        FileAccess value = Say("value", FileAccess.ReadWrite);
+        FileAccess wanted = Say("index", FileAccess.Write);
+        bool on = (value & wanted) == wanted;
@@ -223 +222 @@
-        target[flags] = false;
+        target &= ~flags;
@@ -230 +229 @@
-        FileAttributes now = [FileAttributes.ReadOnly, FileAttributes.Hidden];
+        FileAttributes now = (FileAttributes.ReadOnly | FileAttributes.Hidden);
@@ -232,2 +231,2 @@
-        now[FileAttributes.Hidden] = false;
-        now[FileAttributes.System] = true;
+        now &= ~ FileAttributes.Hidden;
+        now |= FileAttributes.System;
@@ -237 +236 @@
-        now[[FileAttributes.Hidden, FileAttributes.Archive]] = true;
+        now |= (FileAttributes.Hidden | FileAttributes.Archive);
@@ -240 +239 @@
-        TurnOff(ref now, [FileAttributes.ReadOnly, FileAttributes.System]);
+        TurnOff(ref now, (FileAttributes.ReadOnly | FileAttributes.System));
@@ -243,3 +242,3 @@
-        FileAttributes[] rows = [[], [FileAttributes.Hidden]];
-        rows[0][FileAttributes.Archive] = true;
-        rows[1][FileAttributes.Hidden] = false;
+        FileAttributes[] rows = [default, FileAttributes.Hidden];
+        rows[0] |= FileAttributes.Archive;
+        rows[1] &= ~ FileAttributes.Hidden;
@@ -249,2 +248,2 @@
-        listed.Add([FileAttributes.Hidden]);
-        listed[0][FileAttributes.System] = true;
+        listed.Add((FileAttributes.Hidden));
+        listed[0] |= FileAttributes.System;
@@ -253 +252,2 @@
-        bool given = now[FileAttributes.Directory] = true;
+        now |= FileAttributes.Directory;
+        bool given = true;
@@ -258,2 +258,2 @@
-        options.AttributesToSkip[FileAttributes.Hidden] = false;
-        options.AttributesToSkip[FileAttributes.Temporary] = true;
+        options.AttributesToSkip &= ~ FileAttributes.Hidden;
+        options.AttributesToSkip |= FileAttributes.Temporary;
@@ -265 +265 @@
-        access[FileAccess.Write] = true;
+        access |= FileAccess.Write;
@@ -272 +272 @@
-        vault.Plain = [FileAccess.Write];
+        vault.Plain = (FileAccess.Write);
@@ -278 +278,3 @@
-        vault.Plain[FileAccess.Read] = await OpenLater(vault);
+        bool on = await OpenLater(vault);
+        if(on) { vault.Plain |= FileAccess.Read; }
+        else { vault.Plain &= ~FileAccess.Read; }
@@ -286,5 +288,9 @@
-        SayVault("receiver", vault).Rights[Say("index", FileAccess.Write)] = SayBool("value", true);
-        vault.Rights[FileAccess.Read] = false;
-
-        FileAccess access = [FileAccess.Read];
-        access[FileAccess.Read] = AddWrite(ref access);
+        Vault selected = SayVault("receiver", vault);
+        FileAccess wanted = Say("index", FileAccess.Write);
+        bool on = SayBool("value", true);
+        if(on) { selected.Rights |= wanted; }
+        vault.Rights &= ~ FileAccess.Read;
+
+        FileAccess access = (FileAccess.Read);
+        bool onNow = AddWrite(ref access);
+        if(!onNow) { access &= ~FileAccess.Read; }
@@ -301 +307 @@
-        FileAccess access = [FileAccess.ReadWrite];
+        FileAccess access = (FileAccess.ReadWrite);
@@ -307 +313 @@
-        FileAttributes found = [FileAttributes.Archive, FileAttributes.ReadOnly, FileAttributes.System];
+        FileAttributes found = (FileAttributes.Archive | FileAttributes.ReadOnly | FileAttributes.System);
@@ -310,2 +316,2 @@
-            found[FileAttributes.Hidden] = true;
-            found[FileAttributes.Archive] = false;
+            found |= FileAttributes.Hidden;
+            found &= ~ FileAttributes.Archive;
@@ -318 +324 @@
-        FileAccess nothing = [];
+        FileAccess nothing = default;
@@ -331,3 +337,3 @@
-        FileAttributes first = [FileAttributes.ReadOnly, FileAttributes.Hidden];
-        FileAttributes second = [FileAttributes.Hidden, FileAttributes.ReadOnly];
-        FileAccess access = [FileAccess.Write, FileAccess.Read];
+        FileAttributes first = (FileAttributes.ReadOnly | FileAttributes.Hidden);
+        FileAttributes second = (FileAttributes.Hidden | FileAttributes.ReadOnly);
+        FileAccess access = (FileAccess.Write | FileAccess.Read);
@@ -337 +343 @@
-        Console.WriteLine($"with a literal: {first == [FileAttributes.Hidden, FileAttributes.ReadOnly]}, {[] == first}");
+        Console.WriteLine($"with a literal: {first == (FileAttributes.Hidden | FileAttributes.ReadOnly)}, {default(FileAttributes) == first}");
@@ -346 +352 @@
-            _ when access[FileAccess.Write] => "can write",
+            _ when access is FileAccess.Write => "can write",
@@ -355 +361 @@
-        FileAccess access = [FileAccess.Read, FileAccess.Write];
+        FileAccess access = (FileAccess.Read | FileAccess.Write);
@@ -357 +363 @@
-        Console.WriteLine($"is Read: {access is FileAccess.Read}, Read is on: {access[FileAccess.Read]}");
+        Console.WriteLine($"is Read: {access is FileAccess.Read}, Read is on: {access is FileAccess.Read}");
@@ -359 +365 @@
-        Console.WriteLine($"switch: {Describe([FileAccess.Read])}, {Describe(access)}, {Describe([])}");
+        Console.WriteLine($"switch: {Describe((FileAccess.Read))}, {Describe(access)}, {Describe(default)}");
@@ -371 +377 @@
-        FileAttributes found = [FileAttributes.ReadOnly, FileAttributes.Hidden, FileAttributes.Archive];
+        FileAttributes found = (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.Archive);
@@ -374 +380 @@
-        FileAttributes known = loaded ?? [];
+        FileAttributes known = loaded ?? default;
@@ -389 +395 @@
-        FileAttributes strange = (FileAttributes)1073741824 ?? [];
+        FileAttributes strange = (FileAttributes)1073741824 ?? default;
@@ -392 +398 @@
-        FileAttributes mixed = [strange, FileAttributes.Hidden, FileAttributes.ReadOnly];
+        FileAttributes mixed = (strange | FileAttributes.Hidden | FileAttributes.ReadOnly);
@@ -399,2 +405,2 @@
-        mixed[FileAttributes.Hidden] = false;
-        mixed[FileAttributes.ReadOnly] = false;
+        mixed &= ~ FileAttributes.Hidden;
+        mixed &= ~ FileAttributes.ReadOnly;
@@ -431 +437 @@
-        NumberStyles styles = [NumberStyles.AllowLeadingWhite, NumberStyles.AllowThousands];
+        NumberStyles styles = (NumberStyles.AllowLeadingWhite | NumberStyles.AllowThousands);
@@ -435 +441 @@
-            [NumberStyles.AllowHexSpecifier, NumberStyles.AllowLeadingWhite],
+            (NumberStyles.AllowHexSpecifier | NumberStyles.AllowLeadingWhite),
@@ -441 +447 @@
-}
+}
\ No newline at end of file
```

</details>

#### 2026-12-12 · [`4461b7359`](https://github.com/LynxStar/MistLang/commit/4461b7359c6daac36b230d107e4b4a8096446ca2) · Decision

**Merge main through MIST-2715 into runtime-dependent-values (MIST-2718)**

The merge message explicitly says owner-approved readonly foreach rewrite (MIST-2718), also recorded in RuntimeDependentValues provenance. Write the array element instead of the readonly iteration copy. The row should stay 15 and 1, the source should become 9. This reverses the mutation, not the copy rule.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -3018,2 +3018,2 @@
-foreach boxed tuple copy: 9, 1
-foreach source value: 15
+foreach boxed tuple copy: 15, 1
+foreach source value: 9
```

<details>
<summary>Source changes · RuntimeDependentValues</summary>

```diff
RuntimeDependentValues/ClosingComposition.mist
@@ -206 +206 @@
-            row.Item1.SetValue(9);
+            pairs[0].Item1.SetValue(9);
```

</details>

#### 2026-12-10 · [`249e92cfd`](https://github.com/LynxStar/MistLang/commit/249e92cfdffa664874320cdfc5f86acf638713fd) · Contract

**Check generic field containment at its declaration**

The same commit amends substructural-field-discipline §4.1–2. A generic field must admit every possible closing. Either former bound permits linear, which those owners cannot hold. Sections 10 and 12 now drop a linear holder of the affine or linear token. Section 11 drops a concrete relevant box. Token identities remain 10, 11 and 12. The provenance table records this change.

**AllFeaturesV2.out** · 7 removed
```diff
@@ -1637,2 +1637,2 @@
---- 10. Generic affine box with affine type argument ---
-  AffineBox<T>.Drop()
+--- 10. Linear generic owner holds an affine token ---
+  LinearHolder<T>.Drop()
@@ -1640,2 +1640 @@
---- 11. Generic relevant box with relevant type argument ---
-  RelevantBox<T>.Drop()
+--- 11. Relevant owner holds a relevant token ---
@@ -1643,3 +1642,3 @@
---- 12. Linear satisfies affine constraint ---
-  AffineBoxWithLinear.Drop()
-  AffineBox<T>.Drop()
+  RelevantBox.Drop()
+--- 12. Linear token satisfies the same affine constraint ---
+  LinearHolder<T>.Drop()
```

<details>
<summary>Source changes · SubstructuralFieldDiscipline</summary>

```diff
SubstructuralFieldDiscipline/Program.mist
@@ -128,3 +128 @@
-// PROOF: generic affine container requires 'where T : affine' for field of type T
-// PROOF: affine constraint allows T to be used as a field in an affine container
-public affine class AffineBox<T> where T : affine
+public linear class LinearHolder<T> where T : affine
@@ -133 +131 @@
-    public AffineBox(owned T value) { this.Value = value; }
+    public LinearHolder(owned T value) { this.Value = value; }
@@ -136 +134 @@
-        Console.WriteLine("  AffineBox<T>.Drop()");
+        Console.WriteLine("  LinearHolder<T>.Drop()");
@@ -140,3 +138 @@
-// PROOF: generic relevant container requires 'where T : relevant' for field of type T
-// PROOF: relevant constraint allows T to be used as a field in a relevant container
-public relevant class RelevantBox<T> where T : relevant
+public relevant class RelevantBox
@@ -144 +140 @@
-    T Value;
+    RelevantToken Value;
@@ -146 +142 @@
-    public RelevantBox(T value) { this.Value = value; this.Dropped = false; }
+    public RelevantBox(RelevantToken value) { this.Value = value; this.Dropped = false; }
@@ -151,16 +147 @@
-        Console.WriteLine("  RelevantBox<T>.Drop()");
-    }
-}
-
-
-// PROOF: linear type argument satisfies affine constraint (exactly-once ⊆ at-most-once)
-public affine class AffineBoxWithLinear
-{
-    AffineBox<LinearToken> Boxed;
-    public AffineBoxWithLinear(int id)
-    {
-        this.Boxed = new AffineBox<LinearToken>(new LinearToken(id));
-    }
-    public void Drop()
-    {
-        Console.WriteLine("  AffineBoxWithLinear.Drop()");
+        Console.WriteLine("  RelevantBox.Drop()");
@@ -267,2 +248 @@
-        Console.WriteLine("--- 10. Generic affine box with affine type argument ---");
-        with (var box = new AffineBox<AffineToken>(new AffineToken(10)))
+        Console.WriteLine("--- 10. Linear generic owner holds an affine token ---");
@@ -270 +250 @@
-            // PROOF: AffineBox<AffineToken> is valid — AffineToken satisfies 'where T : affine'
+            var box = new LinearHolder<AffineToken>(new AffineToken(10));
@@ -273 +253 @@
-        Console.WriteLine("--- 11. Generic relevant box with relevant type argument ---");
+        Console.WriteLine("--- 11. Relevant owner holds a relevant token ---");
@@ -275,2 +255 @@
-            var box = new RelevantBox<RelevantToken>(new RelevantToken(11));
-            // PROOF: RelevantBox<RelevantToken> is valid — RelevantToken satisfies 'where T : relevant'
+            var box = new RelevantBox(new RelevantToken(11));
@@ -279,2 +258 @@
-        Console.WriteLine("--- 12. Linear satisfies affine constraint ---");
-        with (var holder = new AffineBoxWithLinear(12))
+        Console.WriteLine("--- 12. Linear token satisfies the same affine constraint ---");
@@ -282 +260 @@
-            // PROOF: LinearToken satisfies 'where T : affine' — exactly-once ⊆ at-most-once
+            var box = new LinearHolder<LinearToken>(new LinearToken(12));
```

</details>

#### 2026-12-04 · [`73ca9226e`](https://github.com/LynxStar/MistLang/commit/73ca9226ee30cfc0101b7706643b36b049b06240) · Contract

**Keep the ownership demonstrations within the v3 rules**

The message cites v3. Ownership-v3 §20.1 explicitly supersedes drop-semantics §5.8 on replacing the installed holder. Therefore ResourceTransfer §15 cannot be run as written. The old trace distinguished installed 29 from replacement 30 and both releases. Removal is justified. Ownership passes a clone to AcceptOwned so the original stays usable.

**AllFeaturesV2.out** · 6 removed
```diff
@@ -2423,6 +2422,0 @@
---- 15. Reassigning the holder leaves the installed instance in context ---
-  SeeInstalled sees Token(29)
-  holder now sees Token(30)
-  Token(29) released
-  owning with left
-  Token(30) released
```

<details>
<summary>Source changes · Ownership, ResourceTransfer</summary>

```diff
Ownership/Program.mist
@@ -329 +329 @@
-        AcceptOwned(v);
+        AcceptOwned(v.Clone());
ResourceTransfer/Program.mist
@@ -214,3 +213,0 @@
-        Console.WriteLine("--- 15. Reassigning the holder leaves the installed instance in context ---");
-        ReassignHolder();
-
@@ -336,12 +332,0 @@
-
-    public static void ReassignHolder()
-    {
-        var holder = new Token(29);
-        with(holder)
-        {
-            holder = new Token(30);
-            SeeInstalled();
-            Console.WriteLine($"  holder now sees Token({holder.Id})");
-        }
-        Console.WriteLine("  owning with left");
-    }
```

</details>

#### 2026-12-04 · [`4b04bd4a9`](https://github.com/LynxStar/MistLang/commit/4b04bd4a930309b921a60ef3e7a018e90ec50fb5) · Contract

**Import the ownership-v3 samples and baseline**

Ownership-v3 §§1–6, 7–10, 14, 16 and especially 17.1–4 authorize this migration. The Ownership, AutomaticClone and SubstructuralFieldDiscipline provenance rows identify part of it. See the breakdown below. This is the largest deletion, 71 old lines, including entire behaviors that the new rules disallow. Later ResultFoundation/Resources.mist:51–100 again exercises projected and wrapped tokens, without reproducing the old nested success and owned error pair.

| Old observations | Reading against ownership-v3 at the edit |
|---|---|
| SubstructuralFieldDiscipline §§3, 4, 6, 13, 15 | Linear or affine storage loses relevant, ordinary mutable and Task fields. A linear argument cannot enter the relevant box this way. §§4, 5 and 16 explain the gaps. §16 of the sample separately takes the optional ValueTask before awaiting. |
| Ownership non-owned bindings, provenance, clone, move, owned field, sibling loans, receiver and struct copy | §§1–4 and 17 remove ordinary parents with owned fields and shared mutable sources. Widget and text examples yield to owned Engine values. Config now clones explicitly. Watch the two lost implicit-clone checks. The new exchange examples observe a default left behind, an independent sibling, a loan, replacement cleanup and moving versus lending patterns under §§7–10. |
| Purity and AutomaticClone | §§3, 6 and 17 eliminate frozen ordinary List and shared Point as sources. The old list lengths 2 and 3 and shared and plain clone paths disappear. The borrowed copy still gives 2099 with the source at 99. |
| ResultFoundation | §§14.3 and 17.2 authorize a temporary union. The old nested success 8, propagated error 9, projected token 6 and owned box 7 no longer run in that form. The surviving 2, 3, 5 and 4 paths now exercise union matching. Equal text there cannot prove Result handling. |
| Source with retained stdout | AsyncDropChaining, DropSemantics and ResourceTransfer make ownership explicit, including a moving pattern. ReadonlyLocals changes the holder to owned. NewtypeClones and OpenUnions remove owned result annotations from ordinary clones. See §§1, 6 and 17. |

**AllFeaturesV2.out** · 71 removed
```diff
@@ -1626,5 +1625,0 @@
---- 3. Linear container holds relevant field ---
-  LinearHoldsRelevant.Drop()
-  RelevantToken(3).Drop()
---- 4. Linear container holds unrestricted field ---
-  LinearHoldsPlain.Drop()
@@ -1634,2 +1628,0 @@
---- 6. Affine container holds unrestricted field ---
-  AffineHoldsPlain.Drop()
@@ -1654,4 +1646,0 @@
---- 13. Linear satisfies relevant constraint ---
-  RelevantBoxWithLinear.Drop()
-  RelevantBox<T>.Drop()
-  LinearToken(13).Drop()
@@ -1662,4 +1650,0 @@
---- 15. Task<T> stored in linear container ---
-  LinearTaskHolder<T>.Resolve()
-  result=99
-  LinearTaskHolder<T>.Drop()
@@ -1893,8 +1877,0 @@
-[non-owned-binding] readonly method=10
-[non-owned-binding] describe=Widget(10, alpha)
-[non-owned-binding] field from method=Widget(10, label-1)
-[non-owned-binding] field from move=Widget(10, label-2)
-[non-owned-binding] field from clone=Widget(10, shared-label)
-[non-owned-binding] shared still usable=shared-label
-[non-owned-binding] after move=Widget(10, shared-label)
-[non-owned-binding] unrestricted mutable call=Widget(99, shared)
@@ -1905,4 +1882,4 @@
-[provenance] initial=Container(Inner=Widget(1, first))
-[provenance] after replace=Container(Inner=Widget(2, second))
-[provenance] c2=Container(Inner=Widget(3, third))
-[iclonable] shared=Config(Timeout=30, Host=localhost)
+[provenance] initial=Container(Inner=Engine(Rpm=1, Temp=10))
+[provenance] after replace=Container(Inner=Engine(Rpm=2, Temp=20))
+[provenance] c2=Container(Inner=Engine(Rpm=3, Temp=30))
+[iclonable] source=Config(Timeout=30, Host=localhost)
@@ -1910 +1887 @@
-[iclonable] shared after modify=Config(Timeout=60, Host=localhost)
+[iclonable] source after modify=Config(Timeout=60, Host=localhost)
@@ -1912,5 +1889,3 @@
-[iclonable] implicit clone=Config(Timeout=60, Host=localhost)
-[iclonable] shared after second modify=Config(Timeout=90, Host=localhost)
-[iclonable] implicit clone unaffected=Config(Timeout=60, Host=localhost)
-[iclonable] vault from shared=Vault(Setting=Config(Timeout=90, Host=localhost))
-[iclonable] shared after host change=Config(Timeout=90, Host=remote)
+[iclonable] source after second modify=Config(Timeout=90, Host=localhost)
+[iclonable] vault from source=Vault(Setting=Config(Timeout=90, Host=localhost))
+[iclonable] source after host change=Config(Timeout=90, Host=remote)
@@ -1949 +1924 @@
-[move] after owned-to-unrestricted=Engine(Rpm=4000, Temp=110)
+[move] after owned-to-inferred=Engine(Rpm=4000, Temp=110)
@@ -1956,9 +1930,0 @@
-[owned-field] initial=Document(v1: Hello, world)
-[owned-field] after update=Document(v2: Updated content)
-[owned-field] after bump=Document(v3: Updated content)
-[owned-field] direct assign=Document(v3: Direct assignment)
-[owned-field] cloned=Document(v3: Cloned content)
-[owned-field] shared still alive=Cloned content
-[owned-field] version set=Document(v99: Cloned content)
-[owned-field] shared write=Document(v2: shared-updated)
-[owned-field] shared clone-read=shared-updated
@@ -1968,11 +1934,12 @@
-[partial-move] extracted=alpha
-[partial-move] right still live=beta
-[partial-move] cloned from right=beta
-[partial-move] right after clone=beta
-[partial-move] left restored=restored
-[partial-move] both live, left=restored, right=beta
-[field-lending] frozen left=alpha
-[field-lending] right during freeze=beta
-[field-lending] right after write=modified-during-freeze
-[field-lending] left after freeze ends=alpha
-[field-lending] both live again, left=alpha, right=modified-during-freeze
+[partial-move] taken=Engine(Rpm=100, Temp=10)
+[partial-move] left holds its default=Engine(Rpm=0, Temp=0)
+[partial-move] right still live=Engine(Rpm=200, Temp=20)
+[partial-move] clone of right changed=Engine(Rpm=1200, Temp=120)
+[partial-move] right after clone=Engine(Rpm=200, Temp=20)
+[partial-move] left restored=Engine(Rpm=105, Temp=10)
+[partial-move] replaced default=Engine(Rpm=0, Temp=0)
+[field-lending] frozen left=Engine(Rpm=300, Temp=30)
+[field-lending] right during freeze=Engine(Rpm=400, Temp=40)
+[field-lending] right after write=Engine(Rpm=450, Temp=45)
+[field-lending] frozen left unchanged=Engine(Rpm=300, Temp=30)
+[field-lending] left written after freeze ends=Engine(Rpm=301, Temp=30)
@@ -1982 +1949 @@
-[this-tier] shared summary=Account(Bob, balance=200)
+[this-tier] inferred summary=Account(Bob, balance=200)
@@ -1989,2 +1956,24 @@
-[struct-copy] original plain=7, owned=1
-[struct-copy] original plain=99, owned=1
+[slot-borrow] rotated out Session(1)
+[slot-borrow] caller's local now holds Session(2)
+[slot-borrow] rotated out Session(1)
+[slot-borrow] desk's field now holds Session(2)
+[slot-borrow] narrowed to Session(3)
+[slot-borrow] cleared Session(3)
+[slot-borrow] tested again after the call: empty
+[exchange] popped 3, 2, 1; empty after=True
+[exchange] swapped left=Engine(Rpm=20, Temp=2) right=Engine(Rpm=10, Temp=1)
+[exchange] replace result used: Page(1) out, Page(2) in
+[page] Page(2) released
+[exchange] after the replace statement
+[exchange] replace result dropped: Page(3) in
+[page] Page(1) released
+[page] Page(3) released
+[exchange] logger scope ended
+[pattern] leased Page(7)
+[pattern] lender still holds Page(7)
+[pattern] consumed Page(7)
+[page] Page(7) released
+[pattern] after the moving pattern
+[pattern] moved Page(8) into the branch
+[page] Page(8) released
+[pattern] after the branch
@@ -2287,2 +2275,0 @@
-[core] Size(xs)=2
-[core] Size(xs) after Add=3
@@ -2638,5 +2624,0 @@
-nested payload=8
-drop=8
-success=8
-owned error=9
-drop=9
@@ -2650,4 +2631,0 @@
-payload=6
-drop=6
-success=6
-owned=7
@@ -2770,3 +2748 @@
-  local: shared=99 mine=1
-  plain parameter copy=1099 shared=99
-  borrowed parameter copy=2099 shared=99 label=a
+  borrowed parameter copy=2099 source=99 label=a
```

<details>
<summary>Source changes · AsyncDropChaining, AutomaticClone, DropSemantics, NewtypeClones, OpenUnions, Ownership, Purity, ReadonlyLocals, ResourceTransfer, ResultFoundation, SubstructuralFieldDiscipline</summary>

```diff
AsyncDropChaining/Program.mist
@@ -61 +61 @@
-    public ResourceHandle Drop()
+    public owned ResourceHandle Drop()
AutomaticClone/Program.mist
@@ -7 +7 @@
-public class Point
+public owned class Point
@@ -19 +19 @@
-public class Style
+public owned class Style
@@ -49 +49 @@
-public struct Margin
+public owned struct Margin
@@ -61 +61 @@
-public class Box<T>
+public owned class Box<T> where T : owned
@@ -65 +65 @@
-    public Box(T value)
+    public Box(owned T value)
@@ -71 +71 @@
-public class Holder<T>
+public owned class Holder<T> where T : owned
@@ -125 +125 @@
-public class Animal
+public owned class Animal
@@ -165 +165 @@
-public class InferredStyle
+public owned class InferredStyle
@@ -177 +177 @@
-    public static Holder<U> Wrap<U>(owned U item)
+    public static owned Holder<U> Wrap<U>(owned U item) where U : owned
@@ -182,7 +181,0 @@
-    public static int FromPlain(Point p)
-    {
-        owned Point mine = p;
-        mine.X = mine.X + 1000;
-        return mine.X;
-    }
-
@@ -196 +189 @@
-    public static string Keep(Animal a)
+    public static string Keep(borrowed Animal a)
@@ -212,6 +205,3 @@
-        var shared = new Point(1, "a");
-        owned Point mine = shared;
-        shared.X = 99;
-        Console.WriteLine($"  local: shared={shared.X} mine={mine.X}");
-        Console.WriteLine($"  plain parameter copy={FromPlain(shared)} shared={shared.X}");
-        Console.WriteLine($"  borrowed parameter copy={FromBorrowed(shared)} shared={shared.X} label={shared.Label}");
+        var source = new Point(1, "a");
+        source.X = 99;
+        Console.WriteLine($"  borrowed parameter copy={FromBorrowed(source)} source={source.X} label={source.Label}");
@@ -230 +220 @@
-        Animal held = new Dog(4, "Rex");
+        owned Animal held = new Dog(4, "Rex");
@@ -251 +241 @@
-        owned var inferredCopy = inferred;
+        owned var inferredCopy = inferred.Clone();
DropSemantics/Program.mist
@@ -38 +38 @@
-    public LinearBox(T value)
+    public LinearBox(owned T value)
@@ -44 +44 @@
-    public T Drop()
+    public owned T Drop()
@@ -128 +128 @@
-    public static void ConsumeHandle(FileHandle h)
+    public static void ConsumeHandle(owned FileHandle h)
@@ -134 +134 @@
-    public static FileHandle PassThrough(FileHandle h)
+    public static owned FileHandle PassThrough(owned FileHandle h)
@@ -291 +291 @@
-    public static FileHandle KeepOrReplace(int fd, bool keep)
+    public static owned FileHandle KeepOrReplace(int fd, bool keep)
NewtypeClones/Program.mist
@@ -97 +97 @@
-    public owned Tiger Clone()
+    public Tiger Clone()
@@ -126 +126 @@
-    public owned Lion Clone()
+    public Lion Clone()
@@ -197 +197 @@
-    public owned Cell<T> Clone()
+    public Cell<T> Clone()
@@ -266 +266 @@
-    public owned Lynx Clone()
+    public Lynx Clone()
@@ -311 +311 @@
-    public owned Node<T> Clone()
+    public Node<T> Clone()
@@ -336 +336 @@
-    public owned Link Clone()
+    public Link Clone()
OpenUnions/Program.mist
@@ -197 +197 @@
-    public owned Held<K> Clone()
+    public Held<K> Clone()
Ownership/Program.mist
@@ -1,2 +0,0 @@
-// ─── Owned binding of a NON-OWNED type (restricted access) ────────────────────
-
@@ -34,40 +31,0 @@
-// PROOF: Non-owned type in owned binding has readonly-only method access
-// PROOF: Direct field assignment with provenance is permitted
-// PROOF: Field assignment accepts owned-returning method, moved local, and IClonable source
-// PROOF: The SAME type in an unrestricted binding retains full mutable access
-public class NonOwnedBindingDemo
-{
-    public static owned string MakeLabel(int n)
-    {
-        return $"label-{n}";
-    }
-
-    public static void Run()
-    {
-        owned var w = new Widget(10, "alpha");
-
-        var val = w.GetValue();
-        Console.WriteLine($"[non-owned-binding] readonly method={val}");
-        Console.WriteLine($"[non-owned-binding] describe={w.Describe()}");
-
-        w.Label = MakeLabel(1);
-        Console.WriteLine($"[non-owned-binding] field from method={w.Describe()}");
-
-        owned string moved = MakeLabel(2);
-        w.Label = moved;
-        Console.WriteLine($"[non-owned-binding] field from move={w.Describe()}");
-
-        var sharedLabel = "shared-label";
-        w.Label = sharedLabel;
-        Console.WriteLine($"[non-owned-binding] field from clone={w.Describe()}");
-        Console.WriteLine($"[non-owned-binding] shared still usable={sharedLabel}");
-
-        owned var w2 = w;
-        Console.WriteLine($"[non-owned-binding] after move={w2.Describe()}");
-
-        var shared = new Widget(50, "shared");
-        shared.SetValue(99);
-        Console.WriteLine($"[non-owned-binding] unrestricted mutable call={shared.Describe()}");
-    }
-}
-
@@ -131 +89 @@
-    Widget Inner;
+    Engine Inner;
@@ -133 +91 @@
-    public Container(owned Widget inner)
+    public Container(owned Engine inner)
@@ -143 +101 @@
-    public void Replace(owned Widget replacement)
+    public void Replace(owned Engine replacement)
@@ -157 +115 @@
-        owned var c = new Container(new Widget(1, "first"));
+        owned var c = new Container(new Engine(1, 10));
@@ -160 +118 @@
-        owned var replacement = new Widget(2, "second");
+        owned var replacement = new Engine(2, 20);
@@ -164 +122 @@
-        owned var c2 = new Container(new Widget(3, "third"));
+        owned var c2 = new Container(new Engine(3, 30));
@@ -171 +129 @@
-public class Config : IClonable<Config>
+public owned class Config : IClonable<Config>
@@ -193,2 +150,0 @@
-// PROOF: IClonable bridges shared-to-owned
-// PROOF: Clone() produces a fresh owned value from a non-owned source
@@ -196,2 +151,0 @@
-// PROOF: Implicit clone — assigning a non-owned source to an owned binding auto-inserts Clone()
-// PROOF: Implicit clone fires at owned-parameter boundary and owned-field assignment
@@ -222,2 +176,2 @@
-        var shared = new Config(30, "localhost");
-        Console.WriteLine($"[iclonable] shared={shared.Describe()}");
+        var source = new Config(30, "localhost");
+        Console.WriteLine($"[iclonable] source={source.Describe()}");
@@ -225 +179 @@
-        owned var myConfig = shared.Clone();
+        owned var myConfig = source.Clone();
@@ -228,2 +182,2 @@
-        shared.Timeout = 60;
-        Console.WriteLine($"[iclonable] shared after modify={shared.Describe()}");
+        source.Timeout = 60;
+        Console.WriteLine($"[iclonable] source after modify={source.Describe()}");
@@ -232,6 +186,2 @@
-        owned Config implicitClone = shared;
-        Console.WriteLine($"[iclonable] implicit clone={implicitClone.Describe()}");
-
-        shared.Timeout = 90;
-        Console.WriteLine($"[iclonable] shared after second modify={shared.Describe()}");
-        Console.WriteLine($"[iclonable] implicit clone unaffected={implicitClone.Describe()}");
+        source.Timeout = 90;
+        Console.WriteLine($"[iclonable] source after second modify={source.Describe()}");
@@ -239,2 +189,2 @@
-        owned var vault = new ConfigVault(shared);
-        Console.WriteLine($"[iclonable] vault from shared={vault.Describe()}");
+        owned var vault = new ConfigVault(source.Clone());
+        Console.WriteLine($"[iclonable] vault from source={vault.Describe()}");
@@ -242,2 +192,2 @@
-        shared.Host = "remote";
-        Console.WriteLine($"[iclonable] shared after host change={shared.Describe()}");
+        source.Host = "remote";
+        Console.WriteLine($"[iclonable] source after host change={source.Describe()}");
@@ -246 +196 @@
-        vault.Replace(shared);
+        vault.Replace(source.Clone());
@@ -347 +297 @@
-public struct Vec2
+public owned struct Vec2
@@ -444 +394 @@
-// PROOF: Move from owned to unrestricted makes source dead
+// PROOF: Move from owned into an inferred local makes source dead
@@ -462 +412 @@
-        Console.WriteLine($"[move] after owned-to-unrestricted={e4.Describe()}");
+        Console.WriteLine($"[move] after owned-to-inferred={e4.Describe()}");
@@ -491,77 +440,0 @@
-// ─── Owned fields on a NON-OWNED type (jagged ownership) ──────────────────────
-
-public class Document
-{
-    // Owned field — only mutatable through an owned binding
-    public owned string Content;
-
-    public int Version;
-
-    public Document(owned string content, int version)
-    {
-        this.Content = content;
-        this.Version = version;
-    }
-
-    // This method mutates an owned field → requires owned binding at call site
-    public void UpdateContent(owned string newContent)
-    {
-        this.Content = newContent;
-        this.Version = this.Version + 1;
-    }
-
-    public void BumpVersion()
-    {
-        this.Version = this.Version + 1;
-    }
-
-    public string Describe()
-    {
-        return $"Document(v{Version}: {Content})";
-    }
-}
-
-// PROOF: Non-owned type with owned field — provenance enforced on writes
-// PROOF: BumpVersion only mutates non-owned field — no owned semantics involved
-// PROOF: Owned field provenance is enforced in constructor
-// PROOF: Jagged ownership — owned and non-owned fields coexist
-// PROOF: Shared parent can write to owned field (provenance satisfied)
-// PROOF: Shared parent can clone-read from owned field (IClonable)
-// PROOF: Owned parent can move out of owned field (partial move)
-public class OwnedFieldDemo
-{
-    public static void Run()
-    {
-        owned var doc = new Document("Hello, world", 1);
-        Console.WriteLine($"[owned-field] initial={doc.Describe()}");
-
-        doc.UpdateContent("Updated content");
-        Console.WriteLine($"[owned-field] after update={doc.Describe()}");
-
-        doc.BumpVersion();
-        Console.WriteLine($"[owned-field] after bump={doc.Describe()}");
-
-        owned var freshContent = "Direct assignment";
-        doc.Content = freshContent;
-        Console.WriteLine($"[owned-field] direct assign={doc.Describe()}");
-
-        var shared = "Cloned content";
-        doc.Content = shared;
-        Console.WriteLine($"[owned-field] cloned={doc.Describe()}");
-        Console.WriteLine($"[owned-field] shared still alive={shared}");
-
-        doc.Version = 99;
-        Console.WriteLine($"[owned-field] version set={doc.Describe()}");
-
-        // Shared parent — can write (provenance) and clone-read, but NOT extract
-        var sharedDoc = new Document("shared-hello", 1);
-        sharedDoc.UpdateContent("shared-updated");
-        Console.WriteLine($"[owned-field] shared write={sharedDoc.Describe()}");
-        var readContent = sharedDoc.Content;
-        Console.WriteLine($"[owned-field] shared clone-read={readContent}");
-
-        // WOULD FAIL: owned var stolen = sharedDoc.Content; // cannot move from shared parent
-        // WOULD FAIL: borrowed ref b = sharedDoc.Content;   // cannot borrow from shared parent
-    }
-}
-
@@ -612,72 +484,0 @@
-// ─── Partial moves and field-level state tracking ─────────────────────────────
-
-public class TwoFields
-{
-    public owned string Left;
-    public owned string Right;
-
-    public TwoFields(owned string left, owned string right)
-    {
-        this.Left = left;
-        this.Right = right;
-    }
-}
-
-// PROOF: Moving out of an owned field transitions that field to Moved
-// PROOF: Sibling fields remain accessible after one field is moved out
-// PROOF: Reading an owned field into a shared destination is a move
-// PROOF: Cloning out of an owned field (IClonable fallback) does not move the field
-// PROOF: Restoring a moved field brings it back to Live
-// PROOF: Parent cannot be moved/borrowed/frozen while any field is Moved (composite state)
-public class PartialMoveDemo
-{
-    public static void Run()
-    {
-        owned var pair = new TwoFields("alpha", "beta");
-
-        owned var extracted = pair.Left;
-        Console.WriteLine($"[partial-move] extracted={extracted}");
-
-        Console.WriteLine($"[partial-move] right still live={pair.Right}");
-
-        var cloned = pair.Right;
-        Console.WriteLine($"[partial-move] cloned from right={cloned}");
-        Console.WriteLine($"[partial-move] right after clone={pair.Right}");
-
-        pair.Left = "restored";
-        Console.WriteLine($"[partial-move] left restored={pair.Left}");
-
-        Console.WriteLine($"[partial-move] both live, left={pair.Left}, right={pair.Right}");
-    }
-}
-
-// ─── Field lending and composite state ────────────────────────────────────────
-
-// PROOF: Freezing an owned field transitions it to LentFrozen
-// PROOF: While a field is frozen, sibling fields remain fully accessible
-// PROOF: While a field is frozen, parent composite is LentFrozen (can still be read/frozen)
-// PROOF: Parent-to-child: parent frozen externally blocks child write/borrow/move
-// PROOF: After freeze scope ends, field returns to Live and parent composite is Live
-public class FieldLendingDemo
-{
-    public static void Run()
-    {
-        owned var pair = new TwoFields("alpha", "beta");
-
-        frozen var frozenLeft = pair.Left;
-        Console.WriteLine($"[field-lending] frozen left={frozenLeft}");
-
-        Console.WriteLine($"[field-lending] right during freeze={pair.Right}");
-
-        pair.Right = "modified-during-freeze";
-        Console.WriteLine($"[field-lending] right after write={pair.Right}");
-
-        // WOULD FAIL: pair.Left = "new"; // Left is LentFrozen, cannot write
-        // WOULD FAIL: owned var moved = pair; // parent composite is LentFrozen, cannot move
-
-        Console.WriteLine($"[field-lending] left after freeze ends={pair.Left}");
-
-        Console.WriteLine($"[field-lending] both live again, left={pair.Left}, right={pair.Right}");
-    }
-}
-
@@ -686 +487 @@
-public class Account
+public owned class Account
@@ -722 +522,0 @@
-// PROOF: Shared binding cannot call method requiring borrowed (this-tier mismatch)
@@ -736,4 +536,2 @@
-        // Shared binding — can call Summary() (readonly ref) but NOT Deposit() (borrowed)
-        var shared = new Account("Bob", 200);
-        Console.WriteLine($"[this-tier] shared summary={shared.Summary()}");
-        // WOULD FAIL: shared.Deposit(10); // this-tier mismatch: shared cannot satisfy borrowed
+        var inferred = new Account("Bob", 200);
+        Console.WriteLine($"[this-tier] inferred summary={inferred.Summary()}");
@@ -791 +588,0 @@
-        NonOwnedBindingDemo.Run();
@@ -803 +599,0 @@
-        OwnedFieldDemo.Run();
@@ -809 +605,3 @@
-        StructCopyDemo.Run();
+        SlotBorrowDemo.Run();
+        ExchangeDemo.Run();
+        PatternDemo.Run();
Ownership/StructCopyDemo.mist
@@ -1,33 +0,0 @@
-using Standard;
-
-namespace Ownership;
-
-public struct MixedWidgets
-{
-    public Widget Plain;
-    public owned Widget Own;
-
-    public MixedWidgets(Widget plain, owned Widget own)
-    {
-        this.Plain = plain;
-        this.Own = own;
-    }
-}
-
-public class StructCopyDemo
-{
-    public static void Show(MixedWidgets value)
-    {
-        Console.WriteLine($"[struct-copy] original plain={value.Plain.Value}, owned={value.Own.Value}");
-    }
-
-    public static void Run()
-    {
-        var original = new MixedWidgets(new Widget(7, "plain"), new Widget(1, "owned"));
-        Show(original);
-        owned var copy = original;
-        copy.Plain.Value = 99;
-        copy.Own.Value = 42;
-        Show(original);
-    }
-}
Purity/Program.mist
@@ -39,4 +39 @@
-// PROOF: a pure scope may change what it owns -- a list it built, a Counter it created; `owned` on
-// those bindings states what a local fresh at every assignment already is -- and may read a list it
-// holds frozen, lent from an owned binding. The loan ends with the call, so the owner adds again and
-// the next loan reads the new count.
+// PROOF: a pure scope may change what it owns -- a list it built, a Counter it created.
@@ -47 +44 @@
-        owned var l = new List<int>();
+        var l = new List<int>();
@@ -54,5 +50,0 @@
-    public static pure int Size(frozen List<int> xs)
-    {
-        return xs.Count;
-    }
-
@@ -61 +53 @@
-        owned var c = new Counter(10);
+        var c = new Counter(10);
@@ -70,6 +61,0 @@
-        owned var xs = new List<int>();
-        xs.Add(4);
-        xs.Add(5);
-        Console.WriteLine($"[core] Size(xs)={Size(xs)}");
-        xs.Add(6);
-        Console.WriteLine($"[core] Size(xs) after Add={Size(xs)}");
@@ -197 +183 @@
-        owned var d = new Dial();
+        var d = new Dial();
ReadonlyLocals/Program.mist
@@ -10 +10 @@
-public class Holder
+public owned class Holder
ResourceTransfer/Program.mist
@@ -2 +2 @@
-// holds it: a parameter, a Drop's field, a with scope, a for initializer, a pattern or tuple target, a
+// holds it: a parameter, a Drop's field, a with scope, a for initializer, a tuple target, a
@@ -66 +66 @@
-    public Keeper(Token kept)
+    public Keeper(owned Token kept)
@@ -75 +75 @@
-    public void Use(Token t)
+    public void Use(owned Token t)
@@ -175 +175 @@
-            if (k is Token viewed)
+            if (k is owned Token viewed)
@@ -240 +240 @@
-    public static Token Pass(Token t, bool giveBack)
+    public static owned Token Pass(owned Token t, bool giveBack)
ResultFoundation/Resources.mist
@@ -20,10 +19,0 @@
-public class Box
-{
-    public int Id;
-
-    public Box(int id)
-    {
-        Id = id;
-    }
-}
-
@@ -32 +22 @@
-    public static Result<Token, string> Make(int id)
+    public static owned Token | string Make(int id)
@@ -45,8 +35 @@
-    public static Result<int, string> Consume(Result<Token, string> result)
-    {
-        var token = result!;
-        Console.WriteLine($"payload={token.Id}");
-        return token.Id;
-    }
-
-    public static Result<Result<Token, string>, string> Nested(int id)
+    public static Result<int, string> Consume(owned Token | string result)
@@ -54,9 +37,5 @@
-        return Result<Result<Token, string>, string>.Success(Make(id));
-    }
-
-    public static Result<int, string> ConsumeNested()
-    {
-        var token = Nested(8)!!;
-        Console.WriteLine($"nested payload={token.Id}");
-        return token.Id;
-    }
+        if (result is owned Token token)
+        {
+            Console.WriteLine($"payload={token.Id}");
+            return token.Id;
+        }
@@ -64,4 +43,4 @@
-    public static owned Result<int, Token> OwnedError()
-    {
-        return new Token(9);
-    }
+        if (result is string error)
+        {
+            return error;
+        }
@@ -69,3 +48 @@
-    public static owned Result<int, Token> PropagateOwnedError()
-    {
-        return OwnedError()!;
+        return "unreachable";
@@ -78,9 +54,0 @@
-        Console.WriteLine(Program.Describe(ConsumeNested()));
-        {
-            var result = PropagateOwnedError();
-            if (result.Inspect() is (false, var error))
-            {
-                Console.WriteLine($"owned error={error.Id}");
-                error.Drop();
-            }
-        }
@@ -88 +56 @@
-            var result = Make(2);
+            owned var result = Make(2);
@@ -92,3 +60,2 @@
-            var result = Make(3);
-            var inspected = result.Inspect();
-            if (inspected is (true, var token))
+            owned var result = Make(3);
+            if (result is Token token)
@@ -98 +65 @@
-            else if (inspected is (false, var error))
+            else if (result is string error)
@@ -104,2 +71 @@
-            var inspected = Make(5).Inspect();
-            if (inspected is (true, var token))
+            if (Make(5) is owned Token token)
@@ -110,24 +75,0 @@
-            else if (inspected is (false, var error))
-            {
-                Console.WriteLine(error);
-            }
-        }
-        {
-            var token = new Token(6);
-            var projection = token.AsSuccess();
-            Result<Token, string> result = projection;
-            Console.WriteLine(Program.Describe(Consume(result)));
-        }
-        {
-            owned var box = new Box(7);
-            Result<Box, string> result = box.AsSuccess();
-            var snapshot = result.Inspect();
-            if (snapshot is (true, var payload))
-            {
-                owned var moved = payload;
-                Console.WriteLine($"owned={moved.Id}");
-            }
-            else if (snapshot is (false, var error))
-            {
-                Console.WriteLine(error);
-            }
@@ -136,3 +78,2 @@
-            var result = Make(4);
-            var snapshot = result.Inspect();
-            if (snapshot is (true, var token))
+            owned var result = Make(4);
+            if (result is owned Token token)
@@ -142 +83 @@
-            else if (snapshot is (false, var error))
+            else if (result is string error)
SubstructuralFieldDiscipline/Program.mist
@@ -47 +46,0 @@
-// ─── Linear container: can hold anything ─────────────────────────────────────
@@ -71,22 +69,0 @@
-// PROOF: linear container permits relevant field — exactly-once drop covers relevant's at-least-once need
-public linear class LinearHoldsRelevant
-{
-    RelevantToken Inner;
-    public LinearHoldsRelevant(int id) { this.Inner = new RelevantToken(id); }
-    public void Drop()
-    {
-        Console.WriteLine("  LinearHoldsRelevant.Drop()");
-    }
-}
-
-// PROOF: linear container permits unrestricted field — no constraints on unrestricted
-public linear class LinearHoldsPlain
-{
-    PlainToken Inner;
-    public LinearHoldsPlain(int id) { this.Inner = new PlainToken(id); }
-    public void Drop()
-    {
-        Console.WriteLine("  LinearHoldsPlain.Drop()");
-    }
-}
-
@@ -106,11 +82,0 @@
-// PROOF: affine container permits unrestricted field
-public affine class AffineHoldsPlain
-{
-    PlainToken Inner;
-    public AffineHoldsPlain(int id) { this.Inner = new PlainToken(id); }
-    public void Drop()
-    {
-        Console.WriteLine("  AffineHoldsPlain.Drop()");
-    }
-}
-
@@ -154,2 +120,2 @@
-    public LinearBox(T value) { this.Value = value; }
-    public T Drop()
+    public LinearBox(owned T value) { this.Value = value; }
+    public owned T Drop()
@@ -167 +133 @@
-    public AffineBox(T value) { this.Value = value; }
+    public AffineBox(owned T value) { this.Value = value; }
@@ -189 +154,0 @@
-// ─── Constraint satisfaction: linear satisfies affine and relevant ────────────
@@ -205,18 +169,0 @@
-// PROOF: linear type argument satisfies relevant constraint (exactly-once ⊆ at-least-once)
-public relevant class RelevantBoxWithLinear
-{
-    RelevantBox<LinearToken> Boxed;
-    bool Dropped;
-    public RelevantBoxWithLinear(int id)
-    {
-        this.Boxed = new RelevantBox<LinearToken>(new LinearToken(id));
-        this.Dropped = false;
-    }
-    public void Drop()
-    {
-        if (Dropped) { return; }
-        this.Dropped = true;
-        Console.WriteLine("  RelevantBoxWithLinear.Drop()");
-    }
-}
-
@@ -247,17 +193,0 @@
-// PROOF: Task<T> is relevant — it can also be stored in a linear container
-// PROOF: linear containers hold anything (Requirement 1 AC 1)
-public linear class LinearTaskHolder<T>
-{
-    Task<T> Pending;
-    public LinearTaskHolder(Task<T> task) { this.Pending = task; }
-    public async T Resolve()
-    {
-        Console.WriteLine("  LinearTaskHolder<T>.Resolve()");
-        return await Pending;
-    }
-    public void Drop()
-    {
-        Console.WriteLine("  LinearTaskHolder<T>.Drop()");
-    }
-}
-
@@ -266 +196 @@
-public linear class LinearValueTaskHolder<T>
+public linear class LinearValueTaskHolder<T> where T : owned
@@ -268,3 +198,3 @@
-    ValueTask<T> Pending;
-    public LinearValueTaskHolder(ValueTask<T> task) { this.Pending = task; }
-    public async T Resolve()
+    ValueTask<T>? Pending;
+    public LinearValueTaskHolder(owned ValueTask<T> task) { this.Pending = task; }
+    public owned T? Resolve()
@@ -273 +203,6 @@
-        return await Pending;
+        owned ValueTask<T>? pending := this.Pending;
+        if (pending is owned ValueTask<T> task)
+        {
+            return await task;
+        }
+        return void;
@@ -294 +228,0 @@
-        // 1. Linear container holds all disciplines
@@ -306,10 +239,0 @@
-        Console.WriteLine("--- 3. Linear container holds relevant field ---");
-        {
-            var holder = new LinearHoldsRelevant(3);
-        }
-
-        Console.WriteLine("--- 4. Linear container holds unrestricted field ---");
-        {
-            var holder = new LinearHoldsPlain(4);
-        }
-
@@ -323,5 +246,0 @@
-        Console.WriteLine("--- 6. Affine container holds unrestricted field ---");
-        with (var holder = new AffineHoldsPlain(6))
-        {
-        }
-
@@ -360 +278,0 @@
-        // 5. Constraint satisfaction: linear satisfies affine and relevant
@@ -367,6 +284,0 @@
-        Console.WriteLine("--- 13. Linear satisfies relevant constraint ---");
-        {
-            var holder = new RelevantBoxWithLinear(13);
-            // PROOF: LinearToken satisfies 'where T : relevant' — exactly-once ⊆ at-least-once
-        }
-
@@ -383,8 +294,0 @@
-        Console.WriteLine("--- 15. Task<T> stored in linear container ---");
-        {
-            var holder = new LinearTaskHolder<int>(async { return 99; });
-            // PROOF: Task<int> is relevant, linear container holds anything
-            var result = await holder.Resolve();
-            Console.WriteLine($"  result={result}");
-        }
-
@@ -395 +299 @@
-            var result = await holder.Resolve();
+            var result = holder.Resolve();
```

</details>

#### 2026-11-01 · [`deada8442`](https://github.com/LynxStar/MistLang/commit/deada8442f64766a672092da0ba8905315e6f491) · Decision

**Protect installed linear and affine context values**

The message explicitly records owner approval for ResourceTransfer (MIST-1169/1170/1172/1173). An installed linear value is lent. Token 15 should be observed by SeeScoped, remain held, then be released once on exit. Consuming it inside would give away the installation. See also ownership-v3 §20.

**AllFeaturesV2.out** · 2 removed
```diff
@@ -2386 +2386,2 @@
-  Consume took Token(15)
+  SeeScoped sees Token(15)
+  scoped value read through its context
@@ -2388 +2388,0 @@
-  scoped value handed on inside its with
```

<details>
<summary>Source changes · ResourceTransfer</summary>

```diff
ResourceTransfer/Program.mist
@@ -132 +132 @@
-        HandOnWithBinding();
+        ReadScopedThroughContext();
@@ -230 +230 @@
-    public static void HandOnWithBinding()
+    public static void ReadScopedThroughContext()
@@ -233,2 +233,7 @@
-        Consume(scoped);
-        Console.WriteLine("  scoped value handed on inside its with");
+        SeeScoped();
+        Console.WriteLine("  scoped value read through its context");
+    }
+
+    public static void SeeScoped() with Token t
+    {
+        Console.WriteLine($"  SeeScoped sees Token({t.Id})");
```

</details>

### Merges that repeat changes to the baseline

#### 2026-12-25 · [`1c36969aa`](https://github.com/LynxStar/MistLang/commit/1c36969aab74048f05f3ddb6957ac899a0445d70) · Merge

**Merge origin/main into codex/qualified-array-storage**

Reconciles the list and packed-enum changes. The three lines relative to parent one are the overload label from f92af5a8c and both pattern changes from 3d0d53bc0. Same contract. Relative to parent two, the list update and read gain separate Count guards as in c23a355cf. No third interpretation.

**AllFeaturesV2.out** · 3 removed
```diff
@@ -3419 +3425 @@
-overloads: [] gives many, [Read] gives one
+overloads: [] gives many, Read gives one
@@ -3464 +3470 @@
-is Read: False, Read is on: True
+is Read: True, Read is on: True
@@ -3466 +3472 @@
-switch: read only, can write, something else
+switch: read only, read only, something else
```

<details>
<summary>Source changes · ClrFlags</summary>

```diff
ClrFlags/Program.mist
@@ -1,4 +1 @@
-// ClrFlags -- a .NET enum marked [Flags] holds several answers in one number (flags-enums Requirements 2 to 11).
-// An array literal builds a value, brackets read or change one flag, and foreach visits the flags that are on.
-// V2-ONLY: written after classic was retired; its lines were captured from v2 and read against the
-// program by hand. It opens no file, and every number it prints is formatted alike in every culture.
+// Flag updates select the containing value; no individual bit is a reference.
@@ -14 +11 @@
-[AttributeUsage([AttributeTargets.Class, AttributeTargets.Method], Inherited = false)]
+[AttributeUsage((AttributeTargets.Class | AttributeTargets.Method), Inherited = false)]
@@ -17 +14 @@
-    public FileAccess Access = [];
+    public FileAccess Access = default;
@@ -26 +23 @@
-[Mark([FileAccess.Read, FileAccess.Write, FileAccess.Read], Access = [FileAccess.Write, [FileAccess.Read]])]
+[Mark([FileAccess.Read, FileAccess.Write, FileAccess.Read], Access = FileAccess.Write | FileAccess.Read)]
@@ -33 +30 @@
-    private FileAccess rights = [FileAccess.Read];
+    private FileAccess rights = (FileAccess.Read);
@@ -49 +46 @@
-    public FileAccess Plain { get; set; } = [];
+    public FileAccess Plain { get; set; } = default;
@@ -103 +100 @@
-        return [FileAccess.Read, FileAccess.Write];
+        return (FileAccess.Read | FileAccess.Write);
@@ -110,6 +107,6 @@
-        FileAttributes both = [FileAttributes.ReadOnly, FileAttributes.Hidden];
-        FileAttributes more = [both, FileAttributes.System];
-        FileAttributes nested = [[FileAttributes.System, FileAttributes.Hidden], FileAttributes.Hidden];
-        FileAttributes none = [];
-        FileAccess unnamedNone = [];
-        FileAccess combined = [FileAccess.ReadWrite];
+        FileAttributes both = (FileAttributes.ReadOnly | FileAttributes.Hidden);
+        FileAttributes more = (both | FileAttributes.System);
+        FileAttributes nested = FileAttributes.System | FileAttributes.Hidden;
+        FileAttributes none = default;
+        FileAccess unnamedNone = default;
+        FileAccess combined = (FileAccess.ReadWrite);
@@ -124 +121 @@
-        FileAccess spoken = [Say("write", FileAccess.Write), Say("read", FileAccess.Read)];
+        FileAccess spoken = Say("write", FileAccess.Write) | Say("read", FileAccess.Read);
@@ -132,2 +129,2 @@
-        var typed = (FileAccess)[FileAccess.Read, FileAccess.Write];
-        FileAccess? present = [FileAccess.Write];
+        var typed = FileAccess.Read | FileAccess.Write;
+        FileAccess? present = (FileAccess.Write);
@@ -135,5 +132,5 @@
-        FileAccess fallback = missing ?? [FileAccess.Read, FileAccess.Write];
-        FileAccess kept = present ?? [FileAccess.Read];
-        FileAccess[] rows = [[FileAccess.Read, FileAccess.Write], []];
-        string | FileAccess either = [FileAccess.Read, FileAccess.Write];
-        func<FileAccess> make = () => [FileAccess.Write, FileAccess.Read];
+        FileAccess fallback = missing ?? (FileAccess.Read | FileAccess.Write);
+        FileAccess kept = present ?? (FileAccess.Read);
+        FileAccess[] rows = [FileAccess.Read | FileAccess.Write, default];
+        string | FileAccess either = (FileAccess.Read | FileAccess.Write);
+        func<FileAccess> make = () => (FileAccess.Write | FileAccess.Read);
@@ -142 +139 @@
-        Console.WriteLine($"argument: {Text([FileAccess.Write, FileAccess.Read])}");
+        Console.WriteLine($"argument: {Text((FileAccess.Write | FileAccess.Read))}");
@@ -159,3 +156,3 @@
-            0 => [],
-            1 => [FileAccess.Read],
-            _ => [FileAccess.Read, FileAccess.Write]
+            0 => default,
+            1 => (FileAccess.Read),
+            _ => (FileAccess.Read | FileAccess.Write)
@@ -187 +184 @@
-        FileAccess joined = [];
+        FileAccess joined = default;
@@ -190 +187 @@
-            joined[one] = true;
+            joined |= one;
@@ -198 +195 @@
-        Console.WriteLine($"overloads: [] gives {Show([])}, [Read] gives {Show([FileAccess.Read])}");
+        Console.WriteLine($"overloads: [] gives {Show([])}, Read gives {Show(FileAccess.Read)}");
@@ -205,2 +202,2 @@
-        FileAccess access = [FileAccess.Read];
-        FileAccess nothing = [];
+        FileAccess access = (FileAccess.Read);
+        FileAccess nothing = default;
@@ -208 +205 @@
-        vault.Plain = [FileAccess.Write];
+        vault.Plain = (FileAccess.Write);
@@ -210,5 +207,5 @@
-        Console.WriteLine($"Read: {access[FileAccess.Read]}, Write: {access[FileAccess.Write]}");
-        Console.WriteLine($"ReadWrite needs both: {access[FileAccess.ReadWrite]}, {Both()[FileAccess.ReadWrite]}");
-        Console.WriteLine($"a literal index: {access[[FileAccess.Read, FileAccess.Write]]}");
-        Console.WriteLine($"a property: {vault.Plain[FileAccess.Write]}");
-        Console.WriteLine($"an index with nothing on: {access[nothing]}");
+        Console.WriteLine($"Read: {access is FileAccess.Read}, Write: {access is FileAccess.Write}");
+        Console.WriteLine($"ReadWrite needs both: {access is FileAccess.ReadWrite}, {Both() is FileAccess.ReadWrite}");
+        Console.WriteLine($"a literal index: {access is FileAccess.ReadWrite}");
+        Console.WriteLine($"a property: {vault.Plain is FileAccess.Write}");
+        Console.WriteLine($"an index with nothing on: {(access & nothing) == nothing}");
@@ -217 +214,3 @@
-        bool on = Say("value", FileAccess.ReadWrite)[Say("index", FileAccess.Write)];
+        FileAccess value = Say("value", FileAccess.ReadWrite);
+        FileAccess wanted = Say("index", FileAccess.Write);
+        bool on = (value & wanted) == wanted;
@@ -223 +222 @@
-        target[flags] = false;
+        target &= ~flags;
@@ -230 +229 @@
-        FileAttributes now = [FileAttributes.ReadOnly, FileAttributes.Hidden];
+        FileAttributes now = (FileAttributes.ReadOnly | FileAttributes.Hidden);
@@ -232,2 +231,2 @@
-        now[FileAttributes.Hidden] = false;
-        now[FileAttributes.System] = true;
+        now &= ~ FileAttributes.Hidden;
+        now |= FileAttributes.System;
@@ -237 +236 @@
-        now[[FileAttributes.Hidden, FileAttributes.Archive]] = true;
+        now |= (FileAttributes.Hidden | FileAttributes.Archive);
@@ -240 +239 @@
-        TurnOff(ref now, [FileAttributes.ReadOnly, FileAttributes.System]);
+        TurnOff(ref now, (FileAttributes.ReadOnly | FileAttributes.System));
@@ -243,3 +242,3 @@
-        FileAttributes[] rows = [[], [FileAttributes.Hidden]];
-        rows[0][FileAttributes.Archive] = true;
-        rows[1][FileAttributes.Hidden] = false;
+        FileAttributes[] rows = [default, FileAttributes.Hidden];
+        rows[0] |= FileAttributes.Archive;
+        rows[1] &= ~ FileAttributes.Hidden;
@@ -249 +248 @@
-        listed.Add([FileAttributes.Hidden]);
+        listed.Add((FileAttributes.Hidden));
@@ -252 +251 @@
-            listed[0][FileAttributes.System] = true;
+            listed[0] |= FileAttributes.System;
@@ -260 +259,2 @@
-        bool given = now[FileAttributes.Directory] = true;
+        now |= FileAttributes.Directory;
+        bool given = true;
@@ -265,2 +265,2 @@
-        options.AttributesToSkip[FileAttributes.Hidden] = false;
-        options.AttributesToSkip[FileAttributes.Temporary] = true;
+        options.AttributesToSkip &= ~ FileAttributes.Hidden;
+        options.AttributesToSkip |= FileAttributes.Temporary;
@@ -272 +272 @@
-        access[FileAccess.Write] = true;
+        access |= FileAccess.Write;
@@ -279 +279 @@
-        vault.Plain = [FileAccess.Write];
+        vault.Plain = (FileAccess.Write);
@@ -285 +285,3 @@
-        vault.Plain[FileAccess.Read] = await OpenLater(vault);
+        bool on = await OpenLater(vault);
+        if(on) { vault.Plain |= FileAccess.Read; }
+        else { vault.Plain &= ~FileAccess.Read; }
@@ -293,5 +295,9 @@
-        SayVault("receiver", vault).Rights[Say("index", FileAccess.Write)] = SayBool("value", true);
-        vault.Rights[FileAccess.Read] = false;
-
-        FileAccess access = [FileAccess.Read];
-        access[FileAccess.Read] = AddWrite(ref access);
+        Vault selected = SayVault("receiver", vault);
+        FileAccess wanted = Say("index", FileAccess.Write);
+        bool on = SayBool("value", true);
+        if(on) { selected.Rights |= wanted; }
+        vault.Rights &= ~ FileAccess.Read;
+
+        FileAccess access = (FileAccess.Read);
+        bool onNow = AddWrite(ref access);
+        if(!onNow) { access &= ~FileAccess.Read; }
@@ -308 +314 @@
-        FileAccess access = [FileAccess.ReadWrite];
+        FileAccess access = (FileAccess.ReadWrite);
@@ -314 +320 @@
-        FileAttributes found = [FileAttributes.Archive, FileAttributes.ReadOnly, FileAttributes.System];
+        FileAttributes found = (FileAttributes.Archive | FileAttributes.ReadOnly | FileAttributes.System);
@@ -317,2 +323,2 @@
-            found[FileAttributes.Hidden] = true;
-            found[FileAttributes.Archive] = false;
+            found |= FileAttributes.Hidden;
+            found &= ~ FileAttributes.Archive;
@@ -325 +331 @@
-        FileAccess nothing = [];
+        FileAccess nothing = default;
@@ -338,3 +344,3 @@
-        FileAttributes first = [FileAttributes.ReadOnly, FileAttributes.Hidden];
-        FileAttributes second = [FileAttributes.Hidden, FileAttributes.ReadOnly];
-        FileAccess access = [FileAccess.Write, FileAccess.Read];
+        FileAttributes first = (FileAttributes.ReadOnly | FileAttributes.Hidden);
+        FileAttributes second = (FileAttributes.Hidden | FileAttributes.ReadOnly);
+        FileAccess access = (FileAccess.Write | FileAccess.Read);
@@ -344 +350 @@
-        Console.WriteLine($"with a literal: {first == [FileAttributes.Hidden, FileAttributes.ReadOnly]}, {[] == first}");
+        Console.WriteLine($"with a literal: {first == (FileAttributes.Hidden | FileAttributes.ReadOnly)}, {default(FileAttributes) == first}");
@@ -353 +359 @@
-            _ when access[FileAccess.Write] => "can write",
+            _ when access is FileAccess.Write => "can write",
@@ -362 +368 @@
-        FileAccess access = [FileAccess.Read, FileAccess.Write];
+        FileAccess access = (FileAccess.Read | FileAccess.Write);
@@ -364 +370 @@
-        Console.WriteLine($"is Read: {access is FileAccess.Read}, Read is on: {access[FileAccess.Read]}");
+        Console.WriteLine($"is Read: {access is FileAccess.Read}, Read is on: {access is FileAccess.Read}");
@@ -366 +372 @@
-        Console.WriteLine($"switch: {Describe([FileAccess.Read])}, {Describe(access)}, {Describe([])}");
+        Console.WriteLine($"switch: {Describe((FileAccess.Read))}, {Describe(access)}, {Describe(default)}");
@@ -378 +384 @@
-        FileAttributes found = [FileAttributes.ReadOnly, FileAttributes.Hidden, FileAttributes.Archive];
+        FileAttributes found = (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.Archive);
@@ -381 +387 @@
-        FileAttributes known = loaded ?? [];
+        FileAttributes known = loaded ?? default;
@@ -396 +402 @@
-        FileAttributes strange = (FileAttributes)1073741824 ?? [];
+        FileAttributes strange = (FileAttributes)1073741824 ?? default;
@@ -399 +405 @@
-        FileAttributes mixed = [strange, FileAttributes.Hidden, FileAttributes.ReadOnly];
+        FileAttributes mixed = (strange | FileAttributes.Hidden | FileAttributes.ReadOnly);
@@ -406,2 +412,2 @@
-        mixed[FileAttributes.Hidden] = false;
-        mixed[FileAttributes.ReadOnly] = false;
+        mixed &= ~ FileAttributes.Hidden;
+        mixed &= ~ FileAttributes.ReadOnly;
@@ -438 +444 @@
-        NumberStyles styles = [NumberStyles.AllowLeadingWhite, NumberStyles.AllowThousands];
+        NumberStyles styles = (NumberStyles.AllowLeadingWhite | NumberStyles.AllowThousands);
@@ -442 +448 @@
-            [NumberStyles.AllowHexSpecifier, NumberStyles.AllowLeadingWhite],
+            (NumberStyles.AllowHexSpecifier | NumberStyles.AllowLeadingWhite),
@@ -448 +454 @@
-}
+}
\ No newline at end of file

Relative to parent two
ClrFlags/Program.mist
@@ -249,2 +249,9 @@
-        listed[0] |= FileAttributes.System;
-        Console.WriteLine($"a list element: {listed[0]}");
+        if (listed.Count > 0)
+        {
+            listed[0] |= FileAttributes.System;
+        }
+
+        if (listed.Count > 0)
+        {
+            Console.WriteLine($"a list element: {listed[0]}");
+        }
```

</details>

#### 2026-11-02 · [`610896011`](https://github.com/LynxStar/MistLang/commit/610896011d89f1a0d8e5e41d64f27ca3201da513) · Merge

**Merge current main with accepted Result foundation (MIST-1177)**

MIST-1177 integrates current main. Relative to the Result branch this repeats the Razor withdrawal and the two November 1 pairs. Same rollback, inferred-loan and installed-token readings as bd904e377, 9e9e19449 and deada8442. No second removal from a running main.

**AllFeaturesV2.out** · 15 removed
```diff
@@ -1984,2 +1984,2 @@
-[inference] original still live=Account(Original, balance=100)
-[inference] copy=Account(Original, balance=100)
+[inference] copy=Account(Original, balance=101)
+[inference] original still live=Account(Original, balance=101)
@@ -2386 +2386,2 @@
-  Consume took Token(15)
+  SeeScoped sees Token(15)
+  scoped value read through its context
@@ -2388 +2388,0 @@
-  scoped value handed on inside its with
@@ -2533,11 +2585,0 @@
-=== Razor Components ===
-
-
-<h1>Counter</h1>
-
-<p role="status">Current count: 0</p>
-<p>The count is a Int32.</p><p>Never reset.</p><button class="btn btn-primary">Click me</button>
-<button class="btn btn-secondary">Reset</button>
-
-<section class="greeting"><h2>Counter says</h2><div class="body"><em>Nested from the counter.</em></div><p>Shown 0 times.</p></section>
-=== Razor Components Done ===
```

### Other source edits, reference checks and integrations

#### 2026-12-25 · [`018d41dc5`](https://github.com/LynxStar/MistLang/commit/018d41dc5dd9b993749c69262fb3f16cedaab106) · Decision

**MIST-4479: Make a constructor assign a field of an open type parameter**

MIST-4479 explicitly says the owner chose to update the three samples under defaultability §§7.2 and 10.2. Require defaultable T or supply initial values to the two lists viewed through unknown. Reading an uninitialized slot was invalid.

<details>
<summary>Source changes · TypeArgumentInference, UnknownReadonlySemantics, UnknownType</summary>

```diff
TypeArgumentInference/Program.mist
@@ -11 +11 @@
-public class List<T> {
+public class List<T> where T : default {
@@ -55 +55 @@
-    public static T FirstOf<T>(List<T> items) {
+    public static T FirstOf<T>(List<T> items) where T : default {
UnknownReadonlySemantics/Program.mist
@@ -31 +31 @@
-    public MyList()
+    public MyList(T empty)
@@ -113 +116 @@
-        var list = new MyList<T>();
+        var list = new MyList<T>(first);
@@ -145 +148 @@
-        var ints = new MyList<int>();
+        var ints = new MyList<int>(0);
@@ -171 +174 @@
-        var strings = new MyList<string>();
+        var strings = new MyList<string>("");
@@ -184 +187 @@
-        var narrowSource = new MyList<int>();
+        var narrowSource = new MyList<int>(0);
@@ -202 +205 @@
-        var fresh = new MyList<int>();
+        var fresh = new MyList<int>(0);
UnknownType/Program.mist
@@ -50 +50 @@
-    public MyList()
+    public MyList(T empty)
@@ -237 +240 @@
-        var ints = new MyList<int>();
+        var ints = new MyList<int>(0);
```

</details>

#### 2026-12-25 · [`16b41e6a4`](https://github.com/LynxStar/MistLang/commit/16b41e6a44320e06fa936a426b86736810bce4a2) · Addition

**Preserve cleanup through derived Standard.List views**

The final brace gains a newline for more derived list cleanup examples. No old statement or observation is displaced.

<details>
<summary>Source changes · StandardList</summary>

```diff
StandardList/Program.mist
@@ -240 +276,21 @@
-}
\ No newline at end of file
+}
+
+public relevant class RelevantShelf : List<Rel>
+{
+    public RelevantShelf() : base() { }
+    public void Trim() { RemoveAt(0); }
+}
+
+public linear class FaultyShelf : List<Faulty>
+{
+    private Lin marker;
+    public FaultyShelf() : base() { this.marker = new Lin(115); }
+}
+
+public relevant class Branch : List<Branch> { public Branch() : base() { } }
+
+public relevant class Leaf : Branch
+{
+    public Leaf() : base() { }
+    public void Drop() { Console.WriteLine("  drop leaf"); }
+}
```

</details>

#### 2026-12-25 · [`c5a9f6b89`](https://github.com/LynxStar/MistLang/commit/c5a9f6b891b6d026ff5d0d8b492bd07ee006c916) · Contract

**End every list and array element when one Drop throws (MIST-4408)**

MIST-4408 says a throwing Drop stranded remaining elements. SourceList removes the item from live storage before cleanup. The same change to standard-library/requirements.md line 137 requires each remaining release. A correct cleanup repair.

<details>
<summary>Source changes · SourceList</summary>

```diff
SourceList/List.mist
@@ -149,5 +148,0 @@
-        if (index >= 0 && index < this.backing.Length)
-        {
-            this.backing[index] =: void;
-        }
-
@@ -161 +156,7 @@
-        this.count -= 1;
+        this.EndLast();
+    }
+
+    private local void EndLast()
+    {
+        var last = this.count - 1;
+        this.count = last;
@@ -174,2 +179,2 @@
-        var i = 0;
-        while (i >= 0 && i < this.count && i < this.backing.Length)
+        this.Reverse();
+        while (this.count > 0)
@@ -177,2 +182 @@
-            this.backing[i] =: void;
-            i += 1;
+            this.EndLast();
@@ -180,3 +183,0 @@
-
-        this.count = 0;
-        this.Changed();
```

</details>

#### 2026-12-25 · [`c23a355cf`](https://github.com/LynxStar/MistLang/commit/c23a355cf942487872c0e3e2db6489816e66a7f3) · Contract

**Write Standard.List in Mist and store it in the CLR List (MIST-4408)**

MIST-4408 moves Standard.List bodies to Mist and uses CLR storage. See standard-library/requirements.md line 137 and the index contract in Source/Standard/Experimental/List.mist:18. Count proofs now guard reads and updates in several samples including the runtime closings. In Purity the program instead copies to an array and guards its length. CompoundAssignment bounds the counter and types its logged index. SourceList changes its helpers and enumerator to follow the shipped implementation. The guards can skip operations, but would also lose expected prints or values. No evidence of relaxing expected stdout.

<details>
<summary>Source changes · AssemblyTypeProvider, ClrFlags, CompoundAssignment, Purity, RuntimeDependentValues, SourceList</summary>

```diff
AssemblyTypeProvider/Program.mist
@@ -25 +25,4 @@
-        Console.WriteLine($"Item0={list[0]}");
+        if (list.Count > 0)
+        {
+            Console.WriteLine($"Item0={list[0]}");
+        }
ClrFlags/Program.mist
@@ -250,2 +250,9 @@
-        listed[0][FileAttributes.System] = true;
-        Console.WriteLine($"a list element: {listed[0]}");
+        if (listed.Count > 0)
+        {
+            listed[0][FileAttributes.System] = true;
+        }
+
+        if (listed.Count > 0)
+        {
+            Console.WriteLine($"a list element: {listed[0]}");
+        }
CompoundAssignment/Program.mist
@@ -12 +14 @@
-    public int Next()
+    public Slot Next()
@@ -15 +18,6 @@
-        return Calls - 1;
+        if (next is Slot slot)
+        {
+            return slot;
+        }
+
+        return 0;
@@ -18 +26 @@
-    public int Logged(string step, int result)
+    public T Logged<T>(string step, T result)
@@ -47,3 +55,14 @@
-        items[counter.Next()] += 5;
-        items[counter.Next()] *= 3;
-        Console.WriteLine($"items = {items[0]}, {items[1]}, {items[2]}; Next() ran {counter.Calls} times");
+        if (items.Count > 2)
+        {
+            items[counter.Next()] += 5;
+        }
+
+        if (items.Count > 2)
+        {
+            items[counter.Next()] *= 3;
+        }
+
+        if (items.Count > 2)
+        {
+            Console.WriteLine($"items = {items[0]}, {items[1]}, {items[2]}; Next() ran {counter.Calls} times");
+        }
@@ -52,2 +71,9 @@
-        items[order.Logged("index", 2)] += order.Logged("value", 100);
-        Console.WriteLine($"order: {order.Log}-> items[2] = {items[2]}");
+        if (items.Count > 2)
+        {
+            items[order.Logged<Slot>("index", 2)] += order.Logged("value", 100);
+        }
+
+        if (items.Count > 2)
+        {
+            Console.WriteLine($"order: {order.Log}-> items[2] = {items[2]}");
+        }
@@ -66,2 +92,5 @@
-        int read = items[k++];
-        Console.WriteLine($"items[k++] read {read}, k = {k}");
+        if (items.Count > k)
+        {
+            int read = items[k++];
+            Console.WriteLine($"items[k++] read {read}, k = {k}");
+        }
Purity/Program.mist
@@ -291 +291,5 @@
-        Console.WriteLine($"[readonly] Evens()={evens[0]},{evens[1]},{evens[2]} Count={evens.Count}");
+        var held = evens.ToArray();
+        if (held.Length > 2)
+        {
+            Console.WriteLine($"[readonly] Evens()={held[0]},{held[1]},{held[2]} Count={evens.Count}");
+        }
RuntimeDependentValues/ClosingContracts.mist
@@ -269 +269,4 @@
-        Console.WriteLine($"nested whole-domain length: {erased[0].Length}");
+        if (erased.Count > 0)
+        {
+            Console.WriteLine($"nested whole-domain length: {erased[0].Length}");
+        }
RuntimeDependentValues/ClosingEntries.mist
@@ -71 +71,4 @@
-        Console.WriteLine($"ancestor initializers and index key: {holder.Item.Value}, {collection[0].Size()}, {index[derived]}");
+        if (collection.Count > 0)
+        {
+            Console.WriteLine($"ancestor initializers and index key: {holder.Item.Value}, {collection[0].Size()}, {index[derived]}");
+        }
@@ -92 +95,4 @@
-        indexed[0] = derived;
+        if (indexed.Count > 0)
+        {
+            indexed[0] = derived;
+        }
@@ -98 +104,4 @@
-        Console.WriteLine($"stored ancestor values: {entries[0].Size()}, {array[0].Size()}, {indexed[0].Size()}, {lookup[1].Value}, {make().Size()}, {converted.Item1.Size()}, {converted.Item2}");
+        if (entries.Count > 0 && indexed.Count > 0)
+        {
+            Console.WriteLine($"stored ancestor values: {entries[0].Size()}, {array[0].Size()}, {indexed[0].Size()}, {lookup[1].Value}, {make().Size()}, {converted.Item1.Size()}, {converted.Item2}");
+        }
@@ -119 +128,4 @@
-        Console.WriteLine($"class ancestor initializers and index key: {holder.Item.Value}, {collection[0].Size()}, {index[derived]}");
+        if (collection.Count > 0)
+        {
+            Console.WriteLine($"class ancestor initializers and index key: {holder.Item.Value}, {collection[0].Size()}, {index[derived]}");
+        }
@@ -148,2 +160 @@
-        var row = tupleEntries[0];
-        if (functions[0] is SlotFunction map)
+        if (tupleEntries.Count > 0 && functions.Count > 0 && functions[0] is SlotFunction map)
RuntimeDependentValues/ClosingOverloads.mist
@@ -205 +205 @@
-    private static string ListChoice(Object value, List<int[3]> rows) { return $"list three {rows[0].Length}"; }
+    private static string ListChoice(Object value, List<int[3]> rows) { var held = rows.ToArray(); if (held.Length > 0) { return $"list three {held[0].Length}"; } return "list three empty"; }
RuntimeDependentValues/ClosingValues.mist
@@ -108 +108 @@
-        if (rings[0] is GridRing<15> listedRing && sizes[0] is GridSized<15> listedSize)
+        if (cells.Count > 0 && rings.Count > 0 && sizes.Count > 0 && rings[0] is GridRing<15> listedRing && sizes[0] is GridSized<15> listedSize)
@@ -167 +167 @@
-        if (rings[0] is GridRing<x> listedRing && sizes[0] is GridSized<x> listedSize)
+        if (cells.Count > 0 && rings.Count > 0 && sizes.Count > 0 && rings[0] is GridRing<x> listedRing && sizes[0] is GridSized<x> listedSize)
@@ -229 +229 @@
-        if (rings[0] is GridRing<Range> listedRing && sizes[0] is GridSized<Range> listedSize)
+        if (cells.Count > 0 && rings.Count > 0 && sizes.Count > 0 && rings[0] is GridRing<Range> listedRing && sizes[0] is GridSized<Range> listedSize)
@@ -291 +291 @@
-        if (cells[0] is GridListCell<N> listedCell && rings[0] is GridRing<N> listedRing && sizes[0] is GridSized<N> listedSize)
+        if (cells.Count > 0 && rings.Count > 0 && sizes.Count > 0 && cells[0] is GridListCell<N> listedCell && rings[0] is GridRing<N> listedRing && sizes[0] is GridSized<N> listedSize)
RuntimeDependentValues/Program.mist
@@ -164,2 +164,5 @@
-        Cell<x> first = cells[0];
-        Console.WriteLine($"cell from a List: {first.Size()}");
+        if (cells.Count > 0)
+        {
+            Cell<x> first = cells[0];
+            Console.WriteLine($"cell from a List: {first.Size()}");
+        }
@@ -168 +171 @@
-        if (rings[0] is Ring<x> r)
+        if (rings.Count > 0 && rings[0] is Ring<x> r)
SourceList/List.mist
@@ -118 +118 @@
-            if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(this.At(i), item))
+            if (Target.AreEqual<T>(this.At(i), item))
@@ -165 +165 @@
-    // System.Index refuses a negative distance with the exception the intrinsic List raises for these positions.
+    // System.Index refuses a negative distance with the exception the CLR raises for these positions.
@@ -203 +203 @@
-        System.MemoryExtensions.Sort<T>(new Span<T>(sorted));
+        Target.SortElements<T>(sorted);
@@ -273 +273 @@
-        return System.Linq.Enumerable.First<T>(System.Linq.Enumerable.Empty<T>());
+        return Target.Unset<T>();
@@ -293,2 +293 @@
-            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(
-                new System.InvalidOperationException("Collection was modified; enumeration operation may not execute."));
+            Target.FailEnumeration();
@@ -315 +314 @@
-        private System.Collections.Generic.KeyValuePair<int, T> current;
+        private Array<T | void, 1> current;
@@ -322 +321 @@
-            this.current = new System.Collections.Generic.KeyValuePair<int, T>(0, DefaultCurrent());
+            this.current = [void];
@@ -332 +331 @@
-                    this.current = new System.Collections.Generic.KeyValuePair<int, T>(0, element);
+                    this.current = [element];
@@ -340 +339 @@
-            this.current = new System.Collections.Generic.KeyValuePair<int, T>(0, DefaultCurrent());
+            this.current = [void];
@@ -344,6 +343 @@
-        public T Current { get { return this.current.Value; } }
-
-        private static T DefaultCurrent()
-        {
-            return System.Linq.Enumerable.FirstOrDefault<T>(System.Linq.Enumerable.Empty<T>());
-        }
+        public T Current { get { if (this.current[0] is T element) { return element; } return Target.Unset<T>(); } }
```

</details>

#### 2026-12-25 · [`257884663`](https://github.com/LynxStar/MistLang/commit/257884663f7f85d43debdedcb2d5fb7f4fe3db75) · Source

**Prove locality of instance arrays and projected List operations (MIST-4407)**

MIST-4407 proves list operations local. SourceList marks its operations local, reader readonly and range check pure, moving the index check to Standard.Index. A stronger declaration, no specific ruling against the old output.

<details>
<summary>Source changes · SourceList</summary>

```diff
SourceList/List.mist
@@ -20 +20 @@
-    public T this[int index] where index >= 0 and < Count
+    public local T this[int index] where index >= 0 and < Count
@@ -22 +22 @@
-        get
+        local readonly get
@@ -42 +42 @@
-    public void Add(T item) with @discipline(item)
+    public local void Add(T item) with @discipline(item)
@@ -58 +58 @@
-    private void Grow()
+    private local void Grow()
@@ -73 +73 @@
-    private void StoreAt(int index, T item) with @discipline(item)
+    private local void StoreAt(int index, T item) with @discipline(item)
@@ -83 +83 @@
-    public void Insert(int index, T item) with @discipline(item)
+    public local void Insert(int index, T item) with @discipline(item)
@@ -146 +146 @@
-    public void RemoveAt(int index)
+    public local void RemoveAt(int index)
@@ -166 +166 @@
-    private static void RequireRange(int before, int after)
+    private static pure void RequireRange(int before, int after)
@@ -168,2 +168,2 @@
-        _ = new System.Index(before, false);
-        _ = new System.Index(after, false);
+        _ = new Standard.Index(before, false);
+        _ = new Standard.Index(after, false);
@@ -172 +172 @@
-    public void Clear()
+    public local void Clear()
@@ -185 +185 @@
-    public void Reverse()
+    public local void Reverse()
@@ -276 +276 @@
-    private void Changed()
+    private local void Changed()
```

</details>

#### 2026-12-25 · [`d02c1572c`](https://github.com/LynxStar/MistLang/commit/d02c1572c633e3e754187c5daea4f124b6a23cce) · Source

**Sort the source List with the runtime's sort (MIST-4406)**

MIST-4406 replaces quadratic sorting with sorting a copy via the runtime. Its message requires preserving callback mutations and reporting a throwing comparison as InvalidOperationException. SourceList provenance confirms both probes. Correct for that aim, no cited owner reversal.

<details>
<summary>Source changes · SourceList</summary>

```diff
SourceList/List.mist
@@ -202,2 +202,3 @@
-        var i = 1;
-        while (i < this.count)
+        var sorted = this.ToArray();
+        System.MemoryExtensions.Sort<T>(new Span<T>(sorted));
+        if (this.version != version)
@@ -205,21 +206,2 @@
-            var j = i;
-            while (j > 0)
-            {
-                var descends = this.Descends(j);
-                if (this.version != version)
-                {
-                    return;
-                }
-
-                if (!descends)
-                {
-                    break;
-                }
-
-                if (j < this.backing.Length)
-                {
-                    this.backing[j - 1] :=: this.backing[j];
-                }
-
-                j -= 1;
-            }
+            return;
+        }
@@ -233,5 +218,0 @@
-    private bool Descends(int at)
-    {
-        return System.Collections.Generic.Comparer<T>.Default.Compare(this.At(at - 1), this.At(at)) > 0;
-    }
-
```

</details>

#### 2026-12-25 · [`1e15f1cd9`](https://github.com/LynxStar/MistLang/commit/1e15f1cd9504db8930cc7c1a09278bb9b04ac2f3) · Source

**Preserve source List enumeration across mutations (MIST-4406)**

MIST-4406 preserves enumeration across mutations. SourceList changes slot handling, version tracking and Current. The program’s last brace also gains a newline. Provenance describes removal during iteration and stored void. New checks without weaker old output, no specific ruling cited.

<details>
<summary>Source changes · SourceList</summary>

```diff
SourceList/List.mist
@@ -21 +24 @@
-            while (true)
+            if (index < this.count && index < this.backing.Length && this.backing[index] is T element)
@@ -23,4 +26 @@
-                if (index < this.backing.Length && this.backing[index] is T element)
-                {
-                    return element;
-                }
+                return element;
@@ -32 +34 @@
-            if (index < this.backing.Length)
+            if (index < this.count && index < this.backing.Length)
@@ -187 +206 @@
-            while (j > 0 && this.Descends(j))
+            while (j > 0)
@@ -240 +274 @@
-            return new Array<T, size>(i => Element(stored, i));
+            return new Array<T, size>(i => Element(stored, size, i));
@@ -248 +282 @@
-        return Element(this.backing, index);
+        return Element(this.backing, this.count, index);
@@ -251 +285 @@
-    private static T Element((T | void)[] stored, int index)
+    private static T Element((T | void)[] stored, int count, int index)
@@ -253 +287 @@
-        while (true)
+        if (index >= 0 && index < count && index < stored.Length && stored[index] is T element)
@@ -255,4 +289,25 @@
-            if (index >= 0 && index < stored.Length && stored[index] is T element)
-            {
-                return element;
-            }
+            return element;
+        }
+
+        return System.Linq.Enumerable.First<T>(System.Linq.Enumerable.Empty<T>());
+    }
+
+    private void Changed()
+    {
+        this.version += 1;
+        this.enumerationToken[0] =: void;
+    }
+
+    // The pure string indexer throws here, before Mist's required return can be reached.
+    private static pure T FailRead()
+    {
+        _ = ""[0];
+        return FailRead();
+    }
+
+    private static void CheckVersion(bool unchanged)
+    {
+        if (!unchanged)
+        {
+            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(
+                new System.InvalidOperationException("Collection was modified; enumeration operation may not execute."));
@@ -264 +319,7 @@
-        return new Enumerator(this.backing, this.count);
+        if (this.enumerationToken[0] is void)
+        {
+            (T | void)[] live = [void];
+            this.enumerationToken = [live];
+        }
+
+        return new Enumerator(this.backing, this.count, this.enumerationToken);
@@ -273 +336 @@
-        internal Enumerator((T | void)[] stored, int count)
+        internal Enumerator((T | void)[] stored, int count, Array<(T | void)[] | void, 1> enumerationToken)
@@ -277 +340,2 @@
-            this.index = -1;
+            this.enumerationToken = enumerationToken;
+            this.current = new System.Collections.Generic.KeyValuePair<int, T>(0, DefaultCurrent());
@@ -282,7 +346,2 @@
-            this.index += 1;
-            return this.index < this.count;
-        }
-
-        public T Current
-        {
-            get
+            CheckVersion(this.enumerationToken[0] is not void);
+            if (this.index < this.count)
@@ -290 +349 @@
-                while (true)
+                if (this.index >= 0 && this.index < this.stored.Length && this.stored[this.index] is T element)
@@ -292,4 +351,3 @@
-                    if (this.index >= 0 && this.index < this.stored.Length && this.stored[this.index] is T element)
-                    {
-                        return element;
-                    }
+                    this.current = new System.Collections.Generic.KeyValuePair<int, T>(0, element);
+                    this.index += 1;
+                    return true;
@@ -300 +370 @@
-}
\ No newline at end of file
+}
SourceList/Program.mist
@@ -204 +271 @@
-}
\ No newline at end of file
+}
```

</details>

#### 2026-12-24 · [`df5b344ba`](https://github.com/LynxStar/MistLang/commit/df5b344ba977ee34f16f5a8511a07f2cf6cfbc80) · Addition

**Preserve packed enum member identity and applicable operators (MIST-4395)**

MIST-4395 adds enum identity and operator coverage. The removed closing brace returns unchanged with a line ending. No previous case is replaced.

<details>
<summary>Source changes · PackedTypes</summary>

```diff
PackedTypes/Program.mist
@@ -356 +373 @@
-}
\ No newline at end of file
+}
```

</details>

#### 2026-12-24 · [`0b1f8b387`](https://github.com/LynxStar/MistLang/commit/0b1f8b3875cf828c810b0bc9bc85b287ea03bad9) · Source

**Apply the transferred List projection changes on current main (MIST-4405)**

MIST-4405 transfers list projection changes. UserList switches to literal backing, adds indexing and mutation and declares effects. Capacity is read through another name for the same list. The expected number should be unchanged. No cited reason the old observation was wrong.

<details>
<summary>Source changes · QualifiedArrayStorage</summary>

```diff
QualifiedArrayStorage/Program.mist
@@ -106 +108,4 @@
-        Console.WriteLine($"integer capacity {numbers.Capacity()}");
+        Console.WriteLine($"integer capacity {alias.Capacity()}");
+        Console.WriteLine($"ordinary read {Read(alias, 0)}");
+        ReadStoredValues();
+        StoreOrdinaryValues();
QualifiedArrayStorage/UserList.mist
@@ -10 +10 @@
-    public UserList()
+    public pure UserList()
@@ -12 +12 @@
-        this.backing = new Array<T | void, 2>(i => void);
+        this.backing = [void, void];
@@ -33 +33,15 @@
-    public int Capacity() { return this.backing.Length; }
+    public local readonly int Count { get { return this.count; } }
+
+    public local readonly int Capacity() { return this.backing.Length; }
+
+    public readonly T? this[int index]
+    {
+        get
+        {
+            if (index >= 0 && index < this.count && index < this.backing.Length)
+            {
+                return this.backing[index];
+            }
+            return void;
+        }
+    }
@@ -69 +114,7 @@
-        var index = 1;
+        this.CloseGap(0);
+        return first;
+    }
+
+    private void CloseGap(int start)
+    {
+        var index = start + 1;
@@ -77 +127,0 @@
-        return first;
```

</details>

#### 2026-12-20 · [`affc0a0a5`](https://github.com/LynxStar/MistLang/commit/affc0a0a5e85043f1f9dcd02a91bfcf1cc8ddd1c) · Contract

**Complete projected Result payload patterns and CLR error preservation (MIST-2971)**

MIST-2971 cites the MIST-2972 projection rules. Inspect pairs and the exception wrapper give way to payload tests, IsSuccess, Error and original exception retrieval across three samples. Consistent with the revised Result surface in exceptions/requirements.md. The parent outputs remain, but ResultFoundation/Resources.mist still uses a union for the earlier linear Token example. A separate owned Ticket case does not restore all of it.

<details>
<summary>Source changes · ClrCatch, ProofArithmetic, ResultFoundation</summary>

```diff
ClrCatch/Boundaries.mist
@@ -17 +17 @@
-        return Exception.Catch(Boundary.Invoke, Boundary.FailingArgument()).Inspect() switch
+        return Exception.Catch(Boundary.Invoke, Boundary.FailingArgument()) switch
@@ -19 +19 @@
-            (true, var value) => value,
+            int value => value,
@@ -31 +31 @@
-        if (error is ExceptionError adapted)
+        if (error.GetOriginalException() is Exception original)
@@ -33 +33 @@
-            return $"adapted={Object.ReferenceEquals(adapted.Original, Boundary.Failure)}:{adapted.Message}";
+            return $"adapted={Object.ReferenceEquals(original, Boundary.Failure)}:{original.Message}";
@@ -56 +56 @@
-        Console.WriteLine(Exception.Catch(positive, 2).Inspect() switch
+        Console.WriteLine(Exception.Catch(positive, 2) switch
@@ -58 +58 @@
-            (true, var value) => $"delegate={value}",
+            bool value => $"delegate={value}",
@@ -61 +61 @@
-        Console.WriteLine(Propagate().Inspect() switch
+        Console.WriteLine(Propagate() switch
@@ -63 +63 @@
-            (false, var error) => DescribeError(error),
+            Error error => DescribeError(error),
@@ -66 +66 @@
-        Console.WriteLine(Exception.Catch(Inner).Inspect() switch
+        Console.WriteLine(Exception.Catch(Inner) switch
@@ -68 +68 @@
-            (true, var inner) => inner.Inspect() switch
+            Result<int, string> inner => inner switch
@@ -70 +70 @@
-                (false, var error) => $"nested={error}",
+                string error => $"nested={error}",
@@ -76 +76 @@
-        Console.WriteLine(Exception.Catch(Forwarding.Combine, Boundary.Arguments()...).Inspect() switch
+        Console.WriteLine(Exception.Catch(Forwarding.Combine, Boundary.Arguments()...) switch
@@ -78 +78 @@
-            (true, var value) => $"spread={value}:{Boundary.Trace}",
+            string value => $"spread={value}:{Boundary.Trace}",
@@ -84 +84 @@
-        Console.WriteLine(Exception.Catch(File.ReadAllText, path).Inspect() switch
+        Console.WriteLine(Exception.Catch(File.ReadAllText, path) switch
@@ -86 +86 @@
-            (true, var text) => $"file={text}",
+            string text => $"file={text}",
@@ -90 +90 @@
-        Console.WriteLine(written.Inspect() switch
+        Console.WriteLine(written switch
@@ -92,2 +92,2 @@
-            (true, _) => "write=success",
-            _ => "unreachable"
+            Exception error => "unreachable",
+            _ => "write=success"
ClrCatch/LaterWork.mist
@@ -17 +18 @@
-        return Exception.Catch(Boundary.CreateResource).Inspect() switch
+        return Exception.Catch(Boundary.CreateResource) switch
@@ -19 +20 @@
-            (true, var resource) => DisposeResource(resource),
+            LateResource resource => DisposeResource(resource),
@@ -26 +27 @@
-        Console.WriteLine(Exception.Catch(Boundary.Deferred).Inspect() switch
+        Console.WriteLine(Exception.Catch(Boundary.Deferred) switch
@@ -28 +29 @@
-            (true, var items) => $"deferred={Program.Describe(Exception.Catch(Boundary.Advance, items))}",
+            IEnumerable<int> items => $"deferred={Program.Describe(Exception.Catch(Boundary.Advance, items))}",
@@ -33 +34 @@
-        Console.WriteLine(completed.Inspect() switch
+        Console.WriteLine(completed switch
@@ -35,2 +36,2 @@
-            (true, _) => "void=success",
-            _ => "unreachable"
+            Exception error => "unreachable",
+            _ => "void=success"
ClrCatch/Program.mist
@@ -16 +16 @@
-        return result.Inspect() switch
+        return result switch
@@ -18,3 +18,2 @@
-            (true, var value) => $"value={value}",
-            (false, var error) => $"error={error.GetType().Name}",
-            _ => "unreachable"
+            int value => $"value={value}",
+            Exception error => $"error={error.GetType().Name}"
ClrCatch/Tasks.mist
@@ -26 +26 @@
-        Console.WriteLine(completed.Inspect() switch
+        Console.WriteLine(completed switch
@@ -28 +28 @@
-            (false, var error) => $"cancellation={Object.ReferenceEquals(error, Boundary.Cancellation)}",
+            Exception error => $"cancellation={Object.ReferenceEquals(error, Boundary.Cancellation)}",
@@ -33 +33 @@
-        Console.WriteLine(PropagateCancellation().Inspect() switch
+        Console.WriteLine(PropagateCancellation() switch
@@ -35 +35 @@
-            (false, var error) => $"propagated={error.Message}",
+            Error error when error.GetOriginalException() is Exception original => $"propagated={original.Message}",
@@ -41 +41 @@
-        Console.WriteLine(Exception.Catch(Boundary.CompleteLater).Inspect() switch
+        Console.WriteLine(Exception.Catch(Boundary.CompleteLater) switch
@@ -43,2 +43,2 @@
-            (true, _) => "task-void=success",
-            _ => "unreachable"
+            Exception error => "unreachable",
+            _ => "task-void=success"
ProofArithmetic/Program.mist
@@ -34 +44 @@
-        return result.Inspect() switch
+        return result switch
@@ -36,3 +46,2 @@
-            (true, var payload) => payload,
-            (false, var error) => -1,
-            _ => -2
+            int payload => payload,
+            DivisionError error => -1
@@ -44 +53 @@
-        return result.Inspect() switch
+        return result switch
@@ -46,3 +55,2 @@
-            (true, var payload) => "ok",
-            (false, var error) => error.Message,
-            _ => "unreachable"
+            int payload => "ok",
+            DivisionError error => error.Message
@@ -176,6 +184 @@
-        return result.Inspect() switch
-        {
-            (true, var value) => false,
-            (false, var error) => true,
-            _ => false
-        };
+        return !result.IsSuccess;
@@ -255 +258 @@
-        return result.Inspect() switch
+        if (result.IsSuccess)
@@ -257,2 +260,6 @@
-            (true, var payload) => "ok",
-            (false, var error) => error.Message,
+            return "ok";
+        }
+
+        return result switch
+        {
+            DivisionError error => error.Message,
@@ -265 +272 @@
-        return result.Inspect() switch
+        return result switch
@@ -267,3 +274,2 @@
-            (true, var value) => (int)value,
-            (false, var error) => -999,
-            _ => -998
+            Count value => (int)value,
+            DivisionError error => -999
@@ -281 +287 @@
-        return result.Inspect() switch
+        return result switch
@@ -283,3 +289,2 @@
-            (true, var value) => value,
-            (false, var error) => -1L,
-            _ => -2L
+            long value => value,
+            DivisionError error => -1L
@@ -297 +302 @@
-        Result<int, Error> left = new MessageError("left wins");
+        Result<int, Error> left = new Error("left wins");
@@ -299 +304 @@
-        return result.Inspect() switch
+        return result switch
@@ -301,3 +306,3 @@
-            (true, var value) => "ok",
-            (false, var error) => MixedMessage(error),
-            _ => "unreachable"
+            int value => "ok",
+            DivisionError division => MixedMessage(division),
+            Error general => MixedMessage(general)
@@ -321 +326 @@
-        return result.Inspect() switch
+        return result switch
@@ -323,3 +328,2 @@
-            (true, var value) => "ok",
-            (false, var error) => error.Message,
-            _ => "unreachable"
+            int value => "ok",
+            MessageError error => error.Message
@@ -338 +342 @@
-        return result.Inspect() switch
+        return result switch
@@ -340,3 +344,3 @@
-            (true, var value) => "ok",
-            (false, var error) => UnionMessage(error),
-            _ => "unreachable"
+            int value => "ok",
+            MessageError message => UnionMessage(message),
+            DivisionError division => UnionMessage(division)
@@ -350 +354 @@
-        return result.Inspect() switch
+        return result switch
@@ -352,3 +356,3 @@
-            (true, var value) => "ok",
-            (false, var error) => UnionMessage(error),
-            _ => "unreachable"
+            int value => "ok",
+            MessageError message => UnionMessage(message),
+            DivisionError division => UnionMessage(division)
@@ -370 +374 @@
-        return result.Inspect() switch
+        return result switch
@@ -372,3 +376,2 @@
-            (true, var payload) => "ok",
-            (false, var error) => error.Message,
-            _ => "unreachable"
+            Decimal payload => "ok",
+            System.Exception error => error.Message
ResultFoundation/Cases.mist
@@ -29 +29 @@
-        return result.Inspect() switch
+        if (result is string text)
@@ -31,4 +31,9 @@
-            (true, var value) => $"success length={value.Length}",
-            (false, var error) => $"error length={error.Length}",
-            _ => "unreachable"
-        };
+            if (result.IsSuccess)
+            {
+                return $"success length={text.Length}";
+            }
+
+            return $"error length={text.Length}";
+        }
+
+        return "unreachable";
@@ -39 +44 @@
-        return result.Inspect() switch
+        if (result.IsSuccess)
@@ -41,2 +46,10 @@
-            (true, var value) => $"optional={value ?? -1}",
-            (false, var error) => $"error={error}",
+            return result switch
+            {
+                int value => $"optional={value}",
+                _ => "optional=-1"
+            };
+        }
+
+        return result switch
+        {
+            string error => $"error={error}",
@@ -49 +62,6 @@
-        return result.Inspect() switch
+        if (result.IsSuccess)
+        {
+            return "void=Void";
+        }
+
+        return result switch
@@ -51,2 +69 @@
-            (true, var value) => $"void={value}",
-            (false, var error) => $"error={error}",
+            string error => $"error={error}",
@@ -77 +94 @@
-            return new MessageError("shared error");
+            return new Error("shared error");
@@ -91 +108 @@
-        return result.Inspect() switch
+        return result switch
@@ -93,3 +110,2 @@
-            (true, var value) => value,
-            (false, var error) => error.Message,
-            _ => "unreachable"
+            string value => value,
+            Error error => error.Message
@@ -99 +115 @@
-    public static Result<int, string | MessageError> ErrorUnion(bool fail)
+    public static Result<int, string | Error> ErrorUnion(bool fail)
@@ -126 +142,10 @@
-        return result.Inspect() switch
+        if (result.IsSuccess)
+        {
+            return result switch
+            {
+                string value => value,
+                _ => "absent"
+            };
+        }
+
+        return result switch
@@ -128,2 +153 @@
-            (true, var value) => value ?? "absent",
-            (false, var error) => error,
+            string error => error,
@@ -178 +202 @@
-    public static Result<int, MessageError> Mapped(bool fail)
+    public static Result<int, Error> Mapped(bool fail)
@@ -180 +204 @@
-        return Program.Read(fail).Inspect() switch
+        return Program.Read(fail) switch
@@ -182,3 +206,2 @@
-            (true, var value) => value.AsSuccess(),
-            (false, var error) => new MessageError(error).AsFailure(),
-            _ => new MessageError("unreachable").AsFailure()
+            int value => value.AsSuccess(),
+            string error => new Error(error).AsFailure()
@@ -212 +235 @@
-        return value.Inspect() switch
+        if (value.IsSuccess)
@@ -214,4 +237,4 @@
-            (true, var payload) => "void overlap success",
-            (false, var payload) => "void overlap failure",
-            _ => "unreachable"
-        };
+            return "void overlap success";
+        }
+
+        return "void overlap failure";
@@ -294 +317 @@
-        Console.WriteLine(Mapped(true).Inspect() switch
+        Console.WriteLine(Mapped(true) switch
@@ -296,3 +319,2 @@
-            (true, var value) => $"mapped success={value}",
-            (false, var error) => $"mapped error={error.Message}",
-            _ => "unreachable"
+            int value => $"mapped success={value}",
+            Error error => $"mapped error={error.Message}"
@@ -301 +323 @@
-        Console.WriteLine(union.Inspect() switch
+        Console.WriteLine(union switch
@@ -303,8 +325,3 @@
-            (true, var value) => $"union success={value}",
-            (false, var error) => error switch
-            {
-                string message => $"union error={message}",
-                MessageError problem => problem.Message,
-                _ => "unreachable"
-            },
-            _ => "unreachable"
+            int value => $"union success={value}",
+            string message => $"union error={message}",
+            Error problem => problem.Message
ResultFoundation/Program.mist
@@ -30 +30 @@
-        return result.Inspect() switch
+        return result switch
@@ -32,3 +32,2 @@
-            (true, var value) => $"success={value}",
-            (false, var error) => $"error={error}",
-            _ => "unreachable"
+            int value => $"success={value}",
+            string error => $"error={error}"
```

</details>

#### 2026-12-19 · [`c7b759c2b`](https://github.com/LynxStar/MistLang/commit/c7b759c2be5ddefd2cd0b92c66961eca4d49c117) · Merge

**Merge main into qualified array storage and reconcile closed generic array checks**

Main into qualified storage. Repeats comment corrections from 1397b71e5, 887f364bc and e7d819961. No new executable change there.

#### 2026-12-15 · [`1397b71e5`](https://github.com/LynxStar/MistLang/commit/1397b71e514512779ca2a5e38e80bf51ceeb6f2b) · Comment

**MIST-2758: Sync DropSemantics sample with affine proof**

MIST-2758 narrows the affine claim from “only” in a with to what this installation actually does. Corrects the explanation only.

<details>
<summary>Source changes · DropSemantics</summary>

```diff
DropSemantics/Program.mist
@@ -83 +83 @@
-// ─── Affine: at most once, only in with ──────────────────────────────────────
+// ─── Affine: at most once ───────────────────────────────────────────────────
@@ -85 +85 @@
-// PROOF: affine class — owned, Drop only fires in with blocks
+// PROOF: an owned affine local drops automatically at exit from its with installation
```

</details>

#### 2026-12-14 · [`887f364bc`](https://github.com/LynxStar/MistLang/commit/887f364bc8a0065478da1e4f7bc00777b3fadca0) · Comment

**Align ownership sample proof comments with v3 (MIST-1425)**

MIST-1425 aligns the loan, unchangeable field and Deposit proof descriptions with ownership-v3. No change to the actions.

<details>
<summary>Source changes · Ownership</summary>

```diff
Ownership/Program.mist
@@ -367,4 +367 @@
-// PROOF: Live state permits read, write, live view (readonly ref), freeze, borrow, move.
-// PROOF: LentReadonly (owner has lent a readonly ref) permits read, write, live view, freeze.
-// PROOF: LentFrozen (owner has lent a frozen) permits read, live view, freeze — write is blocked
-//        only while the frozen lease is outstanding; after it returns the owner can write again.
+// PROOF: The owner lends the engine as readonly ref and then as frozen, and writes after both calls return.
@@ -466,2 +463 @@
-// PROOF: owned type satisfies field-type restriction (String is IClonable, int is value type)
-// PROOF: owned type cooperation contract still enforced
+// PROOF: Vault can hold string and int fields because both types are unchangeable.
@@ -517 +513 @@
-// PROOF: Method with inferred this-tier=borrowed requires owned/borrowed binding at call site
+// PROOF: The compiler infers a borrowed this-tier for Deposit from its field write. The owner can supply that access.
```

</details>

#### 2026-12-14 · [`e7d819961`](https://github.com/LynxStar/MistLang/commit/e7d81996110adc4cbc709cfb14ce79eabc0b60c0) · Comment

**Clarify ownership sample field access and extraction (MIST-1425)**

MIST-1425 removes overbroad access claims and explains why a shared parent cannot hold Engine. Consistent with ownership-v3 §§2–4.

<details>
<summary>Source changes · Ownership</summary>

```diff
Ownership/Program.mist
@@ -65 +64,0 @@
-// PROOF: Mutable methods ARE callable (unlike non-owned types)
@@ -467 +466,0 @@
-// PROOF: owned type methods require owned binding at call site (all fields implicitly owned)
@@ -519 +517,0 @@
-// PROOF: Method with inferred this-tier=readonly ref is callable from any binding
```

</details>

#### 2026-12-14 · [`41e63f2cf`](https://github.com/LynxStar/MistLang/commit/41e63f2cfdb0693e4c585e4fc148e813861fe680) · Source

**Grow UserList by restoring array storage with its ownership and retained leases intact**

UserList grows by restoring storage and retaining ownership and leases, as the subject states. Fixed two-slot assumptions give way to length-based operations. Same existing observations, no independent decision cited.

<details>
<summary>Source changes · QualifiedArrayStorage</summary>

```diff
QualifiedArrayStorage/UserList.mist
@@ -7 +7 @@
-    private readonly Array<T | void, 2> backing;
+    private (T | void)[] backing;
@@ -29 +51 @@
-        where index >= 0 and < 2
+        where index >= 0
@@ -32 +54,4 @@
-        this.backing[index] = value;
+        if (index < this.backing.Length)
+        {
+            this.backing[index] = value;
+        }
@@ -38 +63 @@
-        if (this.count == 0)
+        if (this.count == 0 || this.backing.Length == 0)
@@ -44 +69,2 @@
-        if (this.count == 2)
+        var index = 1;
+        while (index > 0 && index < this.count && index < this.backing.Length)
@@ -46 +72,2 @@
-            this.backing[0] :=: this.backing[1];
+            this.backing[index - 1] :=: this.backing[index];
+            index += 1;
@@ -55 +82,3 @@
-        if (this.count == 2)
+        var left = 0;
+        var right = this.count - 1;
+        while (left >= 0 && left < right && right < this.backing.Length)
@@ -57 +86,3 @@
-            this.backing[0] :=: this.backing[1];
+            this.backing[left] :=: this.backing[right];
+            left += 1;
+            right -= 1;
@@ -63 +94 @@
-        if (this.backing[0] is void)
+        if (this.backing.Length == 0 || this.backing[0] is void)
```

</details>

#### 2026-12-14 · [`ce423186b`](https://github.com/LynxStar/MistLang/commit/ce423186b90740625127264f6bd3f5aee5b96c4a) · Merge

**Merge main and reconcile runtime dependent values with qualified storage**

Combines runtime closings with qualified storage. Carries c4202fcf5, 596434ec2, 94305b6d8 and 529908767. The QualifiedArrayStorage reference gains a line ending and remains installed.

#### 2026-12-13 · [`27e91abda`](https://github.com/LynxStar/MistLang/commit/27e91abda72c30061f0e4cca9ced4f41010dee9f) · Comment

**Judge keyword-free lendable composites as on main in every reader**

The message distinguishes a keyword-free composite’s use from its type. The corrected wording matches ownership-v3’s lendable composite rule. No operational change.

<details>
<summary>Source changes · LendableComposites</summary>

```diff
LendableComposites/Program.mist
@@ -2 +2 @@
-// borrowed name of one changes the lender's value, and with no keyword it is an ordinary type.
+// borrowed name of one changes the lender's value, and with no keyword it is used as an ordinary type is.
```

</details>

#### 2026-12-12 · [`6de30e1db`](https://github.com/LynxStar/MistLang/commit/6de30e1dbe58cd5bf98204f57f8247c605f21e84) · Addition

**Keep keyword-free unions and tuples of a mutable owned struct as on main**

LendableComposites follows ExplicitClosingImplementations. The previous reference survives verbatim with a line ending.

<details>
<summary>Source changes · AllFeaturesV2</summary>

```diff
AllFeaturesV2/mist.toml
@@ -112 +112,2 @@
-ExplicitClosingImplementations = { path = "../ExplicitClosingImplementations" }
\ No newline at end of file
+ExplicitClosingImplementations = { path = "../ExplicitClosingImplementations" }
+LendableComposites = { path = "../LendableComposites" }
\ No newline at end of file
```

</details>

#### 2026-12-12 · [`e6bf814c8`](https://github.com/LynxStar/MistLang/commit/e6bf814c89473f9836df9191c50b833ff4ae311d) · Merge

**Merge main through MIST-2703 into runtime-dependent-values (MIST-2733)**

Main through MIST-2703 includes the 596434ec2 loan explanation. No second change to behavior.

#### 2026-12-12 · [`473a17b10`](https://github.com/LynxStar/MistLang/commit/473a17b10af162049b451b36a22be5958e9deb3e) · Merge

**Merge main through MIST-2350 into runtime-dependent-values (MIST-2719)**

Main through MIST-2350 includes 94305b6d8 and 529908767. No new interpretation of arithmetic or slicing.

#### 2026-12-12 · [`4d8392c48`](https://github.com/LynxStar/MistLang/commit/4d8392c48567a8a66d691253747f1f25e778ac3b) · Source

**Bank captured factories, routed refs, and closing witnesses (MIST-2700)**

MIST-2700 moves the mark before the array in both signature and call. The earlier value must still be saved and Mark must precede Carry. Stronger ordering check, no decision against old stdout.

<details>
<summary>Source changes · RuntimeDependentValues</summary>

```diff
RuntimeDependentValues/ClosingRoutedCalls.mist
@@ -70 +70 @@
-    public int[] CarryAfterMark(int[] data, void marked) { return Carry(data); }
+    public int[] CarryAfterMark(void marked, int[] data) { return Carry(data); }
@@ -192 +203 @@
-        var earlier = KeepEarlier(source.Earlier(), source.CarryAfterMark(data, source.Mark()));
+        var earlier = KeepEarlier(source.Earlier(), source.CarryAfterMark(source.Mark(), data));
```

</details>

#### 2026-12-12 · [`62dcc7391`](https://github.com/LynxStar/MistLang/commit/62dcc7391fbffb586e1f8eaf6a7945c75fcb52fe) · Source

**Exercise tuple writes and remaining closing entry paths (MIST-2700)**

MIST-2700 retains typed storage before widening it to unknown, enabling the extra tuple and entry checks. Same allocation and previous observations, no reversal cited.

<details>
<summary>Source changes · RuntimeDependentValues</summary>

```diff
RuntimeDependentValues/ClosingContracts.mist
@@ -219 +224,2 @@
-        unknown array = new int[length];
+        var storage = new int[length];
+        unknown array = storage;
```

</details>

#### 2026-12-12 · [`596434ec2`](https://github.com/LynxStar/MistLang/commit/596434ec29be2258a9d3a0797e3a5c01273b6c65) · Comment

**Document owned struct leases and regenerate book examples**

The message documents struct loans. Three leases denote the lender, only the owned argument gets a copy. See ownership-v3 §7.

<details>
<summary>Source changes · Ownership</summary>

```diff
Ownership/Program.mist
@@ -314,2 +314 @@
-// PROOF: A value type (struct) satisfies readonly ref, frozen, borrowed, AND owned
-//        parameters because it is copied — passing it never aliases the original.
+// The three loans denote the lender's vector. Only the owned call takes a separate copy of its numbers.
```

</details>

#### 2026-12-11 · [`8a8e00931`](https://github.com/LynxStar/MistLang/commit/8a8e00931b918392c9ea2452c5a6612a8ec44586) · Addition

**Bank the RuntimeDependentValues sample and book section, and amend the specs runtime-dependent-values revises (MIST-2614)**

MIST-2614 appends RuntimeDependentValues. AutomaticClone gains a line ending.

<details>
<summary>Source changes · AllFeaturesV2</summary>

```diff
AllFeaturesV2/mist.toml
@@ -111 +111,2 @@
-AutomaticClone = { path = "../AutomaticClone" }
\ No newline at end of file
+AutomaticClone = { path = "../AutomaticClone" }
+RuntimeDependentValues = { path = "../RuntimeDependentValues" }
\ No newline at end of file
```

</details>

#### 2026-12-11 · [`94305b6d8`](https://github.com/LynxStar/MistLang/commit/94305b6d8872983d027071a7a4a23fe19ea4cf0a) · Source

**Reduce Result arithmetic overloads and emit only called operator helpers (MIST-2554)**

MIST-2554 retains the operand’s error type where arithmetic adds no failure. MixedMessage now handles DivisionError and general Error separately. The same message should print for each. No separate owner decision cited.

<details>
<summary>Source changes · ProofArithmetic</summary>

```diff
ProofArithmetic/Program.mist
@@ -302 +302,11 @@
-            (false, var error) => error.Message,
+            (false, var error) => MixedMessage(error),
+            _ => "unreachable"
+        };
+    }
+
+    public static string MixedMessage(Error | DivisionError error)
+    {
+        return error switch
+        {
+            DivisionError division => division.Message,
+            Error general => general.Message,
```

</details>

#### 2026-12-09 · [`8b1baf21e`](https://github.com/LynxStar/MistLang/commit/8b1baf21edf2a68941e6fd4ffe5b53121054bbe1) · Addition

**Let a concrete type implement one closing of an abstract in its body (MIST-2353)**

MIST-2353 appends ExplicitClosingImplementations. AutomaticClone stays in place with a line ending.

<details>
<summary>Source changes · AllFeaturesV2</summary>

```diff
AllFeaturesV2/mist.toml
@@ -111 +111,2 @@
-AutomaticClone = { path = "../AutomaticClone" }
\ No newline at end of file
+AutomaticClone = { path = "../AutomaticClone" }
+ExplicitClosingImplementations = { path = "../ExplicitClosingImplementations" }
\ No newline at end of file
```

</details>

#### 2026-12-09 · [`c6fa21f4e`](https://github.com/LynxStar/MistLang/commit/c6fa21f4e1c6d49cbca3daf6a3d5e5a2bc3acf73) · Source

**Project owned and borrowed linear storage through generic Add**

The subject says generic Add projects owned and borrowed storage. Split the list’s Page argument into explicit modes and use the projected slot. A more specific ownership experiment, no ruling against the old output cited.

<details>
<summary>Source changes · QualifiedArrayStorage</summary>

```diff
QualifiedArrayStorage/Program.mist
@@ -70 +82 @@
-            owned var list = new UserList<Page>();
+            owned var list = new UserList<borrowed Page>();
QualifiedArrayStorage/UserList.mist
@@ -5 +5 @@
-public linear class UserList<T> where T : class, linear
+public @discipline class UserList<@discipline T> where T : class, linear
@@ -7 +7 @@
-    private readonly Array<borrowed T | void, 2> backing;
+    private readonly Array<T | void, 2> backing;
@@ -12 +12 @@
-        this.backing = new Array<borrowed T | void, 2>(i => void);
+        this.backing = new Array<T | void, 2>(i => void);
@@ -15 +15 @@
-    public bool Add(borrowed T value) with borrowed with borrow(value)
+    public bool Add(T value) with borrowed with @discipline(value)
```

</details>

#### 2026-12-09 · [`529908767`](https://github.com/LynxStar/MistLang/commit/529908767df5407ef595fccdc3ac79ea606d4b53) · Contract

**Unify range slicing through Range indexers**

The commit revises ranges-and-indices/requirements.md (introduction and line 196). Tape moves to a real CLR fixture for implicit Slice. Window gets a Range indexer, Ledger checks offsets, the range is constructed explicitly. Count and Slice traces should remain identical, although Mist-defined Slice fallback is no longer exercised.

<details>
<summary>Source changes · SliceableTypes</summary>

```diff
SliceableTypes/Program.mist
@@ -1,7 +1 @@
-// SliceableTypes -- a range slices a countable user type through its own Range indexer or, failing one,
-// through Slice(int, int), handed the start and the length the range decodes against the count. Each line
-// names the member that produced the slice and what it was handed, so a slice reached through the wrong
-// member, a bound decoded against the wrong end, an extra read of the count or a second call changes a line.
-//
-// V2-ONLY: written after classic was retired. Its lines were captured from v2 and read against the program
-// by hand.
+// The CLR Tape records implicit Slice and Count calls to make their evaluation order observable.
@@ -43,26 +38,0 @@
-public class Tape
-{
-    public int Count
-    {
-        get
-        {
-            Console.WriteLine("  read Count");
-            return 6;
-        }
-    }
-
-    public int this[int index]
-    {
-        get
-        {
-            return index + 1;
-        }
-    }
-
-    public string Slice(int start, int length)
-    {
-        Console.WriteLine($"  Slice({start}, {length})");
-        return $"tape[{start}+{length}]";
-    }
-}
-
@@ -96 +66 @@
-    public Window<T> Slice(int start, int length)
+    public Window<T> this[Range range]
@@ -98,6 +68 @@
-        if (start == 1)
-        {
-            return new Window<T>(second, second);
-        }
-
-        if (length == 2)
+        get
@@ -105 +70,12 @@
-            return new Window<T>(first, second);
+            var offsets = range.GetOffsetAndLength(Length);
+            if (offsets.Offset == 1)
+            {
+                return new Window<T>(second, second);
+            }
+
+            if (offsets.Length == 2)
+            {
+                return new Window<T>(first, second);
+            }
+
+            return new Window<T>(first, first);
@@ -107,2 +82,0 @@
-
-        return new Window<T>(first, first);
@@ -191 +165 @@
-        Range window = 2..^2;
+        Range window = new Range(Index.FromStart(2), Index.FromEnd(2));
SliceableTypes/mist.toml
@@ -1 +1,4 @@
-name = "SliceableTypes"
\ No newline at end of file
+name = "SliceableTypes"
+
+[references]
+SliceInterop = { path = "Interop/SliceInterop.csproj" }
```

</details>

#### 2026-12-08 · [`fe7831345`](https://github.com/LynxStar/MistLang/commit/fe78313450ec41bb419025c635e06e747567cd58) · Addition

**Let intrinsic arrays own and exchange linear elements**

Adds QualifiedArrayStorage after AutomaticClone. Only the previous line ending changes.

<details>
<summary>Source changes · AllFeaturesV2</summary>

```diff
AllFeaturesV2/mist.toml
@@ -111 +111,2 @@
-AutomaticClone = { path = "../AutomaticClone" }
\ No newline at end of file
+AutomaticClone = { path = "../AutomaticClone" }
+QualifiedArrayStorage = { path = "../QualifiedArrayStorage" }
\ No newline at end of file
```

</details>

#### 2026-12-05 · [`8025e657c`](https://github.com/LynxStar/MistLang/commit/8025e657c407e4693301abd673fd82e2e5099a6c) · Merge

**Merge main (ownership v3) into runtime-dependent-values (MIST-2239)**

Imports main’s ownership migration into an older runtime branch. A directory-wide comparison also sees the November comments, nested proofs, AutomaticClone append, delegate setup and December 4 rewrites. Parent two already has these. The 87 apparent baseline deletions are absent from the path-specific history because this merge takes that file unchanged from main.

#### 2026-12-04 · [`2c71071fd`](https://github.com/LynxStar/MistLang/commit/2c71071fdd21edede41a94a5596228d6d3a40e88) · Merge

**Merge main into the ownership-v3 switch**

Brings the watcher change from 8adcb0b86 into the ownership branch. Same interpretation.

#### 2026-12-04 · [`8adcb0b86`](https://github.com/LynxStar/MistLang/commit/8adcb0b86b38ea7ea21e1761134d955ae1d38be3) · Source

**Scope macOS test build reuse and disable sample config reload**

The message and inline reason disable configuration reload on macOS for the one-shot host. MapGet still takes the delegate and reports registration. An environment adjustment with no language decision cited.

<details>
<summary>Source changes · DelegateFuncConversion</summary>

```diff
DelegateFuncConversion/Program.mist
@@ -71 +71 @@
-        // WebApplication.CreateBuilder().Build().MapGet("/", Delegate) accepts System.Delegate.
+        // The one-shot demo disables configuration reload so the host does not start a config watcher.
@@ -73 +73,2 @@
-        var builder = WebApplication.CreateBuilder();
+        string[] builderArgs = ["--hostBuilder:reloadConfigOnChange=false"];
+        var builder = WebApplication.CreateBuilder(builderArgs);
```

</details>

#### 2026-12-04 · [`3bc6cce00`](https://github.com/LynxStar/MistLang/commit/3bc6cce0006726b3cfa335ef177e7730524fdae8) · Contract

**Make NewtypeClones returns fresh**

Makes Tiger, Lynx and Node returns fresh as ownership-v3 §§6 and 17.2 require. Direct constructions replace returning mutated locals. Same fields and clone observations.

<details>
<summary>Source changes · NewtypeClones</summary>

```diff
NewtypeClones/Program.mist
@@ -100,4 +100 @@
-        var copy = new Tiger(Inherited());
-        copy.Name = $"{Name}#{made}";
-        copy.keeper = keeper;
-        return copy;
+        return new Tiger(Inherited()) { Name = $"{Name}#{made}", keeper = keeper };
@@ -280 +277 @@
-        return copy;
+        return new Lynx(copy.spots) { Spare = copy.Spare };
@@ -315,3 +312 @@
-            var copy = new Node<T>(this.Item, next.Clone());
-            copy.depth = next.depth + 1;
-            return copy;
+            return new Node<T>(this.Item, next.Clone()) { depth = next.depth + 1 };
```

</details>

#### 2026-11-22 · [`3ddc82568`](https://github.com/LynxStar/MistLang/commit/3ddc8256840f7d8618457f1a41daf58e3ec3e8d3) · Addition

**Derive Clone for types the compiler can copy without a decision (MIST-1609)**

MIST-1609 appends AutomaticClone. The FlowFacts reference gains a line ending.

<details>
<summary>Source changes · AllFeaturesV2</summary>

```diff
AllFeaturesV2/mist.toml
@@ -110 +110,2 @@
-FlowFacts = { path = "../FlowFacts" }
\ No newline at end of file
+FlowFacts = { path = "../FlowFacts" }
+AutomaticClone = { path = "../AutomaticClone" }
\ No newline at end of file
```

</details>

#### 2026-11-14 · [`aae508a48`](https://github.com/LynxStar/MistLang/commit/aae508a48f7e494ff40c439152395ac5c8f459b4) · Comment

**Audit comments in samples E to L and Namespaces (MIST-1443, MIST-1444, MIST-1445, MIST-1446)**

MIST-1443–1446 remove titles, repeated explanations and historical notes and tighten a proof. No executable text changed. No output ruling needed.

<details>
<summary>Source changes · EnumReadonlyRestriction, Enums, FirstClassFunctions, FullAccessibilityModel, GenericAbstractMembers, GenericConstraints, GenericExtensionMethods, GenericOptionals, GenericSelfReceivers, GenericTypes, GlobalUsings, HelloMist, InheritedGenericMembers, LocalFunctions, Namespaces</summary>

```diff
EnumReadonlyRestriction/Program.mist
@@ -1,3 +0,0 @@
-// EnumReadonlyRestriction — Demonstrates enum readonly base type restriction in Mist.
-//
-// This sample showcases:
@@ -92 +89 @@
-// No explicit base type, no values — infers Byte which is readonly.
+// Infers Byte, which is readonly.
@@ -163,2 +159,0 @@
-        // Accessing members on struct-based and class-based enums proves
-        // the enum values are real instances with accessible fields/methods.
@@ -173,2 +167,0 @@
-        // This proves the enum value can be assigned to a variable of the
-        // underlying type without an explicit cast.
@@ -188,2 +180,0 @@
-        // Using `is` expressions to test enum identity proves the pattern
-        // matcher correctly compares readonly-base enum values.
Enums/Program.mist
@@ -1,3 +0,0 @@
-// Enums — Demonstrates enum declaration features in Mist.
-//
-// This sample showcases:
@@ -47 +43,0 @@
-// Some variants have explicit values, others auto-infer from name.
@@ -149,3 +144,0 @@
-// These features were previously silently dropped by the parser (which didn't
-// support modifiers on abstract type declarations). Now that the parser
-// correctly handles them, the emitter issues are exposed.
FirstClassFunctions/Program.mist
@@ -180 +179,0 @@
-    // Helper async method for concurrency demos
@@ -186 +184,0 @@
-    // Helper sync method for async functor demos
FullAccessibilityModel/Frozen.mist
@@ -1 +0,0 @@
-// samples/FullAccessibilityModel/Frozen.mist
FullAccessibilityModel/Ledger.mist
@@ -1 +0,0 @@
-// samples/FullAccessibilityModel/Ledger.mist
FullAccessibilityModel/Program.mist
@@ -1 +0,0 @@
-// samples/FullAccessibilityModel/Program.mist
@@ -30 +28,0 @@
-        // Struct demonstrations (Mist structs are inheritable).
FullAccessibilityModel/Shape.mist
@@ -1 +0,0 @@
-// samples/FullAccessibilityModel/Shape.mist
FullAccessibilityModel/Square.mist
@@ -1 +0,0 @@
-// samples/FullAccessibilityModel/Square.mist
FullAccessibilityModel/UnitVector.mist
@@ -1 +0,0 @@
-// samples/FullAccessibilityModel/UnitVector.mist
FullAccessibilityModel/Vector.mist
@@ -1 +0,0 @@
-// samples/FullAccessibilityModel/Vector.mist
GenericAbstractMembers/Program.mist
@@ -7,2 +7 @@
-// substituted in its signature and its body alike. Classic infers the first and emits the second with
-// `T held` where no T is in scope, so this sample is banked on AllFeaturesV2 alone.
+// substituted in its signature and its body alike.
GenericConstraints/Program.mist
@@ -1,3 +0,0 @@
-// GenericConstraints — Demonstrates all generic constraint variants in Mist.
-// Each permutation prints labeled output to stdout for correctness verification.
-
GenericExtensionMethods/Program.mist
@@ -1,5 +1,2 @@
-// GenericExtensionMethods -- generic methods declared in extension blocks, and the constraints they
-// declare, generic block or not. A stated type argument that differs from the argument's own type is
-// printed beside the inferred one, since only the first shows the stated choice survived. Runs on the
-// experimental pipeline only: classic cannot resolve a generic block's type parameter
-// (the historical code MIST_UNDEFINED_TYPE_ARGUMENT), so this sample is referenced from AllFeaturesV2 and not AllFeatures.
+// A stated type argument that differs from the argument's own type is printed beside the inferred
+// one, since only the first shows the stated choice survived.
GenericOptionals/Program.mist
@@ -1,2 +0,0 @@
-// GenericOptionals -- An optional whose inner type is a TYPE PARAMETER, `K?` inside `Holder<K>`.
-//
@@ -6,8 +4 @@
-// a value instantiation. Without it the declaration lowers to a bare `K`, which cannot: on v2 the
-// class contradicts itself and fails to compile, and on classic it compiles and reports a fresh
-// `Holder<int>` as PRESENT, because the field is `default(int)` and `is K` matches a 0.
-//
-// V2-ONLY, and classic refuses it twice over (measured 2026-09-16). `v.Field = void;` is
-// MIST_TC_0070 there, the `void` literal reaching a field assignment where a local declaration
-// takes it; with that line removed it emits the bare `K` for both spellings and Roslyn refuses
-// the result, cannot convert 'int?' to 'int'.
+// a value instantiation, which a bare `K` cannot.
@@ -23 +14 @@
-// PROOF: a value-kind instantiation really holds absence, which is the whole of the fix.
+// PROOF: a value-kind instantiation really holds absence.
GenericSelfReceivers/Program.mist
@@ -8 +7,0 @@
-// Written 2026-10-15, after classic was retired, so this sample is banked on AllFeaturesV2 alone.
GenericTypes/GenericBox.mist
@@ -1,2 +0,0 @@
-// GenericBox<T> — Demonstrates a generic class implementing a generic abstract type.
-
GenericTypes/IGenericContainer.mist
@@ -1,2 +0,0 @@
-// IGenericContainer<T> — Demonstrates a generic abstract type.
-
GenericTypes/Program.mist
@@ -1,2 +0,0 @@
-// GenericTypes — Covers generic classes and generic abstract types.
-
@@ -25 +22,0 @@
-        // Generic abstract type-typed variable
GlobalUsings/Program.mist
@@ -3 +2,0 @@
-// Redundant explicit using for a globally-used namespace.
@@ -22 +20,0 @@
-        // This would produce MIST_UNDEFINED_TYPE if global usings were broken.
@@ -27,2 +24,0 @@
-        // Product is in GlobalUsings.Models, which IS also explicitly imported above.
-        // This proves redundant explicit using is accepted without error.
@@ -33,2 +28,0 @@
-        // Both Product (Models) and Formatter (Services) used together.
-        // Would fail if either global using were broken.
HelloMist/Program.mist
@@ -28 +27,0 @@
-        // Demonstrate class instantiation and method calls
@@ -34 +32,0 @@
-        // Demonstrate struct
@@ -38 +35,0 @@
-        // Demonstrate arithmetic and comparison operators
@@ -53 +49,0 @@
-        // Demonstrate logical operators
@@ -61 +56,0 @@
-        // Demonstrate if/else
@@ -71 +65,0 @@
-        // Demonstrate while loop
@@ -79 +72,0 @@
-        // Demonstrate for loop
@@ -85 +77,0 @@
-        // Demonstrate array creation and indexing
@@ -92 +83,0 @@
-        // Demonstrate foreach
@@ -98 +88,0 @@
-        // Demonstrate var with type inference
@@ -102 +91,0 @@
-        // Demonstrate hex literal
@@ -106 +94,0 @@
-        // Demonstrate float literal
@@ -110 +97,0 @@
-        // Demonstrate char literal
@@ -114 +100,0 @@
-        // Demonstrate factorial (method call with return value)
@@ -118 +103,0 @@
-        // Demonstrate array sum
@@ -122 +106,0 @@
-        // Demonstrate break
InheritedGenericMembers/Program.mist
@@ -7,2 +7 @@
-// to compose for Get() to answer an int on IntBox and a string on Renamed<string>. Classic binds these
-// calls and answers T unsubstituted, so this sample is banked on AllFeaturesV2 alone.
+// to compose for Get() to answer an int on IntBox and a string on Renamed<string>.
LocalFunctions/Program.mist
@@ -1,3 +0,0 @@
-// LocalFunctions -- A function declared as a statement, callable from the block that declares it.
-//
-// This sample showcases:
@@ -13,3 +9,0 @@
-//
-// Runs on the experimental pipeline only: classic shares the parser and never binds a local
-// function, so this sample is referenced from AllFeaturesV2 and not from AllFeatures.
Namespaces/Program.mist
@@ -21 +20,0 @@
-        // Use type from Namespaces.Models (imported via using)
@@ -25 +23,0 @@
-        // Use type from Namespaces.Models.Game (imported via using)
```

</details>

#### 2026-11-14 · [`2d16f063e`](https://github.com/LynxStar/MistLang/commit/2d16f063e56aec636c5aa2a133447e528650d8f0) · Comment

**Audit nested, optional and ownership sample comments (MIST-1419, MIST-1420)**

MIST-1419/1420 edit nested, optional and ownership commentary. Includes trailing comments on executable lines. No change to those operations or their results.

<details>
<summary>Source changes · NestedBlockNamespaces, NestedGenericTypes, NestedScoping, NewtypeClones, Newtypes, OpenUnions, OperatorOverloads, OptionalDefaultability, OptionalTypeParameters, OverloadedIndexers, Overloading, Ownership</summary>

```diff
NestedBlockNamespaces/Program.mist
@@ -1 +1 @@
-// V2-ONLY: nested block identity follows nested-scoping 5.2; classic cannot resolve these namespace paths.
+// Nested block identity follows nested-scoping requirement 5.2.
NestedGenericTypes/Program.mist
@@ -5,4 +4,0 @@
-// A nested type named through an instantiation of its enclosing generic, in each position the grammar
-// admits it: a local's type, the target of a `new()`, a static reached through it, a type pattern, and
-// a nested type declared on a generic base reached through the deriver. Classic parses the form, the
-// grammar being shared, but resolves none of it, so this sample is banked on AllFeaturesV2 alone.
NestedScoping/BlockNamespaces.mist
@@ -1,2 +0,0 @@
-// BlockNamespaces — Demonstrates block namespaces nested inside block namespaces
-// and repeated block namespaces with the same name.
@@ -23,2 +20,0 @@
-// Both blocks contribute to the same NestedScoping.Utilities namespace scope.
-// Types from either block are cross-resolvable by simple name within the namespace.
NestedScoping/NestedInAbstract.mist
@@ -1,2 +0,0 @@
-// NestedInAbstract — Demonstrates class nested inside abstract types.
-//
@@ -8,2 +5,0 @@
-//
-// Patterns demonstrated:
NestedScoping/NestedInStruct.mist
@@ -1,3 +0,0 @@
-// NestedInStruct — Demonstrates class nested inside a struct.
-//
-// Pattern demonstrated:
@@ -5 +1,0 @@
-//
NestedScoping/Program.mist
@@ -1,3 +0,0 @@
-// NestedScoping — Demonstrates nested type declarations and nested namespaces.
-//
-// Patterns demonstrated:
@@ -68 +64,0 @@
-    // Static methods that exercise nested types from within the parent scope
@@ -130,3 +125,0 @@
-// The nested Wrapper class is inside generic Box<T>. The C# emitter correctly
-// nests Wrapper inside Box<T> without re-declaring T on Wrapper.
-// The nested type can access T through the scope chain.
@@ -178,4 +170,0 @@
-// Nested types used as return types, parameter types, field types, local
-// variable types, and in new expressions — from classes, structs, interfaces,
-// and abstract types. This proves nested types work as full type references in all
-// contexts, not just as targets for static method calls.
@@ -192 +180,0 @@
-    // Field typed as nested type
@@ -195 +182,0 @@
-    // Return type is nested type
@@ -202 +188,0 @@
-    // Parameter type is nested type
@@ -208 +193,0 @@
-    // Local variable typed as nested type
@@ -225 +209,0 @@
-// Nested type in a struct — struct containing a nested class used in type positions
@@ -235 +218,0 @@
-    // Field typed as nested type
@@ -243 +225,0 @@
-    // Return type is nested type from within struct
@@ -249 +230,0 @@
-    // Parameter type is nested type from within struct
NewtypeClones/Program.mist
@@ -7,2 +7 @@
-// a class that defines its own copy converts by running that Clone with the operand as this. Classic
-// implements the earlier revision of the newtypes spec, so this sample is banked on AllFeaturesV2 alone.
+// a class that defines its own copy converts by running that Clone with the operand as this.
Newtypes/Program.mist
@@ -1,3 +0,0 @@
-// Newtypes — Demonstrates newtype features in Mist.
-//
-// This sample showcases:
@@ -62 +58,0 @@
-// Newtypes from primitives
@@ -67 +62,0 @@
-// Newtype from struct
@@ -70 +64,0 @@
-// Newtype from class
OpenUnions/Program.mist
@@ -1,14 +1 @@
-// OpenUnions -- A union over a generic's OWN type parameters: `T | R` inside `Pair<T, R>`, `K?` inside
-// `Slot<K>` and `Box<K>`, and the same inside generic methods.
-//
-// Mist sorts a union and merges duplicates once its type arguments are filled in, so `T | R` is
-// `int | string` at both `Pair<int, string>` and `Pair<string, int>`, and plain `int` at `Pair<int, int>`.
-// A C# generic fills its parameters in by position and can do neither, so each declaration below is
-// emitted once per instantiation the program uses. Without that, none of this compiles: the open union
-// has no C# type, and an unconstrained `K?` lowered to a bare `K` cannot hold absence at `int`.
-//
-// V2-ONLY. Classic refuses this program in its own checker (measured 2026-09-19): it does not merge
-// `int | int` into `int` (MIST_TC_0071, and MIST_TC_0001 for the nested `Cell`), refuses `void` assigned
-// to a field (MIST_TC_0070), cannot pass `K?` where `int?` is expected (MIST_TC_0072), sees no member
-// inherited through a generic derived type (MIST_UNDEFINED_MEMBER), and implements an earlier newtypes
-// revision that gives a newtype none of its source's members.
+// Union normalization and unconstrained optionals require per-instantiation emission because C# generics cannot express their closed shapes.
OperatorOverloads/Program.mist
@@ -5,3 +5 @@
-// Every printed value below is computed THROUGH a declared operator, so a dropped or misspelled one
-// fails the build or changes a line. `*` takes the scalar on the LEFT, so `3 * a` is found on the
-// right operand's type, and `<` and `>` order by length, so unequal vectors can be neither.
+// The left scalar forces lookup on the right operand's type; equal-length unequal vectors distinguish ordering from equality.
OptionalDefaultability/Program.mist
@@ -1 +0,0 @@
-// OptionalDefaultability — Demonstrates the optional defaultability system.
OptionalTypeParameters/Program.mist
@@ -1,9 +1 @@
-// OptionalTypeParameters -- Type argument inference through an OPTIONAL parameter.
-//
-// `T?` is `T | void`, so a generic method whose only mention of T is an optional slot has to read
-// the argument against that slot's PRESENT constituent to learn anything. T appears nowhere else in
-// any signature below, so every call here is MIST0391 without that rule
-// and the sample fails to compile rather than printing something wrong.
-//
-// Every argument is present, which keeps each line cross-checked against classic: classic refuses an
-// ABSENT one (MIST_TC_0072). samples/OpenUnions passes absent ones.
+// These present-only calls isolate inference through the optional's present constituent; samples/OpenUnions covers absence.
@@ -85 +76,0 @@
-        // The result really is a string, so it carries string's own members forward.
OverloadedIndexers/Program.mist
@@ -5,4 +5 @@
-// An index reaches the indexer its argument selects, as a call reaches its overload. Every read and write
-// below goes through the indexer its type declares SECOND, typed where the first would be refused, so a
-// line reaching the first would prove nothing. Classic types an index by the first indexer, so this sample
-// is banked on AllFeaturesV2 alone.
+// Each access selects the second declared indexer with a type the first rejects, so first-indexer selection cannot pass.
Overloading/MathHelper.mist
@@ -1,2 +0,0 @@
-// MathHelper — Demonstrates method overloading with a static utility class
-// and cross-hierarchy overloading with inheritance.
@@ -10 +7,0 @@
-    // Overloaded static methods: same name, different parameter counts/types
Overloading/Printer.mist
@@ -1,2 +0,0 @@
-// Printer — Demonstrates method overloading and constructor overloading.
-// Multiple methods with the same name but different parameter types.
@@ -12 +9,0 @@
-    // Overloaded constructors: different parameter signatures
@@ -22 +18,0 @@
-    // Overloaded methods: same name, different parameter types
Overloading/Program.mist
@@ -1 +0,0 @@
-// Overloading — Covers method overloading.
@@ -19 +17,0 @@
-        // Constructor overloading: default vs parameterized
@@ -23 +20,0 @@
-        // Static method overloading
Ownership/Program.mist
@@ -7 +6,0 @@
-// Non-owned type — does NOT opt into cooperation contract
@@ -19 +17,0 @@
-    // Readonly method — callable from owned binding
@@ -25 +22,0 @@
-    // Readonly method — callable from owned binding
@@ -31 +27,0 @@
-    // Mutable method — HIDDEN from owned binding (not callable)
@@ -44 +39,0 @@
-    // Helper: returns an owned string (owned-returning function — valid provenance)
@@ -54 +48,0 @@
-        // Readonly methods are callable
@@ -59 +52,0 @@
-        // Field assignment from an owned-returning method — provenance satisfied
@@ -63 +55,0 @@
-        // Field assignment by moving a local owned string — provenance satisfied
@@ -66 +57,0 @@
-        // moved is now dead
@@ -69 +59,0 @@
-        // Field assignment from an IClonable source (shared string auto-clones) — provenance satisfied
@@ -71,2 +61 @@
-        w.Label = sharedLabel;  // string implements IClonable; compiler auto-inserts .Clone()
-        // sharedLabel is still usable — clone produced an independent value
+        w.Label = sharedLabel;
@@ -76 +64,0 @@
-        // Move to another owned binding — proves move semantics work on non-owned types
@@ -80,2 +67,0 @@
-        // Contrast: an UNRESTRICTED binding of the same type CAN call mutable methods.
-        // The restriction only applies to owned bindings — shared bindings are unaffected.
@@ -83 +69 @@
-        shared.SetValue(99);  // mutable method callable — not an owned binding
+        shared.SetValue(99);
@@ -90 +75,0 @@
-// Owned type — opts into cooperation contract
@@ -114,2 +98,0 @@
-    // Mutable method — callable because Engine is an owned type
-    // Cooperation contract: field assignment from parameter is safe (value type int)
@@ -133 +115,0 @@
-        // Mutable method callable — Engine opts into cooperation contract
@@ -137 +118,0 @@
-        // Another mutable call
@@ -141 +121,0 @@
-        // Readonly method also callable
@@ -153 +132,0 @@
-    // Constructor takes owned parameter — satisfies cooperation contract
@@ -164 +142,0 @@
-    // Mutable method takes owned parameter — provenance satisfied
@@ -179 +156,0 @@
-        // Constructor call satisfies provenance for owned binding field assignment
@@ -183 +159,0 @@
-        // Replace via method that takes owned parameter — provenance satisfied
@@ -188 +163,0 @@
-        // Direct field assignment with fresh constructor call — provenance satisfied
@@ -232 +206,0 @@
-    // Mutable method taking an owned parameter — implicit clone fires at call site
@@ -248 +221,0 @@
-        // Non-owned source
@@ -252 +224,0 @@
-        // Explicit clone into an owned binding — IClonable bridge
@@ -256 +227,0 @@
-        // Modify the shared original — owned clone is unaffected
@@ -261,3 +231,0 @@
-        // IMPLICIT clone — assigning the non-owned `shared` directly to an owned binding.
-        // The compiler detects the source isn't owned, sees Config implements IClonable,
-        // and auto-inserts the .Clone() call. No manual .Clone() written here.
@@ -267 +234,0 @@
-        // shared is still usable — the implicit clone produced an independent value
@@ -272,2 +238,0 @@
-        // IMPLICIT clone at the owned-PARAMETER boundary — `shared` is non-owned, but the
-        // ConfigVault constructor takes `owned Config`. The compiler auto-inserts .Clone().
@@ -277 +241,0 @@
-        // shared still usable — vault holds an independent clone
@@ -282,2 +245,0 @@
-        // IMPLICIT clone at the owned-FIELD assignment via owned-parameter method.
-        // Replace takes `owned Config`; passing non-owned `shared` auto-clones.
@@ -298 +259,0 @@
-    // Receives a borrowed Config, clones it into an owned binding
@@ -301 +262 @@
-        owned Config mine = c;  // implicit clone — c is borrowed, not owned
+        owned Config mine = c;
@@ -305 +265,0 @@
-    // Receives a frozen Config, clones it into an owned binding
@@ -308 +268 @@
-        owned Config mine = c;  // implicit clone — c is frozen, not owned
+        owned Config mine = c;
@@ -312 +271,0 @@
-    // Receives a readonly ref Config, clones it into an owned binding
@@ -315 +274 @@
-        owned Config mine = c;  // implicit clone — c is a readonly ref, not owned
+        owned Config mine = c;
@@ -323 +281,0 @@
-        // Lend as borrowed — the callee clones it into an owned value
@@ -325 +282,0 @@
-        // Lend as frozen
@@ -327 +283,0 @@
-        // Lend as readonly ref
@@ -330 +285,0 @@
-        // The original is untouched — clones were independent copies
@@ -361 +315,0 @@
-        // Lend as readonly ref — owner enters LentReadonly, regains Live after
@@ -365 +318,0 @@
-        // Lend as frozen — owner enters LentFrozen, regains Live after
@@ -370 +322,0 @@
-        // Lend as borrowed — owner enters LentRef, regains Live after
@@ -385,3 +337,3 @@
-        var b = a;            // unrestricted — a and b reference the same object
-        b.SetValue(42);       // mutate through b
-        Console.WriteLine($"[aliasing] a={a.Describe()}");   // change visible through a
+        var b = a;
+        b.SetValue(42);
+        Console.WriteLine($"[aliasing] a={a.Describe()}");
@@ -428 +379,0 @@
-        // Original unaffected — value types are copied across every tier
@@ -449 +399,0 @@
-        // Read
@@ -451 +400,0 @@
-        // Write
@@ -454 +402,0 @@
-        // Re-lend further
@@ -464 +411,0 @@
-        // Owner regains access after the borrow returns
@@ -482 +428,0 @@
-        // Live: all actions permitted
@@ -484,2 +430,2 @@
-        Console.WriteLine($"[truth-table] live read={e.GetRpm()}");  // read
-        e.Rev(100);                                                  // write
+        Console.WriteLine($"[truth-table] live read={e.GetRpm()}");
+        e.Rev(100);
@@ -487,2 +433,2 @@
-        View(e);                                                     // live view (readonly ref)
-        Freeze(e);                                                   // freeze
+        View(e);
+        Freeze(e);
@@ -490 +435,0 @@
-        // After the frozen lease returns, the owner is Live again and may write.
@@ -511 +455,0 @@
-        // Move owned → owned
@@ -514 +457,0 @@
-        // e1 is now dead
@@ -517 +459,0 @@
-        // Move owned → unrestricted
@@ -520 +461,0 @@
-        // e3 is now dead, e4 holds value without ownership tracking
@@ -523 +463,0 @@
-        // Move into function parameter
@@ -526 +465,0 @@
-        // e5 is now dead
@@ -540 +478,0 @@
-        // Explicit default(T) into an owned binding
@@ -544 +481,0 @@
-        // Bare default with explicitly-typed owned LHS
@@ -548,2 +484,0 @@
-        // default produces a fresh graph — e1 and e2 are independent.
-        // Mutating e1 does not affect e2 (proves no shared default instance).
@@ -558 +492,0 @@
-// Non-owned type with SOME fields opted into ownership
@@ -564 +497,0 @@
-    // Non-owned field — freely mutatable
@@ -580 +512,0 @@
-    // This method only mutates non-owned fields → no owned binding required
@@ -586 +517,0 @@
-    // Readonly method — no mutation, always callable
@@ -604 +534,0 @@
-        // Owned binding — full access including extraction
@@ -608 +537,0 @@
-        // UpdateContent writes to owned field — provenance via owned parameter
@@ -612 +540,0 @@
-        // BumpVersion only mutates Version (non-owned) — no ownership semantics
@@ -616 +543,0 @@
-        // Direct field assignment to owned field from an owned source — provenance satisfied
@@ -621 +547,0 @@
-        // IClonable source into owned field — auto-clone
@@ -623 +549 @@
-        doc.Content = shared;  // string is IClonable → .Clone() inserted
+        doc.Content = shared;
@@ -627 +552,0 @@
-        // Non-owned field freely assignable (int is a value type)
@@ -633 +558 @@
-        sharedDoc.UpdateContent("shared-updated");  // allowed — provenance on param
+        sharedDoc.UpdateContent("shared-updated");
@@ -635 +560 @@
-        var readContent = sharedDoc.Content;  // clone-read — string is IClonable
+        var readContent = sharedDoc.Content;
@@ -645 +569,0 @@
-// All fields must be owned types or IClonable
@@ -648 +571,0 @@
-    // String implements IClonable — accepted
@@ -651 +573,0 @@
-    // Int is a value type — accepted
@@ -685 +606,0 @@
-        // Direct field assignment — provenance from owned-returning expression
@@ -693 +613,0 @@
-// Type with two owned fields for demonstrating independent field states
@@ -718 +637,0 @@
-        // Move Left out — Left enters Moved, Right is still Live
@@ -722 +640,0 @@
-        // Sibling field Right is still accessible
@@ -725,2 +643 @@
-        // Clone out of Right — Right stays Live (IClonable fallback, no move)
-        var cloned = pair.Right;  // string is IClonable → .Clone(), Right stays Live
+        var cloned = pair.Right;
@@ -730 +646,0 @@
-        // Restore Left — move a new value back in, field returns to Live
@@ -734,2 +649,0 @@
-        // Now both fields are Live again — parent composite is Live
-        // Parent can be frozen/borrowed/moved again
@@ -753 +666,0 @@
-        // Freeze Left — Left enters LentFrozen, composite is LentFrozen
@@ -757 +669,0 @@
-        // Sibling Right is still fully accessible (sibling independence)
@@ -760 +671,0 @@
-        // Can still write to Right (sibling is Live, unaffected by Left's freeze)
@@ -767 +677,0 @@
-        // Freeze scope ends — Left returns to Live, composite returns to Live
@@ -770 +679,0 @@
-        // Now parent can be passed around again (composite is Live)
@@ -777 +685,0 @@
-// Type demonstrating methods with different inferred this-tiers
@@ -789 +696,0 @@
-    // Inferred this-tier: borrowed (writes to owned field)
@@ -795 +701,0 @@
-    // Inferred this-tier: readonly ref (only reads owned fields)
@@ -801 +706,0 @@
-    // Explicit this-tier annotation: frozen
@@ -807 +711,0 @@
-    // Explicit this-tier annotation: owned (consumes the receiver)
@@ -825 +728,0 @@
-        // Summary() only reads → inferred readonly ref → callable from owned binding
@@ -828 +730,0 @@
-        // Deposit() writes to owned field → inferred borrowed → owned satisfies borrowed
@@ -832 +733,0 @@
-        // PeekName() declared 'with frozen' → owned satisfies frozen
@@ -840 +740,0 @@
-        // 'with owned' — consumes the receiver
@@ -842 +742 @@
-        var result = closing.Close();  // closing is moved into Close()
+        var result = closing.Close();
```

</details>

#### 2026-11-12 · [`c4202fcf5`](https://github.com/LynxStar/MistLang/commit/c4202fcf5b6b7a2aa564ef3d21c770672e4cbed8) · Contract

**Close dependent slots with captured values in the model and the binder's core (MIST-1285)**

MIST-1285 cites runtime-dependent-values stage 1. Four samples now provide nonnegative array or span lengths. The two counters still increment once and return the old positive values on the exercised paths. The new fallback zero would hide a negative size outside those paths.

<details>
<summary>Source changes · Attributes, NamedAllocationElements, SizedSequencePatterns, StampableTypes</summary>

```diff
Attributes/Program.mist
@@ -154 +154 @@
-    LookupTable(int size)
+    LookupTable(ZeroOrPositiveInt size)
NamedAllocationElements/Program.mist
@@ -51 +51 @@
-    private static int NextAllocationSize()
+    private static ZeroOrPositiveInt NextAllocationSize()
@@ -54 +54,7 @@
-        return allocationSizeCalls + 1;
+        var size = allocationSizeCalls + 1;
+        if(size >= 0)
+        {
+            return size;
+        }
+
+        return 0;
SizedSequencePatterns/Program.mist
@@ -31 +31 @@
-    private static unknown Produce(int length)
+    private static unknown Produce(ZeroOrPositiveInt length)
@@ -53 +53 @@
-    private static string DescribeSpan(int length)
+    private static string DescribeSpan(ZeroOrPositiveInt length)
@@ -64 +64 @@
-    private static string DescribeReadOnly(int length)
+    private static string DescribeReadOnly(ZeroOrPositiveInt length)
StampableTypes/Program.mist
@@ -94 +94 @@
-    private static int NextSize()
+    private static ZeroOrPositiveInt NextSize()
@@ -97 +97,7 @@
-        return sizeCalls + 1;
+        var size = sizeCalls + 1;
+        if(size >= 0)
+        {
+            return size;
+        }
+
+        return 0;
```

</details>

#### 2026-11-02 · [`c28c95069`](https://github.com/LynxStar/MistLang/commit/c28c9506941c4a9b9492ab56a58f13e57d5d3a48) · Source

**fix: consume owned Result inspection snapshots (MIST-1177)**

MIST-1177 consumes inspection snapshots. Names the pair and handles the failure side as well. The success inputs still give the same IDs. No separate ruling cited.

<details>
<summary>Source changes · ResultFoundation</summary>

```diff
ResultFoundation/Resources.mist
@@ -93 +93,2 @@
-            if (result.Inspect() is (true, var token))
+            var inspected = result.Inspect();
+            if (inspected is (true, var token))
@@ -99 +104,2 @@
-            if (Make(5).Inspect() is (true, var token))
+            var inspected = Make(5).Inspect();
+            if (inspected is (true, var token))
```

</details>

#### 2026-10-25 · [`08b951691`](https://github.com/LynxStar/MistLang/commit/08b951691c0a14cc252b8734c86a1a780e2f0f6b) · Comment

**refactor(diagnostics)!: reissue every public code as MISTnnnn with the crosswalk (MIST-1080)**

MIST-1080 explicitly cites the diagnostics reissue at efdaccc6. Updates obsolete code references in six samples. No executed difference.

<details>
<summary>Source changes · CSharpInteropV2, ConstructorConstraintSignatures, GenericExtensionMethods, OptionalTypeParameters, TopLevelStatements, Variadics</summary>

```diff
CSharpInteropV2/Program.mist
@@ -66 +66 @@
-        // cached type instance resolved during Pass 2, producing MIST_UNDEFINED_MEMBER.
+        // cached type instance resolved during Pass 2, producing the historical code MIST_UNDEFINED_MEMBER.
ConstructorConstraintSignatures/Program.mist
@@ -6 +6 @@
-// constructor constraint (MIST_CONSTRAINT_0008), so this sample is referenced from AllFeaturesV2 alone.
+// constructor constraint (the historical code MIST_CONSTRAINT_0008), so this sample is referenced from AllFeaturesV2 alone.
GenericExtensionMethods/Program.mist
@@ -5 +5 @@
-// (MIST_UNDEFINED_TYPE_ARGUMENT), so this sample is referenced from AllFeaturesV2 and not AllFeatures.
+// (the historical code MIST_UNDEFINED_TYPE_ARGUMENT), so this sample is referenced from AllFeaturesV2 and not AllFeatures.
OptionalTypeParameters/Program.mist
@@ -5 +5 @@
-// any signature below, so every call here is MIST_PM_TYPE_ARGUMENTS_NOT_INFERRED without that rule
+// any signature below, so every call here is MIST0391 without that rule
TopLevelStatements/Disambiguation.mist
@@ -9 +9 @@
-// If entry_point were not set, this would be a compile error (MIST_EP_0002).
+// If entry_point were not set, this would be a compile error (MIST0110).
Variadics/Program.mist
@@ -166 +166 @@
-        //        every TArgs (a fixed-arity target would be MIST_VAR_0011, see Requirement 21).
+        //        every TArgs (a fixed-arity target would be MIST0415, see Requirement 21).
```

</details>

#### 2026-10-11 · [`9d2cf88b2`](https://github.com/LynxStar/MistLang/commit/9d2cf88b22d66a01a5a73819da00f529bca871c7) · Comment

**fix(emitter): Close constructor constraint factories in their definition's terms**

MIST-021 cites generic-constraints §8.4. Extends a comment about the generic Box factory alongside new coverage. No old call removed.

<details>
<summary>Source changes · ConstructorConstraintSignatures</summary>

```diff
ConstructorConstraintSignatures/Program.mist
@@ -4 +4,2 @@
-// constraint does. Runs on the experimental pipeline only: classic cannot resolve a type parameter in a
+// constraint does. The generic Box closes `new(int)` and `new(A)` through its own `Box(V held)`, a static
+// member reaching its factory. Runs on the experimental pipeline only: classic cannot resolve a type parameter in a
```

</details>

#### 2026-10-03 · [`ba6198dcb`](https://github.com/LynxStar/MistLang/commit/ba6198dcb0d040d16feaadd99025b4593911fdcf) · Comment

**fix(context): preserve optional reference keys and bind all method entries**

Removes the workaround explanation about independent generic keys when extending StructuredContext. The message still flags erased generic propagation. The old output was not disowned.

<details>
<summary>Source changes · StructuredContext</summary>

```diff
StructuredContext/Program.mist
@@ -315,5 +342,0 @@
-        // NOTE: Generic constructed types (e.g., Holder<int> vs Holder<string>) are
-        // independent context keys per the design. Due to a context checker limitation
-        // with generic type matching, we demonstrate independent keys using distinct
-        // non-generic wrapper types (IntHolder vs StringHolder) which proves the same
-        // concept: different types are independent context keys.
```

</details>

#### 2026-10-02 · [`4ee1e2fd3`](https://github.com/LynxStar/MistLang/commit/4ee1e2fd3826e1a3024838f0a099efd9fae1a42d) · Migration

**chore(samples): Fold the classic orchestrator into AllFeaturesV2 and delete what only classic read**

The message retires the parallel AllFeatures sample harness. Its local unknown demo changes namespace and moves to V2, which gains the call and seven lines. V2 loses only introductory comments. The retired AllFeatures.out is a different file. No authority cited to weaken a V2 observation and none removed.

<details>
<summary>Source changes · AllFeatures, AllFeaturesV2</summary>

```diff
AllFeatures/Program.mist
@@ -1,87 +0,0 @@
-// AllFeatures — Orchestrator that exercises every implemented Mist feature
-// by calling into each feature sample project via [[references]].
-
-using Standard;
-
-namespace AllFeatures;
-
-public class Program
-{
-    public static void Main(string[] args)
-    {
-        Console.WriteLine("=== AllFeatures Mist Sample ===");
-        FirstClassFunctions.Program.RunDemo();
-        Primitives.Program.RunDemo();
-        Classes.Program.RunDemo();
-        ShapeAbstracts.Program.RunDemo();
-        GenericTypes.Program.RunDemo();
-        Overloading.Program.RunDemo();
-        VoidType.Program.RunDemo();
-        CastOperators.Program.RunDemo();
-        PatternMatching.Program.RunDemo();
-        DefaultKeyword.Program.RunDemo();
-        Tuples.Program.RunDemo();
-        TypeUnions.Program.RunDemo();
-        ExtensionMethods.Program.RunDemo();
-        TypeAliases.Program.RunDemo();
-        UnknownTypeDemo.RunDemo();
-        Enums.Program.RunDemo();
-        Inheritance.Program.RunDemo();
-        Properties.Program.RunDemo();
-        Namespaces.Program.RunDemo();
-        GenericConstraints.Program.RunDemo();
-        DependentTypes.Program.RunDemo();
-        ReadonlyContexts.Program.RunDemo();
-        SwitchExpressions.Program.RunDemo();
-        PropertyInitializers.Program.RunDemo();
-        ArrayLiterals.Program.RunDemo();
-        RefinementTypes.Program.RunDemo();
-        UnknownReadonlySemantics.Program.RunDemo();
-        Newtypes.Program.RunDemo();
-        EnumReadonlyRestriction.Program.RunDemo();
-        RegexLiterals.Program.RunDemo();
-        StructuredContext.Program.RunDemo();
-        AdhocRefinementConstraints.Program.RunDemo();
-
-        RefParameters.Program.RunDemo();
-        NestedScoping.Program.RunDemo();
-        RefinementComparison.Program.RunDemo();
-        ArrayBoundsFlowAnalysis.Program.RunDemo();
-        TopLevelStatements.Program.RunDemo();
-        GlobalUsings.Program.RunDemo();
-        ReadonlyLocals.Program.RunDemo();
-        StructuredConcurrency.Program.RunDemo();
-        StructInheritance.Program.RunDemo();
-        AssociatedTypes.Program.RunDemo();
-        Iterators.Program.RunDemo();
-        TypeArgumentInference.Program.RunDemo();
-        OptionalTypes.Program.RunDemo();
-        AssemblyTypeProvider.Program.RunDemo();
-        ClrRefInterop.Program.RunDemo();
-        RefStructs.Program.RunDemo();
-        ExtensionMethodBinding.Program.RunDemo();
-        TuplePatternMatching.Program.RunDemo();
-        ArityOverloads.Program.RunDemo();
-        VoidValueLiteral.Program.RunDemo();
-        DropSemantics.Program.RunDemo();
-        AsyncDropChaining.Program.RunDemo();
-        Ownership.Program.RunDemo();
-        OptionalDefaultability.Program.RunDemo();
-        SubstructuralFieldDiscipline.Program.RunDemo();
-        DefiniteAssignment.Program.RunDemo();
-        StackOnlyTypes.Program.RunDemo();
-        DependentTypeRefinementConstraints.Program.RunDemo();
-        TargetTypedNew.Program.RunDemo();
-        AsOperator.Program.RunDemo();
-        AnonymousTypes.Program.RunDemo();
-        DisposableDropInterop.Program.RunDemo();
-        Attributes.Program.RunDemo();
-        FullAccessibilityModel.Program.RunDemo();
-        Variadics.Program.RunDemo();
-        RangesAndIndices.Program.RunDemo();
-        StormAnonymousGroups.Program.RunDemo();
-        AbstractTypes.Program.RunDemo();
-        CSharpInteropV2.Program.RunDemo();
-        Console.WriteLine("=== Done! ===");
-    }
-}
AllFeatures/mist.toml
@@ -1,74 +0,0 @@
-name = "AllFeatures"
-
-[references]
-Primitives = { path = "../Primitives" }
-Classes = { path = "../Classes" }
-ShapeAbstracts = { path = "../ShapeAbstracts" }
-GenericTypes = { path = "../GenericTypes" }
-Overloading = { path = "../Overloading" }
-VoidType = { path = "../VoidType" }
-CastOperators = { path = "../CastOperators" }
-PatternMatching = { path = "../PatternMatching" }
-DefaultKeyword = { path = "../DefaultKeyword" }
-Tuples = { path = "../Tuples" }
-TypeUnions = { path = "../TypeUnions" }
-ExtensionMethods = { path = "../ExtensionMethods" }
-TypeAliases = { path = "../TypeAliases" }
-Enums = { path = "../Enums" }
-Inheritance = { path = "../Inheritance" }
-Properties = { path = "../Properties" }
-Namespaces = { path = "../Namespaces" }
-GenericConstraints = { path = "../GenericConstraints" }
-DependentTypes = { path = "../DependentTypes" }
-ReadonlyContexts = { path = "../ReadonlyContexts" }
-SwitchExpressions = { path = "../SwitchExpressions" }
-PropertyInitializers = { path = "../PropertyInitializers" }
-ArrayLiterals = { path = "../ArrayLiterals" }
-RefinementTypes = { path = "../RefinementTypes" }
-UnknownReadonlySemantics = { path = "../UnknownReadonlySemantics" }
-Newtypes = { path = "../Newtypes" }
-EnumReadonlyRestriction = { path = "../EnumReadonlyRestriction" }
-RegexLiterals = { path = "../RegexLiterals" }
-StructuredContext = { path = "../StructuredContext" }
-AdhocRefinementConstraints = { path = "../AdhocRefinementConstraints" }
-
-RefParameters = { path = "../RefParameters" }
-NestedScoping = { path = "../NestedScoping" }
-RefinementComparison = { path = "../RefinementComparison" }
-ArrayBoundsFlowAnalysis = { path = "../ArrayBoundsFlowAnalysis" }
-TopLevelStatements = { path = "../TopLevelStatements" }
-GlobalUsings = { path = "../GlobalUsings" }
-ReadonlyLocals = { path = "../ReadonlyLocals" }
-StructuredConcurrency = { path = "../StructuredConcurrency" }
-StructInheritance = { path = "../StructInheritance" }
-AssociatedTypes = { path = "../AssociatedTypes" }
-Iterators = { path = "../Iterators" }
-TypeArgumentInference = { path = "../TypeArgumentInference" }
-OptionalTypes = { path = "../OptionalTypes" }
-AssemblyTypeProvider = { path = "../AssemblyTypeProvider" }
-ClrRefInterop = { path = "../ClrRefInterop" }
-RefStructs = { path = "../RefStructs" }
-ExtensionMethodBinding = { path = "../ExtensionMethodBinding" }
-TuplePatternMatching = { path = "../TuplePatternMatching" }
-ArityOverloads = { path = "../ArityOverloads" }
-FirstClassFunctions = { path = "../FirstClassFunctions" }
-VoidValueLiteral = { path = "../VoidValueLiteral" }
-DropSemantics = { path = "../DropSemantics" }
-AsyncDropChaining = { path = "../AsyncDropChaining" }
-Ownership = { path = "../Ownership" }
-OptionalDefaultability = { path = "../OptionalDefaultability" }
-SubstructuralFieldDiscipline = { path = "../SubstructuralFieldDiscipline" }
-DefiniteAssignment = { path = "../DefiniteAssignment" }
-StackOnlyTypes = { path = "../StackOnlyTypes" }
-DependentTypeRefinementConstraints = { path = "../DependentTypeRefinementConstraints" }
-TargetTypedNew = { path = "../TargetTypedNew" }
-AsOperator = { path = "../AsOperator" }
-AnonymousTypes = { path = "../AnonymousTypes" }
-DisposableDropInterop = { path = "../DisposableDropInterop" }
-Attributes = { path = "../Attributes" }
-FullAccessibilityModel = { path = "../FullAccessibilityModel" }
-Variadics = { path = "../Variadics" }
-RangesAndIndices = { path = "../RangesAndIndices" }
-StormAnonymousGroups = { path = "../StormAnonymousGroups" }
-AbstractTypes = { path = "../AbstractTypes" }
-CSharpInteropV2 = { path = "../CSharpInteropV2" }
AllFeaturesV2/Program.mist
@@ -1,3 +1,2 @@
-// AllFeaturesV2 -- Orchestrator that exercises every sample currently working on
-// the experimental (v2) compiler pipeline, by calling into each sample project
-// via [references].
+// AllFeaturesV2 -- Orchestrator that exercises every working sample by calling
+// into each sample project via [references].
@@ -5,3 +4,3 @@
-// THIS FILE IS THE RECORDED V2 PROGRESSION. A sample is "working on v2" if and
-// only if it is referenced here and its RunDemo() is called below. Enabling a
-// sample means adding it in both places and extending the stored baseline at
+// THIS FILE IS THE RECORD. A sample is working if and only if it is referenced
+// here and its RunDemo() is called below. Banking a sample means adding it in
+// both places and extending the stored baseline at
AllFeatures/UnknownType.mist → AllFeaturesV2/UnknownType.mist
@@ -1 +1 @@
-// AllFeatures UnknownType demo — demonstrates the user-facing `unknown`
+// AllFeaturesV2 UnknownType demo — demonstrates the user-facing `unknown`
@@ -9,3 +9 @@
-// This file is additive: it is a new file in `samples/AllFeatures/`
-// rather than a modification of the existing `Program.mist`. The
-// demonstration is invoked from `Program.Main` via
+// The demonstration is invoked from `Program.Main` via
@@ -23 +21 @@
-namespace AllFeatures;
+namespace AllFeaturesV2;
@@ -60 +58 @@
-// Invoked from `AllFeatures.Program.Main`.
+// Invoked from `AllFeaturesV2.Program.Main`.
```

</details>

#### 2026-10-01 · [`fcb2d9670`](https://github.com/LynxStar/MistLang/commit/fcb2d9670abcb178b1aa6ad23cd8ed8b1e571ae7) · Decision

**feat(v2): Start a derived default from its base's default, never its base's constructor**

The message records the October 1 defaultability §§6, 9.4 and 9.7 decision over class-inheritance §8. It also initializes _lastCreated explicitly. The decision concerns base defaults. It does not by itself require that exact placeholder. No prior output replaced.

<details>
<summary>Source changes · NestedScoping</summary>

```diff
NestedScoping/Program.mist
@@ -193 +193 @@
-    Product _lastCreated;
+    Product _lastCreated = new Product("none", 0);
```

</details>

## For the owner

- Decide whether the outside-holder query in `48c1338b1^` must still be demonstrated alongside the new field-through-element query. I would preserve both routes if they are supported, with the intended binding decided independently of the emitted code.
- Treat the Razor withdrawal as a scope decision when assessing sample coverage. The history records a redesign plan, without a replacement in this bank. Only the owner can decide whether that demonstration should return.
- I would require a separate explanation for any edit to a banked line, even if the patch mostly adds coverage. Compare the parent’s program and inputs with the new ones, state both expected observations before capture, and name the ruling when an old behavior is retired. In particular, consider whether to recover the nested Result and owned-error examples now that projected tokens are exercised again.
- The EnumObjects and ClrFlags provenance descriptions still describe older contracts. Keep the distinction between historical provenance and the current JSON and flag rules explicit when those samples next change.
