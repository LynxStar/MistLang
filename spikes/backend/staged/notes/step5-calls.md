# Step 5 calls

MIST-4644 compares the standard pipeline at `0cafde3e6` with `e3c7c55f8`.
[Source content](../../../../Source/Mist/ProgramAnalysis/Content) identifies
the selected members of a bound site. [Flow](../../../../Source/Mist/ProgramAnalysis/Flow)
adds ordering, path, closing, lifetime and dispatch information. Rules that run
before flow construction can use the source selections without building a
second graph. The staged emitter continues to read the same closed content.

## Measurements

| Measure | Before | After |
|---|---:|---:|
| Functions deriving local member selections outside Content and Flow | 110 | 0 |
| ProgramAnalysis C# files | 502 | 512 |
| ProgramAnalysis C# lines | 87,291 | 87,377 |
| All tracked lines under ProgramAnalysis including instructions | 87,369 | 87,455 |

Line counts use tracked files at each revision and include unterminated
final lines. The function count is a source audit of the readers below.
Count a named function once if it selects among site shapes or constructs
a set of implicit calls, including potential, receiver-specific and cleanup
projections. Include local functions and count lambdas with their enclosing
method. Include shared producers formerly outside Content and Flow.
Parentheses distinguish overloads. A dash marks a consumer outside the count.

Reading an already bound slot such as `InvocationExpression.Method`,
`NewExpression.Constructor`, `IndexExpression.Indexer` or initializer `Add`
does not derive a target. Likewise the count excludes access direction,
receiver provenance, conformance matching, type-only lookups, higher-order
flow and graph traversal after selection. Zero refers to independent selection
in this inventory. Readers still decide what a selected call means.

## Readers

The [inventory](../facts/CALLS.md#inventory) links to the readers. For a
partial class the row includes its other files. PC, IR, LE and the comparison
part of FM now live under Content. CL, TI, FM and DX retain callers or
forwarding entry points in their former locations.

| ID | Reader | Functions counted before | Reads now |
|---|---|---|---|
| PJ | `PurityJudge` | `JudgeNode`, `JudgeAssignment(target)`, `JudgeInitializerEntry`, `JudgeInvocation`, `JudgeLoop`, `JudgeHoles`, `JudgePattern(Held)`, `JudgeSubpattern`, `JudgeFromEnd`, `JudgeSlice`, `JudgeClone` | CallTarget, AccessorSlot, AppliedOperator.Of, IndexCalls, CountedReads, PatternCalls, IterationCalls, FormattingCalls, CopyCalls.Targets and TI/DX |
| CC | `ContextCalls` | `Walk`, `RecordSlice`, `Reach`, `Owes` | Bound callees and keys, AppliedOperator.Of, AccessorSlot.Accessors, IndexCalls.Potential, PatternCalls.Counted and GetterOf, IterationCalls.Calls, ConstructionCalls and ReleaseCalls |
| RI | `ReadonlyInference` | `Writes(node)`, `Writes(target)`, `CountWrites`, `SliceWrites`, `EntryWrites`, `CloneWrites` | AppliedOperator.Dispatch, AccessorSlot, IndexCalls.Read and ReadCount, PatternCalls, LoopEnumerators, CopyCalls.Targets and TI/DX |
| RA | `ReadonlyAnalyzer` | `Judge`, `JudgeCounted`, `JudgeEntry`, `SetProperty`, `CloneWrites` | Same sources as RI, with IndexCalls.Count and Slice, FormattingCalls and the current receiver frame |
| FE | `FieldEffects` | `Writes` | CallTarget.Selected, AppliedOperator.Dispatch and AccessorSlot, retaining the unknown construction barrier |
| CM | `CalledMember` | `Of`, `Setting`, `Chaining(Constructor)` | AccessorSlot, AppliedOperator.Dispatch, FormattingCalls.Uses and ConstructionCalls.WithArguments for handling descriptors |
| HC | `HandlingCheck` | `Written`, `DropsOf`, `DropOf` | AccessorSlot, FormattingCalls.Sites, ReleaseCalls.ForScope and Inherited |
| HV | `HeldValues` | `ImpliedAt` | IndexCalls.Potential, IterationCalls.Open and CopyCalls.Declared for implied receiver edges |
| PC | `PatternCalls` | `GetterOf`, `Of`, `CountOf`, `TestsOrBinds` | Shared demand and length tests, PositionOf and MemberOf for one element, Of for distinct slots, Counted for potential counted reads |
| VW | `ValueWrites` | `Run` | CallTarget.Callable, AccessorSlot, PatternCalls and IterationCalls.Open |
| VN | `ValueNames` | `ReturnedBy`, `Handed` | AccessorSlot and AppliedOperator.Of for aliases and handed values |
| IR | `ImplicitReceiverCalls` | `Of`, `CountedIndex`, `Counted`, `Matched` | PatternCalls, IterationCalls.Open and IndexCalls.Potential projected onto recoverable receiver expressions |
| RS | `RefStructMembers` | `Chained`, `At`, `Accessed`, `Counted`, `Looped` | ConstructionCalls.NextDeclared, AccessorSlot.OnStorage, IndexCalls.Potential, PatternCalls and IterationCalls for possible boxing |
| RW | `ReferenceReceivers` | `Called`, `Accessor` | FlowContent.WaitEdges with the ref receiver policy, MemberWaits.Roots and the task drop registry |
| OW | `ObjectMembers` | `Suspends` | FlowContent.WaitEdges with conservative access, MemberWaits.Roots and ConstructionCalls.ChainedOf |
| UT | `UsesTable.Calls` | `Calls`, `Indexing`, `Constructing`, `Compounding`, `Setting`, `Iterating`, `Counting`, `ItemMember`, `Creates`, `CloneOf`, `Drops(out)`, `collect`, `Expanded`, `walk` | CallTarget, AppliedOperator.Of, AccessorSlot.StorageCall, IndexCalls.Storage, ConstructionCalls.StorageOwner, IterationCalls, PatternCalls.MemberOf, CopyCalls.OfOperand and ReleaseCalls.Potential |
| RL | `ReadonlyLocalReceivers` | `CallOf`, `MutableGetter`, `ReadIndex`, `MutableImplicitCall` | CallTarget.OnHolder, AccessorSlot, IndexCalls.Count, IterationCalls and PatternCalls |
| RC | `ReadonlyConstrainedReceivers.Patterns` | – | PatternCalls for demanded slots on the recursively projected type |
| LE | `LoopEnumerators` | `CallsReachingPastTheEnumerator`, `CurrentReachingPastTheEnumerator` | IterationCalls with the isolated enumerator filter and ClrCallbacks.DisposeOf |
| CL | `CloneCalls` | `ForOwnedFields`, `CopiedTypes`, `FieldCloneOf`, `PurityJudge.CloneOf` | CopyCalls.Declared and ForOwnedFields with OwnedStructCopies and the clone predicate |
| CD | `CloneDispatch` | `Of`, `BindConstruction`, `AccessorUse.Selected`, `Callee` | AccessorSlot, PatternCalls, CallTarget.Callable, ConstructionCalls.ClosedChain and InitializationCalls for generic bodies |
| SP | `SignaturePass.Bodies` | `Copiers` | CopyCalls for field copies in ownership summaries |
| FM | `FormattingCallbacks` | `Sites`, `Uses`, `ElementComparisons.Of`, `ElementComparisons.OfAnonymous` | FormattingCalls.Sites and Uses, Content/ElementComparisons and the type-based formatter and CLR callback providers |
| TI | `TypeInitializer` | `TriggeredBy`, `StaticCall`, `DeclaredOperator`, `PurityJudge.ChainedOf`, `ImplicitlyChained`, `ConstructorOf`, `ImplicitConstructorOf`, `DefaultsTypeParameter`, `AllocatesTypeParameter` | InitializationCalls.TriggeredBy and StaticCall, ConstructionCalls for explicit, implicit, constrained and chained construction |
| LF | `LocalFunctionReads` | `Entered` | CallTarget.NamedLocal and existing function-value flow for activation |
| DX | `PurityJudge.Exits` | `InheritedDropReleases`, `Ending(clones)`, `Drops(recursive)`, `FieldDrops` | ReleaseCalls for inherited, awaited and nested releases, with the lifetime plan supplying exits |
| PI | `PurityInference.Roots` | `NoteAccessed`, `Note(slice)` | AccessorSlot, PatternCalls, IndexCalls.Potential, ConstructionCalls and the copy and release summaries |
| OS | `OriginSurvey` | `OriginSurvey` | AppliedOperator.Of and Dispatch for retention of operands |
| OG | `Origins` | – | ConstructionCalls.ConstructorOf and CopyCalls.Declared for provenance |
| CA | `CallArguments` | `Of`, `Callee`, `IsOperatorCall` | CallTarget.Supplied and AppliedOperator.Of for the supplied operand list |
| FS | `FrameScopes` | `Value` | AppliedOperator.Of and its operands for lent scopes |
| UV | `UnknownViewReferences` | `Reached` | CallTarget.OnCopy for possible receiver use |
| OR | `ObjectReach` | `Keeps` | IterationCalls.Open and IndexCalls.FromEnd for private reach |
| AR | `AccessorAnalyzer` | `CountedReads.Of` | CountedReads.Declared shared with AccessibilityAnalyzer for named members, including skipped reads |
| RF | `RefinementAnalyzer` | – | Bound counted index and slice parameter types for proving offsets |
| MW | `MemberWaits` | – | StepContent.Runs, FlowContent.TargetOf and MemberRun.EntryPoint, with lifetime and function edges |
| LC | `BodyLowering.Calls` | – | Closed MemberRun and Follow for construction, calls and deferred invocation |
| LP | `BodyLowering.Observations` | – | Pattern.Tests, list positions, SharedPaths and the run at each demanded projection |
| LO | `BodyLowering.Operators` | – | StepContent.Runs for operations and access, iteration steps and lifetime release actions |
| LM | `MemberTable` | – | Closed declarations and conformance bindings for the selected slot |
| LW | `WaitAnalysis` | – | MemberWaits through the staged wait facts for closed roots |

## Corrections

The [programs and fixture instructions](../facts/CALLS.md#standard-pipeline-probes)
use the standard pipeline.

The first number is the exit status. Success lists stdout lines with empty
stderr. A refusal lists diagnostic codes and line,column on stderr with
empty stdout. Same means identical status and bytes on both streams.

| ID | Project | Before | After |
|---|---|---|---|
| C10 | CallDiscardedProperty | 0, `True`, `getter`, `True` | Same |
| C10 | CallDiscardedPropertyPure | 1, `MIST0139` at 19,23 | 0, `True` |
| C11 | CallDiscardedIndex | 0, `True`, `length`, `True`, `length`, `index`, `True` | Same |
| C11 | CallDiscardedIndexPure | 1, `MIST0139` at 21,21 | 0, `True` |
| C12 | CallSwitchObservation | 0, `guard`, `getter`, `30` | Same |
| C13 | CallWaitingPatternControl | 1, `MIST0209` at 22,22 | Same |
| C13 | CallWaitingPattern | 0, `wait`, `7` | 1, `MIST0209` at 22,22 |
| C13 | CallWaitingExtension | 0, `wait`, `7` | 1, `MIST0209` at 24,22 |
| C13 | CallWaitingConstructorControl | 1, `MIST0277` at 28,31 | Same |
| C13 | CallWaitingConstructor | 0, `7` | 1, `MIST0277` at 28,31 |
| C14 | CallNestedProperty | 0, `True`, `0` | Same |
| C18 | CallTupleSetter | 1, `MIST0210` at 24,9 and `MIST0209` at 33,22 | Same |

* **C10** follows pattern matching 8–9 and purity 6. The property discard
  contributes no read. The literal in the control still runs the getter.
* **C11** uses the same demand rule. A fixed-length discard checks length
  only. A bare rest requires neither length nor an element. The final literal
  in the control requires both.
* **C12** follows switch expressions 8.5–6. The first guard precedes the
  first demanded read and the last arm reuses it. The old prototype finding
  predates this branch's emitter. Flow already filters property tests by
  demand and the list schedule now shares the length predicate. The observed
  order required no emitter edit.
* **C13** follows automatic waiting and flow-sensitive refinement. The open
  wait walks read the same local run producers as step content and share
  `MemberRun.EntryPoint` and `MemberWaits.Roots`. The ref receiver check
  now sees both indirect getters. Constructor entry now loses the captured
  Count proof under the same conditions as the direct wait.

## Preserved decisions

No sample needed an exception and no independent site selector was retained
for an output difference. [C1–C9 and C14–C18](../facts/CALLS.md#decisions-on-differences)
detail the boundaries. Access and accessibility still check declared names
on discard. A potential-effect set can include a count even where a closed
range avoids it. Handling treats automatic initialization as storage.
Ownership expands potential drops over conformers where flow has a
particular lifetime. Receiver checks retain the difference between a copied
value and storage. RW skips deferred work and abstract dispatch and uses
the task drop registry. OW includes async starts and both ordinary accessor
halves. Indirect targets still depend on function-value flow. The open view
does not assume a concrete generic closing. The tests and comparison cover
the inputs below and cannot establish equivalence for all possible programs.

## Tests

Entries are methods / cases, counted from the effective class tier, Facts,
Theories and InlineData rows in changed files.

| File | Tier | Before | After | Removed | Added |
|---|---:|---:|---:|---:|---:|
| ReadonlyLocalImplicitCallTests | 1 | 13 / 50 | 11 / 44 | 2 / 6 | 0 / 0 |
| MemberWaitsTests | 2 | 16 / 30 | 18 / 35 | 0 / 0 | 2 / 5 |
| RefStructMembersTests | 2 | 10 / 55 | 10 / 55 | 0 / 0 | 0 / 0 |
| Tier 2 total | 2 | 26 / 85 | 28 / 90 | 0 / 0 | 2 / 5 |

The two edited `StructuredContextFragments` helpers (Members and Slices)
declare no tests. Their unchanged Tier 2 client `StructuredContextRefusalTests`
has 15 methods and 129 cases. No other tiers or unclassified tests occur in
the edited files.

The removed readonly-local cases only checked the shared discard selector.
`FlowContentTests.RepeatedObservationStartsWithTheFirstDemandAfterTheGuard`
and `CountPrecedesDemandedIndicesAndSliceAndBareRestNeedsNothing` exercise
the producer. The five new hand-built Tier 2 cases check receiver refusal
for a waiting extension and pattern, admission for discard, and capture
with and without an async start in construction. No new test compiles a
program. Six boxing cases and three context cases initially failed because
their fixtures discarded the projected value. They now test the value
and retain the original diagnostic assertions.

## State

No added field is assigned outside its constructor. The new readonly
records `AccessorSlot`, `IndexCalls`, `CallTarget`, `IterationCalls` and
`AppliedOperator` hold input values. The open wait view belongs to one
walk. There is no new shared mutable state or mutation of static objects.
A source scan found no thread-static, thread-local or async-local fields
under Mist. The AsyncLocal name in TreeBuilder.Contexts describes emitted
program storage. The metadata scan of Mist.Core found 974 static fields
on non-generated types in ProgramAnalysis, ProgramModel and Backends.
All were literal or init-only. The scan checks field writability, while
the source review covers writes through references.

## Verification

.NET SDK 10.0.113 ran at background priority under `taskpolicy -a` on
macOS. The SDK pin was temporary. Tests and comparisons used
`DOTNET_USE_POLLING_FILE_WATCHER=1`.

* `dotnet build Mist.slnx` succeeded with zero errors and zero warnings.
* `dotnet format Mist.slnx --verify-no-changes` exited 0 without diagnostics.
* `tools/test-ledger/run.sh Mist.slnx` ran the full `dotnet test Mist.slnx`.
  All 29,341 tests passed in 165 seconds. The ledger at
  `TestResults/ledger/20261227-224129-3-fAoVXi` records 28,027 Mist, 333 CLI,
  935 Storm generator and 46 Storm consumer tests, with an empty failure file.
  The TRX files confirm all 134 cases in the changed test classes, all 129
  context refusal cases, the two shared pattern tests and
  `Testing_RunsUnderTheTestCommand` passed.

All 365 tracked manifests used the same working paths and the built CLI
with `--quiet`. The three libraries (`Testing`, `CSharpReferences/Lib` and
`EfCoreMigrations/App.Data`) and `GrowingUse` used `build`. The latter
refuses unbounded specialization with `MIST0736`. The other 361 used `run`.
The bridge apps ran before the standalone libraries with fresh build
directories and `MistCommand` set for the nested compiler. The comparison
checked exit status, stdout and stderr byte for byte.

| Manifest root | Count | Identical | Exit 0 before | Exit 0 after |
|---|---:|---:|---:|---:|
| samples | 125 | 125 | 121 | 121 |
| spikes/backend/staged/programs | 201 | 201 | 188 | 188 |
| spikes/backend/staged/facts/programs | 39 | 34 | 21 | 20 |
| Total | 365 | 360 | 330 | 329 |

Only the five named probes changed. `ClrRefReadonly`, `Tuples`, `TypeAliases`
and `TypeUnions` still report missing entry points (`MIST0108`).
`AllFeaturesV2` exited 0 with empty stderr at both revisions. Both stdout
files matched all 112,314 bytes of the unchanged baseline. The Storm
submodule and emitter are unchanged.
