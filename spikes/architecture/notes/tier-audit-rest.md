# MIST-4712 · Test tier audit

This audit puts each missing classification in xUnit metadata, where discovery and
filtering can read it. It classifies 1,016 methods in 135 files.
Tests with an existing trait keep it. No test body, test data, fixture, compiler
source or sample changed. No cases were added or removed. No fields or settable
properties were added, and there is no language correction.

The baseline is `b4058233564a76af9713337e6724aa5809be129d`.
Case counts come from the before-and-after solution ledger TRX files, joined
to class and method metadata, including traits shared across partial
declarations. Each theory row counts once. FsCheck trials and repeated
parses inside a case count toward its cost.

## Cases by tier

Each arrow shows the before and after count. A single value means the count is
the same in both runs. The full solution ran 29,074 cases in each
run, including directories outside the audit.

| Directory | Tier 1 | Tier 2 | Tier 3 | Tier 4 | Tier 5 | Tier 6 | Unclassified | Total |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `Analysis` | 0 | 0 → 15 | 0 | 0 | 0 | 0 | 15 → 0 | 15 |
| `Backend` | 677 → 741 | 679 → 681 | 132 → 171 | 13 → 202 | 0 | 0 | 294 → 0 | 1,795 |
| `Common` | 283 → 313 | 1 | 0 | 0 | 0 | 0 | 30 → 0 | 314 |
| `Driver` | 257 → 262 | 211 → 218 | 18 → 68 | 44 → 50 | 0 | 0 | 68 → 0 | 598 |
| `Mist.CLI.Tests` | 186 → 191 | 63 → 83 | 27 → 46 | 6 | 1 | 0 | 44 → 0 | 327 |
| `ProgramAnalysis` | 6,738 → 6,792 | 9,363 | 94 | 55 → 615 | 0 | 0 | 614 → 0 | 16,864 |
| `ReadonlyContexts` | 0 | 0 | 0 → 2 | 0 → 1 | 0 | 0 | 3 → 0 | 3 |
| `Semantics` | 1,517 → 1,533 | 2,238 → 2,278 | 270 | 0 → 764 | 0 | 0 | 820 → 0 | 4,845 |
| **In scope** | 9,658 → 9,832 | 12,555 → 12,639 | 541 → 651 | 118 → 1,638 | 1 | 0 | 1,888 → 0 | 24,761 |

## How the labels were assigned

- A direct decision on constructed inputs is Tier 1. One module exercising its
  own internal chain is Tier 2.
- The real lexer and parser together exercise the syntax component at Tier 3.
  This follows the recovery instruction for the two readonly properties
  that assert only on the parsed modifier or block. The readonly and
  abstract declaration round trips also cross the printer-to-parser boundary
  and are Tier 4.
- `ProgramModelProbe` creates a temporary directory, lexes and parses a source
  fixture, supplies ambient type shells and builds the model.
  `StandardModelProbe` also loads and parses the real Standard library.
  Crossing from parsed syntax into the model is Tier 4. Some fixtures also run
  Stage 5 on the model. SDK discovery and valid-package resolution that can
  invoke the SDK or restore process are also Tier 4 by their boundary.
- A suite-level assertion with real filesystem input was classified by its
  scope. Reading a manifest, inspecting published file layout or checking
  argument handling against a real path exercises a component. The
  CLI placeholder is Tier 1 by execution cost. Its constant assertion
  establishes no product invariant.

## Candidates for narrower coverage

Two cases in `ReadonlyContexts.ReadonlyParsingPropertyTests` exercise the
real lexer to obtain tokens for readonly syntax assertions. A hand-built
token stream can retain those assertions at the parser.

The counts below are cases newly labelled Tier 4 that build a model from
source. The last column counts cases that also exercise Stage 5 or build
analysis flow graphs. Use hand-built model inputs for binding and selection,
or hand-built bodies for analysis decisions. Where a case observes a genuine
handoff, keep a small boundary check and supply a hand-built AST or model at
the boundary. Existing Tier 3 cases using the same fixtures appear in the
next section.

| Class | Cases using source → model | Of those, model → analysis |
| --- | --- | --- |
| `Backend.AsyncBindingTests` | 11 | 0 |
| `Backend.FunctionAllocationElementTypeTests` | 12 | 4 |
| `Backend.ImplicitCloneTests` | 10 | 0 |
| `Backend.InheritedStampabilityAnalysisTests` | 2 | 2 |
| `Backend.NamedAllocationElementTypeTests` | 44 | 10 |
| `Backend.SpanLengthResolutionTests` | 5 | 0 |
| `Backend.StackallocLengthInferenceTests` | 7 | 0 |
| `Backend.StackallocLengthWideningTests` | 12 | 8 |
| `Backend.StackallocTests` | 4 | 0 |
| `Backend.StampableAllocationAnalysisTests` | 10 | 10 |
| `Backend.StampableConstraintTests` | 45 | 43 |
| `Backend.StampableDeclarationTests` | 20 | 14 |
| `Backend.StructuredContextTests` | 7 | 0 |
| `ProgramAnalysis.AccessorDecisionTests` | 25 | 25 |
| `ProgramAnalysis.CastDecisionTests` | 23 | 23 |
| `ProgramAnalysis.ConformanceDecisionTests` | 16 | 16 |
| `ProgramAnalysis.DeclarationShapeDecisionTests` | 146 | 145 |
| `ProgramAnalysis.DecodedSliceDecisionTests` | 8 | 8 |
| `ProgramAnalysis.ExhaustivenessDecisionTests` | 19 | 19 |
| `ProgramAnalysis.FlowGraphTests` | 15 | 15 |
| `ProgramAnalysis.InequalityGuardDecisionTests` | 21 | 21 |
| `ProgramAnalysis.IntrinsicIndexDecisionTests` | 20 | 14 |
| `ProgramAnalysis.LiteralPredicateDecisionTests` | 81 | 81 |
| `ProgramAnalysis.LocalFunctionDecisionTests` | 28 | 22 |
| `ProgramAnalysis.NewtypeConversionDecisionTests` | 59 | 51 |
| `ProgramAnalysis.NewtypeLiteralDecisionTests` | 16 | 14 |
| `ProgramAnalysis.OperatorDecisionTests` | 27 | 26 |
| `ProgramAnalysis.PatternDecisionTests` | 30 | 30 |
| `ProgramAnalysis.ReadonlyContextDecisionTests` | 13 | 13 |
| `ProgramAnalysis.RefinedReferenceContractDecisionTests` | 12 | 12 |
| `Semantics.AnonymousTypeResolutionTests` | 8 | 0 |
| `Semantics.CallableArgumentInferenceTests` | 41 | 0 |
| `Semantics.CastSelectionTests` | 23 | 0 |
| `Semantics.ConformanceResolutionTests` | 24 | 0 |
| `Semantics.ConstructedGenericMemberAccessTests` | 18 | 0 |
| `Semantics.ConversionClassifierTests` | 44 | 0 |
| `Semantics.DeclarationDefaultAccessibilityTests` | 5 | 0 |
| `Semantics.EnumUnderlyingInferenceTests` | 16 | 0 |
| `Semantics.EnumVariantPatternResolutionTests` | 12 | 0 |
| `Semantics.ExplicitGenericInvocationTests` | 3 | 0 |
| `Semantics.ExtensionReceiverScopeTests` | 4 | 0 |
| `Semantics.FunctionTypeResolutionTests` | 55 | 0 |
| `Semantics.ImplicitConversionSelectionTests` | 39 | 0 |
| `Semantics.InferenceThroughBasesTests` | 3 | 0 |
| `Semantics.InferenceThroughOptionalsTests` | 8 | 0 |
| `Semantics.InheritedGenericMemberTests` | 11 | 0 |
| `Semantics.InheritedGenericMethodTests` | 6 | 0 |
| `Semantics.IntrinsicCloneTests` | 16 | 4 |
| `Semantics.ListPatternResolutionTests` | 12 | 0 |
| `Semantics.NestedTypeResolutionTests` | 6 | 0 |
| `Semantics.NewtypeCloneTests` | 23 | 1 |
| `Semantics.NewtypeResolutionTests` | 5 | 1 |
| `Semantics.OverloadSelectionTests` | 100 | 0 |
| `Semantics.PackBindingTests` | 10 | 0 |
| `Semantics.PackSpreadTests` | 10 | 0 |
| `Semantics.PatternResolutionTests` | 35 | 0 |
| `Semantics.PropertyPatternResolutionTests` | 51 | 0 |
| `Semantics.RangeAndIndexResolutionTests` | 9 | 0 |
| `Semantics.ReadonlyBlockTests` | 3 | 0 |
| `Semantics.RefOverloadSelectionTests` | 3 | 0 |
| `Semantics.RegexChainSelectionTests` | 13 | 8 |
| `Semantics.SelectionRecordingTests` | 7 | 0 |
| `Semantics.SignatureHidingTests` | 13 | 0 |
| `Semantics.SwitchExpressionResolutionTests` | 16 | 0 |
| `Semantics.TupleDeconstructionResolutionTests` | 8 | 0 |
| `Semantics.TuplePatternResolutionTests` | 18 | 0 |
| `Semantics.TupleTypeIdentityTests` | 10 | 0 |
| `Semantics.TypeAliasResolutionTests` | 8 | 0 |
| `Semantics.TypeArgumentFixingTests` | 13 | 0 |
| `Semantics.TypePackDeclarationTests` | 8 | 0 |
| `Semantics.TypeParameterDomainTests` | 14 | 0 |
| `Semantics.UninitializedLocalTests` | 2 | 0 |
| `Semantics.UnionNarrowingResolutionTests` | 8 | 0 |
| `Semantics.UnionTypeResolutionTests` | 11 | 0 |
| `Semantics.UnknownCovariantWideningTests` | 5 | 0 |

These fixtures account for 1,505 new Tier 4 labels on runner cases,
including 640 cases that also exercise analysis. The accumulated
coverage exceeds the Tier 4 budget of about 10–20 cases per boundary
before counting repeated executions inside a case. The labels describe
the current dependencies. The audit leaves those dependencies in place.

## Existing declarations with mismatches

The following rows count only affected cases. Source-to-model and
parse/print cases exercise a boundary beyond the declared Tier 3 component.
The Tier 2 manifest and path cases read and write real files or directories.

| Class | Declared tier | Cases | Observed dependency or cost |
| --- | --- | --- | --- |
| `Args.CliCommandSelectionTests` | 2 | 1 | real temporary project directory |
| `Backend.AccessorPromiseTests` | 3 | 8 | real lexer/parser before another phase |
| `Backend.AsyncBindingTests` | 3 | 4 | real lexer/parser before another phase, also loads Standard |
| `Backend.BinaryLiteralVerbatimEmissionPropertyTests` | 3 | 1 | 100 trials per property, real lexer/parser before another phase |
| `Backend.ClrSpellingTests` | 3 | 2 | real lexer/parser before another phase, also loads Standard |
| `Backend.ImplicitCloneTests` | 3 | 10 | real lexer/parser before another phase |
| `Backend.NamedAllocationElementTypeTests` | 3 | 2 | real lexer/parser before another phase |
| `Backend.PureFunctionTypeTests` | 3 | 11 | real lexer/parser before another phase |
| `Backend.PurityModifierTests` | 3 | 51 | real lexer/parser before another phase |
| `Backend.StackallocLengthInferenceTests` | 3 | 4 | real lexer/parser before another phase |
| `Backend.StructuredContextTests` | 3 | 9 | real lexer/parser before another phase |
| `Driver.FrameworkReferenceTrimmedLengthTests` | 2 | 1 | writes and parses a real manifest |
| `Driver.ProjectFileParserCsprojPropertiesTests` | 2 | 21 | writes and parses real manifests |
| `Driver.ProjectFileParserManifestDecisionTests` | 2 | 17 | writes and parses real manifests |
| `ProgramAnalysis.ClonableNewtypeConversionDecisionTests` | 3 | 2 | also runs Stage 5, real lexer/parser before another phase, also loads Standard |
| `ProgramAnalysis.NewtypeConversionDecisionTests` | 3 | 4 | also runs Stage 5, real lexer/parser before another phase |
| `ProgramAnalysis.NewtypeConversionDecisionTests` | 3 | 4 | real lexer/parser before another phase |
| `ProgramAnalysis.NewtypeLiteralDecisionTests` | 3 | 1 | real lexer/parser before another phase, also loads Standard |
| `ProgramAnalysis.ParamsLambdaBindingTests` | 3 | 2 | real lexer/parser before another phase |
| `ProgramAnalysis.PurityBindingRefusalTests` | 3 | 5 | real lexer/parser before another phase |
| `RepeatedCliInvocationTests` | 5 | 1 | four CLI processes over a project written to a temporary directory |
| `Semantics.BlockCallRecordingTests` | 3 | 5 | real lexer/parser before another phase |
| `Semantics.ConstructedGenericMemberAccessTests` | 3 | 8 | real lexer/parser before another phase |
| `Semantics.EnumUnderlyingInferenceTests` | 3 | 4 | real lexer/parser before another phase |
| `Semantics.ExtensionLessSpecificOverloadTests` | 3 | 19 | real lexer/parser before another phase |
| `Semantics.ExtensionLookupTests` | 3 | 8 | real lexer/parser before another phase |
| `Semantics.GenericSelfReceiverTests` | 3 | 21 | real lexer/parser before another phase |
| `Semantics.NestedScopingPropertyTests` | 3 | 1 | 100 trials per property, real lexer/parser before another phase |
| `Semantics.NestedScopingPropertyTests` | 3 | 4 | 100 trials per property |
| `Semantics.NewtypeCloneTests` | 3 | 12 | real lexer/parser before another phase |
| `Semantics.PackForwardingTests` | 3 | 18 | real lexer/parser before another phase |
| `Semantics.PackPositionTests` | 3 | 37 | real lexer/parser before another phase |
| `Semantics.PackSlotCallBindingTests` | 3 | 13 | real lexer/parser before another phase |
| `Semantics.PackTypePositionTests` | 3 | 21 | real lexer/parser before another phase |
| `Semantics.TargetTypedNewTests` | 3 | 26 | real lexer/parser before another phase |
| `Semantics.UnknownViewFilteringTests` | 3 | 6 | real lexer/parser before another phase |
| `Semantics.UsingResolutionTests` | 3 | 5 | real lexer/parser before another phase |
| `Semantics.ValuePackTests` | 3 | 58 | real lexer/parser before another phase |

Existing Tier 4 cases also exceed the scope of the named handoff when the
fixture parses source and loads Standard before exercising model-to-analysis,
or runs stages past the decision being checked.

| Class | Cases | Additional work |
| --- | --- | --- |
| `Driver.CompilerDriverGlobalUsingsTests` | 3 | Compiles a project to observe the manifest-to-binding decision |
| `Driver.StdlibParseCacheTests` | 1 | Calls the driver twice to inspect the lexer/parser cache after a failed load |
| `ProgramAnalysis.RangeIndexMemberDecisionTests` | 2 | Builds and analyzes a source fixture for the implicit index conversion |
| `ProgramAnalysis.RealFlowDecisionTests` | 3 | Lexes and parses Standard and source before checking bound numeric facts |
| `ProgramAnalysis.RealImplementationDecisionTests` | 4 | Lexes and parses Standard and source before checking bound constraints |
| `ProgramAnalysis.RefinedReturnDispatchDecisionTests` | 2 | Builds from Standard and source before the bound return reaches analysis |
| `ProgramAnalysis.SpanLengthDecisionTests` | 15 | Builds from Standard and source before checking length and slice facts |
| `ProgramAnalysis.StoredRangeDecisionTests` | 2 | Builds and analyzes a source fixture for bound identity and slice length |

## Cost limits on the newly labelled tests

The trials below are per affected property. The case count still uses the
test runner's count.

| Class | Tier | Cases | Cost |
| --- | --- | --- | --- |
| `Backend.NamespaceRootResolutionPropertyTests` | 3 | 2 | 100 trials per property |
| `Backend.NamespaceRootValidationPropertyTests` | 3 | 3 | 100 trials per property |
| `Backend.ProjectFileParserGlobalUsingsDuplicatePropertyTests` | 3 | 1 | 100 generated manifest parses inside each affected fact |
| `Backend.ProjectFileParserGlobalUsingsPropertyTests` | 3 | 2 | 100 generated manifest parses inside each affected fact |
| `Backend.ProjectFileParserPropertyTests` | 3 | 3 | 100 generated manifest parses inside each affected fact |
| `Driver.OutputTypeParsingValidationPropertyTests` | 3 | 1 | 200 generated manifest parses inside each affected fact |
| `Driver.ProjectConfigurationRoundTripPropertyTests` | 3 | 1 | 100 trials per property |
| `Driver.SdkVersionSelectionPropertyTests` | 3 | 2 | 100 trials per property |
| `ReadonlyContexts.ReadonlyParsingPropertyTests` | 3 | 2 | 100 trials per property |
| `ReadonlyContexts.ReadonlyParsingPropertyTests` | 4 | 1 | 100 trials per property |
| `Semantics.AbstractRoundTripPropertyTests` | 4 | 1 | 100 trials per property |

The source-to-model budget is recorded with the candidates above.
`Driver.FrameworkReferenceResolverTests` can discover the installed SDK
via a subprocess, and two cases of `Driver.PackageResolverDiagnosticsTests`
can run an uncached NuGet restore. These are real external dependencies in
the driver-to-tool boundary. The real SDK and restore steps carry
host-dependent costs.

## Verification

On .NET SDK 10.0.113, the solution built with zero warnings or errors,
and `dotnet format Mist.slnx --verify-no-changes` passed. The original
and classified test runs passed the same 29,074 cases with identical
runner identities. The built test assemblies contain one effective tier
for each of the 9,900 in-scope test methods. The test source diff consists
of 299 added trait attributes. The emitter's `AsyncLocal` reference describes
generated code. No checked-in compiler field uses thread-static, thread-local
or async-local storage.

The CLI comparison ran 125 samples, 293 staged programs, 39 staged facts
programs and 16 architecture programs with the built CLI. It built the
two ordinary libraries and ran `mist test` for `Testing`. All 473 exit
statuses and stderr streams matched. All 472 other stdout streams matched
byte for byte. In `Testing`, the five tests passed both times and only its
restore and test durations varied. `AllFeaturesV2` matched the 112,314-byte
checked-in baseline. The intervening main update changed only other tests'
metadata and an audit note, so the CLI comparison covers the same compiler
and programs after the rebase.

## For the owner

No language decision is needed.
