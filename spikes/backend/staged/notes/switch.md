# The staged emitter on the standard pipeline

The side branch `spike/staged-switch` fast-forwarded from `7b3ab8567` to
`4ef65a7ea` before the switch. The compiler and test changes are in
`9d7e5c3a9`. The book tabs are the only changes in `e9f0d79e0`.

`standard` is the default and only pipeline. After the existing combined
binding and analysis gate, `StandardPipeline.Emit` calls `StagedEmission.Emit`.
The driver no longer passes a CLR lookup delegate to emission. An empty
declaration map is enough to identify an empty library, including a snippet
whose generic declarations have no reached copies. The staged backend
itself is unchanged. No analysis rule changed.

## Measurements

Both runs used this Mac, .NET SDK 10.0.113, the pinned Storm submodule
`b71f60543`, `taskpolicy -a` and `DOTNET_USE_POLLING_FILE_WATCHER=1`.
Each build followed `dotnet clean Mist.slnx`. The test times are the
ledger's wall times for `dotnet test Mist.slnx --no-build` with TRX
logging and a ten-minute hang timeout. Each used the clean build just
measured. Single observations on a shared host include scheduling and
cache effects.

| Measure | Before | After |
| --- | ---: | ---: |
| Tracked files under `Source/Mist/Backends` | 839 | 219 |
| Physical lines including blanks and final unterminated lines | 146,316 | 27,050 |
| Thread-static fields under `Source/Mist` | 301 | 0 |
| Thread-local fields | 0 | 0 |
| Async-local fields | 0 | 0 |
| `dotnet build Mist.slnx` | 35.28 s | 31.73 s |
| Full solution tests | 134 s | 132 s |

### Executed tests by declared tier

| Tier | Classes before | Methods before | Cases before | Classes after | Methods after | Cases after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 954 | 5,293 | 13,659 | 738 | 4,083 | 11,189 |
| 2 | 1,270 | 8,963 | 20,528 | 821 | 5,173 | 13,346 |
| 3 | 126 | 509 | 1,093 | 99 | 418 | 909 |
| 4 | 62 | 186 | 355 | 50 | 163 | 275 |
| 5 | 6 | 8 | 8 | 6 | 8 | 8 |
| 6 | 1 | 1 | 1 | 1 | 1 | 1 |
| Unclassified | 335 | 2,418 | 4,304 | 304 | 2,164 | 3,627 |
| Unique total | 2,528 | 17,376 | 39,941 | 1,878 | 12,010 | 29,355 |

I joined class and method traits read with Roslyn to the four assemblies'
TRX results by fully qualified class and method. Each result counts once,
including each theory row. A class can occur in several tiers. The starting
tree had two methods declaring both 1 and 2 across class and method
(`DelegateInvocationEmissionTests` and `QualifiedBoundedReceiverTests`, seven
cases together). Both rows include them. Three other methods repeated
Tier 2, counted once in that row. All five were in the deletion inventory.

## Removal and state

Paths are relative to `Source/Mist`.

| Deleted | Files | Lines | Responsibility |
| --- | ---: | ---: | --- |
| `Backends/CSharpTranspiler/Emitter/` | 348 | 70,943 | Old entry point, writers and emission scopes |
| `Backends/CSharpTranspiler/Lowering/` | 266 | 47,078 | Lowering, state holders and `LocaleStartup.cs` |
| `Backends/CSharpTranspiler/Naming/` | 6 | 1,192 | `NameResolution`, `NameScope`, `NamespaceIndex`, `ScannedSource`, `SourceScanner`, `TypeReference` |
| `ProgramAnalysis/` | 8 | 849 | `EnumDemandGroups.cs`, `EnumMemberDemand.cs`, `EnumMemberInlining.cs`, `EnumMemberWaits.cs`, `EnumValueReads.cs`, `Flow/HeldAssignments.cs`, `TaskSources.cs`, `ThisReach.cs` |

I rechecked the trial list against remaining callers and removed unused
spelling, covariance and reverse-name operations from `ClrSpelling`. The
remaining map supplies CLR metadata names. `StagedLocale.Add` is the sole
Windows startup composition point. The WindowsLocale cross-build on macOS
produced `__Locale.g.cs` with a module initializer calling `PosixLocale.Apply()`.
This checks generation only.

Three runtime files have independent callers outside the TSV.
`PackedAccess.cs`, `PackedBits.cs` and `PackedReflection.cs` remain for
`PackedExchangeRuntimeTests`, `PackedBitsTests` and `PackedReflectionTests`,
respectively. Their embedded-resource entries are gone. The locale source
remains embedded. The diagnostic registry, frozen texts and catalog
retain issued numbers, including checks specific to retired representations.
The [diagnostic inventory](rules.md#diagnostic-inventory) explains their
reach. MIST0736 keeps its exact “staged pipeline” error text for stderr
compatibility. Its catalog entry no longer suggests switching pipelines.

The source scan and reflection over `Mist.Core.dll` distinguish compiler
fields from strings describing generated programs. The 301 thread-static
fields were 162 in Emitter and 139 in Lowering. `TreeBuilder.Contexts`
names the runtime type `AsyncLocal` for user code. As specified in the
[Storm exemption](caches.md), the nine thread-static fields in the
generated parser under ignored build output are outside the source counts.
They appear in both binaries. Storm is unchanged.

I removed the static weak tables from `NativeEnum` and `ClrNullability`.
The former computes the enum evidence per request and the latter reads
the same member, type and module attributes in order. `TypeProjector`'s
two writable attribute names are constants. Across ProgramAnalysis,
ProgramModel and Backends, the remaining writable static fields in the
binary are compiler-generated delegate caches. I also inspected readonly
references for mutable tables and later writes, since field flags alone
cannot prove that a referenced object stays unchanged.

## Test inventory

The [TSV](old-tests.tsv) lists 5,367 methods and 10,587 cases in 694
classes. I followed references through test helpers and joined them to
the initial TRX. For a class row I checked its method and case counts,
including where the class also contained independent tests. All 1,605
rows reconcile. The switch removes 5,366 methods and 10,586 cases.
After the six fixture renames, the surviving method set matches the final
TRX exactly. The only two changes in case counts per surviving method
are the selector rows below. The only listed method kept is Tier 1
`AsyncDropReleaseTests.TheDropOfADropsTaskResultIsAnEffectOfTheRelease`.
It checks the exact effect chain from `PurityJudge.Drops` for a task
whose result itself needs dropping. Only its fixture reset depended on
the old emitter. B05 covers cleanup order without asserting that purity
answer.

The following mixed fixtures keep their other decisions. Names are
relative to `Mist.Tests`. Arrows show renames to match the remaining tests.
The columns count methods. The other 650 classes had no surviving tests.

| Class | Removed | Kept |
| --- | ---: | ---: |
| `Backend.AbsorbedAbstractsTests` | 46 | 1 |
| `Backend.AddedOverloadTests` | 2 | 3 |
| `Backend.AsyncDropReleaseTests` | 10 | 1 |
| `Backend.ChainParameterLifetimeTests` | 7 | 3 |
| `Backend.ClosingRestatedDefaultTests` | 13 | 1 |
| `Backend.ClrNestedGenericProjectionTests` | 1 | 2 |
| `Backend.ClrSpellingTests` | 1 | 2 |
| `Backend.DefaultedStampabilityTests` | 1 | 1 |
| `Backend.DelegateConstructionLoweringTests` → `DelegateShapeTests` | 6 | 1 |
| `Backend.DropInsertionTests` → `LifetimePlanTests` | 15 | 3 |
| `Backend.IndexerMetadataNameTests` | 13 | 1 |
| `Backend.LentTaskEmissionTests` → `LentTaskLifetimeTests` | 9 | 2 |
| `Backend.LiteralCultureInvarianceTests` | 1 | 6 |
| `Backend.NativeEnumTests` | 8 | 6 |
| `Backend.PackElementReferenceEmissionTests` → `PackElementLocationTests` | 12 | 3 |
| `Backend.PassedTaskTests` | 5 | 3 |
| `Backend.QualifiedPatternMemberTests` | 2 | 1 |
| `Backend.ReplacedTaskEmissionTests` → `ReplacedTaskLifetimeTests` | 6 | 2 |
| `Backend.StackallocTests` | 1 | 4 |
| `Backend.TaskHandoverTests` | 3 | 5 |
| `Backend.TaskHolderEmissionTests` → `TaskHolderLifetimeTests` | 9 | 4 |
| `Backend.UnionNarrowingTests` | 6 | 2 |
| `ProgramAnalysis.DropStorageLifetimeTests` | 1 | 14 |
| `ProgramAnalysis.FreshReceiverTests` | 8 | 5 |
| `ProgramAnalysis.HeldOperandLifetimeTests` | 6 | 12 |
| `ProgramAnalysis.InheritedDropLifetimeTests` | 1 | 18 |
| `ProgramAnalysis.InitializerExitLifetimeTests` | 3 | 4 |
| `ProgramAnalysis.MixedSelectionLeafTests` | 2 | 3 |
| `ProgramAnalysis.OwnedReceiverTests` | 2 | 5 |
| `ProgramAnalysis.Ownership.ProjectedStorageTests` | 1 | 6 |
| `ProgramAnalysis.Packed.PackedNumberCastTests` | 1 | 2 |
| `ProgramAnalysis.PurityRoundFiveTests` | 4 | 46 |
| `ProgramAnalysis.PurityRoundFourTests` | 4 | 48 |
| `ProgramAnalysis.PurityRoundThreeTests` | 1 | 27 |
| `ProgramAnalysis.QueriedLambdaLifetimeTests` | 1 | 3 |
| `ProgramAnalysis.RefStructDefaultCallTests` | 3 | 8 |
| `ProgramAnalysis.RefStructMembersTests` | 4 | 10 |
| `ProgramAnalysis.SelectedReceiverTests` | 4 | 8 |
| `ProgramAnalysis.YieldedArmOwnerTests` | 6 | 3 |
| `ProgramAnalysis.YieldedSelectionLeafTests` | 13 | 4 |
| `RuntimeDependentValues.RunTimeClosingBoundaryTests` | 1 | 4 |
| `Semantics.ResultProjectionTests` | 2 | 17 |
| `Semantics.UnionTypeResolutionTests` | 1 | 11 |
| `Semantics.UnknownCovariantWideningTests` | 2 | 5 |

### Which checks survive

The executable-program tests stay, including the single Tier 6 orchestrator
and the Tier 5 test of the library test command. The seven listed Integration
fixtures (13 cases) drove hand-built inputs through old emission boundaries.
They did not compile whole Mist programs through the driver.

* [Shape](shape.md) and [metadata](metadata.md#all-47-checks) identify the
  decisions and probes for P01–P47. P29, P40 and P41 apply to reached
  copies. There is no assertion that unused generic CLR definitions exist.
* [Behavior](coverage.md) maps B01–B33 to tests of the responsible stages
  and to program probes. These check representative paths. They do not
  reproduce each combination of the old writer's inputs.
* The [audit](old-tests.md#rules-without-a-direct-owning-stage-test)
  locates R02, R03, R09, R12 and R20 in `EntryPointAnalyzerTests`,
  `DefaultabilityRefusalTests`, `RefStructMembersTests`,
  `InitializerBlockTests` and `WaitSafetyTests`. R14 and R22 have direct
  attribute and closing tests in [coverage](coverage.md).
  [Rules](rules.md) identifies the shared refusals R01, R05, R13, R18
  and the discovery limit R07. [Limits](limits.md) covers writable view
  storage, delegate arity (MIST0028) and packed size (MIST0733).
* The S rows in [the inventory](old-tests.tsv) name the implementation
  checks retired without replacements. These include emitted spelling,
  temporary layouts, helper conventions and internal failures. See the
  [diagnostic inventory](rules.md#diagnostic-inventory) for the individual
  refusals, including damaged model inputs and old representation limits.

These are the checks where it is especially important to distinguish
what survives from what has no direct stand-in. The tests depended on
deleted APIs. The [restriction review](rules.md#restrictions-left-out)
gives the decisions for the first five rows.

| Removed check | Scope of the missing assertion |
| --- | --- |
| R04 `StructFlattenerTests` | No language ban on an intrinsic base is specified. Field collisions still have their own check. |
| R08 `ReadonlyRefReturnDecisionTests`, `ReadonlyRefReturnRefusalTests` | The old signature check rejected a readonly receiver with a mutable ref result as ambiguous. That restriction is absent. |
| R11 `UnknownPlaceRelayTests.AWriteNothingReachesIsRefused` | A synthetic view lacks a writable relay. `ViewFieldLayoutTests` covers real storage. The artificial relay failure has no equivalent. |
| R15 `AsyncLentSlotDecisionTests.ASlotAndItsAnswerMustAgreeOnTheBorrowedLocation` | Matching generated lending-cell positions was specific to the old calling convention. Shared signature tests still check borrowed access. |
| R16 `DropDispatchTests.AnUnsharedDropIsReportedOnceAtTheSubclassWithItsDeclaredName` | A virtual Drop hierarchy needed a common return convention in the old implementation. |
| R17 `AsyncConstructionTests.SynchronousConstructionSitesReportAtTheUse`, `AsyncMemberMeetingTests.AnInstanceInitializerCannotAwaitAnOrdinaryPromotedMethod`, `CountedSliceEmissionTests.AListPatternCannotWaitForAPromotedSlice` | Wait safety checks the host and analysis records slice waits. The old factory and synchronous-only slice restrictions are absent. |
| R20 `StackSuspensionTests`, `StructReceiverDeclarationEmissionTests`, `AsyncLentParameterEmissionTests` | Live values and receivers across waits have direct coverage. The old matrix of lowering sites is gone. |
| S `IntrinsicSupplyTests.EveryIntrinsicStandardDeclaresIsSupplied`, `IntrinsicSupplyDecisionTests`, `MissingIntrinsicRefusalTests` | The old template table, its classification and its missing-entry refusal are gone. Remaining `ClrSpellingTests` check the type map. There is no exhaustive assertion for every intrinsic member in Standard. |

### Other test and fixture edits

* Tier 1 `CliPipelineArgumentTests` moves the two rows for `staged` and
  `Staged` from normalization to refusal. The frozen MIST0427 entry in
  `TextFreezeTable` lists the one accepted value.
* Tier 2 `StandardPipelinePolicyGateTests` and
  `StandardPipelineProgressTests` drop the unused CLR lookup stub.
  `CultureInvariantEmissionTests`, `ConstructedTypeNamingTests` and
  `IntrinsicCloneTests` have comment changes only.
* `SizedSequenceTypes` builds its types directly. I removed obsolete
  helpers from `LifetimeFragments.cs` and `PurityFragments` parts
  `RoundThree`, `RoundFour`, `RoundFour.Dispatch` and `RoundFive.Emission`.
* Deleted fixture files under `Test/Mist.Tests/Backend` are
  `CloneConversionDeclarations.cs`, `DispatchedUnionDeclarations.cs`,
  `ParenthesesMethodBodies.cs`, `UnionSpecializationDeclarations.cs`,
  `UnitHoistingFixture.cs` and `ValueRouteProbes.cs`. Under
  `Test/Mist.Tests/Helpers` they are `InPlaceUnionCopies.cs`,
  `RelocatedUnionCopy.cs` and `RestatedDefaultCopy.cs`. Only removed
  tests used those fixtures after the direct construction change.

## Verification

### Selector and program output

Before, both `--pipeline standard` and `--pipeline Staged` ran HelloMist
with exit 0, 459 bytes on stdout and empty stderr. An unknown name gave
MIST0427 and listed `standard, staged`. After, explicit standard gave the
same bytes. Both `Staged` and `nonsense` exited 1 with empty stdout and
MIST0427 followed by help. The first line for the retired spelling was

```text
error MIST0427: Unknown pipeline: 'Staged'. Valid pipelines: standard
```

I saved a CLI build on each side and enumerated all tracked `mist.toml`
files. The first CLI used `--pipeline staged` and the second used the
default. Nested invocations used the corresponding CLI on PATH. Each
pair used the same working directory and output paths, cleared between
runs. Of 403 projects, 368 used `run`, 34 used `build` (libraries,
GrowingUse and the WindowsLocale cross-build) and one used `test`.

| Root | Projects | Exit 0 | Exit 1 | Other exits |
| --- | ---: | ---: | ---: | --- |
| `samples` | 125 | 121 | 4 | — |
| `spikes/backend/staged/programs` | 201 | 188 | 11 | ChosenExit 7, ConstructorThatThrows 134 |
| `spikes/backend/staged/facts/programs` | 39 | 20 | 19 | — |
| `spikes/backend/staged/notes/old-tests` | 38 | 38 | 0 | — |

All exit statuses and stderr matched exactly. So did stdout for every run
and build, including unchanged diagnostics. ClrRefReadonly, Tuples,
TypeAliases and TypeUnions still report MIST0108 when run separately.
The sole raw stdout difference was timing from the external test runner
for the Testing library. Restore took 154 and 149 ms and test duration
was 18 and 14 ms respectively. Both runs passed all five cases.

AllFeaturesV2 exited 0 with empty stderr both times. Its 3,863 lines
(112,314 bytes) matched the unchanged baseline byte for byte, SHA-256
`2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`.

### Book and solution

`dotnet run --no-build --project tools/SnippetEmitter -- book/snippets`
compiled all snippets and reported 495 updated, 0 unchanged and 0 failed
in 251.594 seconds. The separate commit contains exactly the 495 generated
C# companions. No Mist source or hand-edited output is in that commit.

Both clean builds had zero warnings and zero errors. Both ledger runs
exited 0 with empty failure files.
`dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics.
The full ledger runs under `TestResults/ledger/` were

| Tree | Directory | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: |
| Before | `20261227-194747-1-5mN3BJ` | 39,941 | 0 | 0 |
| After | `20261227-200514-2-vD7Gps` | 29,355 | 0 | 0 |

### Names and historical references

The book tool already consumes source origins. The profile probe now
measures `StagedEmission`. The standalone sample script runs the one
pipeline once per project. Current design pointers, the testing guide,
the diagnostic catalog, CLI help and staged verification instructions
use the surviving paths and names. A source and test search found no
old namespace, entry point or retired pipeline selector. The staged
dependency check found only `using Mist.ProgramAnalysis.Content;` outside
Facts and no old backend imports or thread-static attributes.

The following references remain deliberately.

* `STAGES.md` names the forbidden imports in the dependency rule and
  search. The underlying rule stays intact.
* The delivered task lists for clr-slot-filling, flags-enums,
  local-functions, purity and target-platform, the ownership-v3 port
  inventories and maps, and the dated survey in the runtime-dependent-values
  design describe earlier trees. The purity design identifies historical
  helper spellings as design examples.
* `CHECK.md`, `NOTES.md`, `NOTES-SIDE.md`, the facts surveys and
  `notes/` here describe the two-emitter experiments, their commands,
  revision-specific source links and the deletion audit. The inventories
  must still identify what was measured.
* `tools/test-ledger/results/` contains past reports, profiles and
  probes tied to their recorded revisions. The active probe is separate.

### All instruction changes

Only root `AGENTS.md` changed, at lines 10 and 20. The first points to
the surviving folder. The second uses an existing example of the v2 name.

```diff
@@ -10 +10 @@ classes a human can read. It lives in `Source/Mist/ProgramModel/` (frontend),
-`Source/Mist/ProgramAnalysis/` (Stage 5) and `Source/Mist/Backends/CSharpTranspiler/Emitter/`
+`Source/Mist/ProgramAnalysis/` (Stage 5) and `Source/Mist/Backends/CSharpTranspiler/Staged/`
@@ -20 +20 @@ other value is the parser's unknown-pipeline error.
-"v2" names this pipeline wherever it appears: in type names (`CSharpEmitterV2`), in
+"v2" names this pipeline wherever it appears: in type names (`AmbientTypeProviderV2`), in
```

## Closing-path merge (MIST-4642)

Merged `4489d9d011ba0ff15d8e8b4fcc7d67b7aac25c0e` from
`origin/spike/staged-emitter` into `spike/staged-switch` at
`97ad9a1ed50f1adfdf41ad91e903de6d4efbbb94`. Git reported no conflicts.
Both retired backend directories and their tests stayed deleted. The
merge removes the current closing-path field from `CloseDeclarations`.
Each pending body carries its own path, which discovery receives as an
argument.

With .NET SDK 10.0.113, `dotnet build Mist.slnx` reported zero warnings
and zero errors. `dotnet format Mist.slnx --verify-no-changes` exited 0.
The full solution test run passed all 29,355 cases, including all seven
Tier 2 `ClosingPathTests` cases, with zero failures or skips. The run
used the verified build and is recorded in
`TestResults/ledger/20261227-201109-1-wwEoHp`.
`AllFeaturesV2` exited 0 with empty stderr. Its 3,863 lines
(112,314 bytes) matched the unchanged baseline byte for byte.
The test and sample runs used `DOTNET_USE_POLLING_FILE_WATCHER=1`.
