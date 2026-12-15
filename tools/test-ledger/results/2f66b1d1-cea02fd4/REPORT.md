# Full unfiltered developer-wait profile

MIST-2459; native origin `developer-wait-baseline` (`9ff8202f-5f91-4674-b74c-3da0c8cdc920`). Run `cea02fd4-2830-4159-97d6-43b3639d8b8d`, Session `22b94114-7695-46f9-8dc7-0747b8a7e2e5`, 2026-12-10. Profile only: no optimization, production change, tier migration, publication or independent-review claim. This is measurement evidence, not a work queue.

## Result and identities

Actual fetched `origin/main` and source baseline: `2f66b1d1e3f758cd45e3281fde05699789ef8840`; pinned Storm: `b71f605438263e820b6271123f1eb703af458563`. Initial checkout was clean. The execution checkpoint `6afb4b953` adds only the timer wrapper. Instrumented identities are that source plus the retained temporary patch, rewriter/template and binary/helper manifests. All Source/Test/submodule/ledger edits are restored. All 851 recorded DLL/runtime/config/stdlib input hashes match the original baseline after rebuilding. No candidate or speed improvement is claimed.

Runner: macOS 27.0.1 (26A434), Apple M5 Pro, arm64, 18 logical CPUs, 64 GiB RAM; SDK 10.0.113, MSBuild 18.0.36, runtime 10.0.13. `dotnet` resolves to `/Users/lynxstar/.dotnet/dotnet`; no global.json is present. Default Debug/net10.0/project properties, normal xUnit scheduling, all four assemblies and no tier filter. Project packages identify xUnit 2.9.3, adapter 3.1.4, FsCheck 3.1.0; actual loaded test-library identities are in process snapshots. GC is observed workstation/Interactive. GC/tiering environment overrides are unset; runtime defaults are retained.

## Preparation and ordered measurements

Pinned submodules were initialized, then `dotnet restore Mist.slnx` succeeded. The separate first-use build succeeded with zero warnings/errors (MSBuild 23.50 s). Before **every** recorded invocation, the wrapper ran the same successful untimed `dotnet build Mist.slnx`, with zero warnings. Measured commands are `tools/test-ledger/run.sh Mist.slnx`, or the same command with `LEDGER_NO_BUILD=1`. `DOTNET_USE_POLLING_FILE_WATCHER=1` and macOS ledger default `MSBUILDDISABLENODEREUSE=1` apply consistently. Whole-ledger elapsed uses Python `time.perf_counter`, inherited stdout/stderr and native background execution. No measured invocations overlap another suite/build; other active process names/load are retained in the allowlist. Shared compiler, OS and NuGet caches are not purged; a fresh testhost is not a cold OS cache.

| Attempt | Mode | Wrapper seconds | Disposition | Ledger |
|---|---|---:|---|---|
| bi-warmup | build-inclusive | 110.961491 | warmup | `TestResults/ledger/20261210-100435` |
| bi-1 | build-inclusive | 112.371583 | valid baseline | `TestResults/ledger/20261210-100818` |
| bi-2 | build-inclusive | 114.515884 | valid baseline | `TestResults/ledger/20261210-101012` |
| bi-3 | build-inclusive | 110.665628 | valid baseline | `TestResults/ledger/20261210-101208` |
| to-warmup | test-only | 113.436210 | warmup | `TestResults/ledger/20261210-101400` |
| to-1 | test-only | 113.393438 | valid baseline | `TestResults/ledger/20261210-101555` |
| to-2 | test-only | 112.918118 | valid baseline | `TestResults/ledger/20261210-101750` |
| to-3 | test-only | 111.796404 | valid baseline | `TestResults/ledger/20261210-101944` |
| probe-disabled | build-inclusive | 118.346311 | attribution/control; not a baseline sample | `TestResults/ledger/20261210-103012` |
| probe-active | build-inclusive | 118.556767 | probe logger throws when JSON reflection is disabled; five artificial CLI exit failures | `TestResults/ledger/20261210-103219` |
| probe-active-v2 | build-inclusive | 125.578110 | test outcomes pass; main-testhost probe output empty and compiler probe absent | `TestResults/ledger/20261210-103643` |
| probe-active-v3 | build-inclusive | 124.964019 | attribution/control; not a baseline sample | `TestResults/ledger/20261210-104400` |

Build-inclusive median **112.371583 s**, range **110.665628–114.515884 s** (spread 3.850256 s). Test-only median **112.918118 s**, range **111.796404–113.393438 s** (spread 1.597034 s). Each has its own discarded warmup and three valid samples. These are built/restored incremental loops, not clean-build or edit-to-test measurements. The median difference between strata is smaller than the observed variation and does not estimate build cost. Noise limits for this profile: differences within the respective observed spreads remain unresolved; larger differences still require contemporaneous matched controls before any speed claim. No retention gate for an optimization is exercised.

Baseline component build durations are the original MSBuild elapsed strings; test durations are the ledger's whole-second observations, not invented high-precision values. Instrumented controls additionally retain precise component subprocess start/finish/status observations. Wrapper elapsed includes ledger setup, process startup, TRX completion and final reporting.

## Population, failures and preservation

Every full invocation has 20,982 executions and 20,946 definitions: Mist.Tests 19,700/19,681; Storm.SourceGenerator.Tests 935/918; Mist.CLI.Tests 301/301; Storm.ConsumerIntegration.Tests 46/46 (executions/definitions). Repeated theory definitions retain their complete 36 extra execution multiplicities and mappings. No skips/not-executed rows occurred, no tiers or theory/property cases were filtered, and all four expected outer-suite TRX files are present. Population/outcome digest is `aaf51bd11fbdd6042e7cc5f4ebd2dcb4672f11c1ca2d57f0778ecebde7dfb98c` for all passing attempts. The failed probe has the same cases with five changed outcomes.

The original eight baselines, disabled control, replacement active capture and final active capture pass. The first active capture fails five CLI/sample tests because the temporary exit logger used reflection JSON serialization in reflection-disabled applications (exit 134); full messages/stacks/output and every case remain retained. Its missing main-testhost source observations are explicitly incomplete. The next logger passes tests but leaves an empty main-testhost probe file; its attribution is excluded. Bounded writes during execution fix that capture problem: every final cohort has contiguous parts, zero pending records, recorded-count equality, and completed-scope-count equality. No product flake is claimed: failures are attributable to instrumentation, under modified test/source files and a different environment.

Probe setup also retained its failed builds: brace-style C# array initializers, nested-field visibility, preprocessor trivia, partial-class duplicate constructors and CA1063 disposal-pattern restrictions. All report zero warnings. No analyzer suppression is added. The final rewriter excludes sensitive public disposal wrappers and times their inner disposal implementations; it avoids synthesizing partial-class constructors. Full source/site/exclusion records and the temporary patch explain these limits.

Preservation map: Source/Test/grammar/sample/baseline/configuration bytes are restored; binary inputs match; test definitions, parameter display identities, multiplicities and outcomes reconcile; assertions, thresholds, timeouts, property iteration settings, diagnostics/refusals, runtime/stdout baselines, fresh-state/disposal, per-class driver ownership, collection isolation, CLI build ordering and default scheduling are unchanged. No new tests or tier labels are introduced. Normal FsCheck random coverage remains enabled; successful runs expose no usable replay seeds. No matched-seed gain claim is made.

## Whole-population attribution

Final capture: 21,808,436 source observations, 21,682,472 completed scopes, 14,934 observed source sites, 13 distinct instrumented processes, 45 explicit `dotnet` spawn observations. Complete per-assembly/class/test spans come from every case row; complete source-site counters and all metric/spawn/process/GC observations are normalized without a top-N cutoff. Source event timelines remain ignored raw diagnostics. The durable source inputs are counts, inclusive ticks, clipped direct-child-union ticks, allocation-delta sums, metric values/owner elapsed, and every process snapshot; they reproduce the reported aggregate attribution. No individual source-call tree or per-call source-duration distribution is claimed.

| Instrumented entry | Count | Inclusive seconds of work/wait |
|---|---:|---:|
| `CompilerDriver.cs.Compile` | 51 | 444.970658 |
| `ProgramModelBuilder.cs.Build` | 2,809 | 440.931194 |
| `StandardPipeline.cs.Analyze` | 39 | 252.694693 |
| `ProgramAnalysisRunner.cs.Run` | 1,007 | 1038.213827 |
| `CSharpCompilationDriver.cs.Compile` | 35 | 62.258562 |
| `CSharpEmitterV2.cs.Transpile` | 43 | 41.657519 |
| `AmbientTypeProviderV2.cs.BuildAndRegister` | 78 | 32.480510 |
| `AmbientTypeProviderV2.cs.ProjectTypes` | 98 | 24.322297 |
| `MistLexer.cs.Lex` | 21,864 | 4.584782 |
| `MistParser.cs.Parse` | 20,575 | 96.593748 |
| `StdlibTestHelper.cs.ReadStdlib` | 1 | 2.127932 |
| `StdlibTestHelper.cs.LoadStdlib` | 299 | 15.189393 |
| `StandardModelProbe.cs.Build` | 299 | 370.331753 |
| `DotnetProcess.cs.Run` | 13 | 9.486016 |

These totals overlap and include descheduling/GC. For example the last uninstrumented Mist.Tests assembly spans 109.420336 s while its test durations sum to 1,578.186960 s; 18 simultaneous test intervals occupy 52.021519 s. Its test-interval union is 105.749920 s, leaving 3.670416 s outside recorded test intervals. The other assembly spans are 1.830223, 6.105906 and 7.764592 s. Assembly starts overlap. Source exclusive counters subtract direct-child interval unions only within an assembly; test/helper and compiler assemblies have separate scope trees, so their costs still overlap. Never add these rows into wall-clock savings.

Observed setup: 47,153 constructor invocations (including chains/property-generated instances), 874 static initializer executions and 85,585 instance initializer executions. These are invocations, not distinct object counts; implicit constructor body timers exclude preceding initializers/allocation. Fourteen interop-fixture base initializations cost 1.507201 s inclusively and their inner disposal runs 14 times (0.003294 s). Per-class fixture ownership is preserved. There are no user ICollectionFixture implementations in the inspected suite; collection scheduling/framework setup remains a residual rather than fabricated zero-cost framework work. All inner disposal/finalizer/initializer sites, including zeros via the site inventory, remain available.

Stdlib helper ReadStdlib executes once (2.127932 s), while LoadStdlib executes 299 times (15.189393 s including Lazy waits) and StandardModelProbe.Build executes 299 times (370.331753 s, overlapping compiler/model work). Model-input observations retain all 2,809 builds and their unit/stdlib flags. Driver cache observations are 40 hits/13 misses over 53 lookups, including injected unit-test controls; they are not 13 independently attributed production cache failures. Lex/parse input sizes/names and owner times distinguish population and stdlib activity without claiming a cold OS cache.

Latest distinct-process GC observations total 300,321,207,872 allocated bytes, collections [34,918; 8,574; 232], 84.036724 s of process GC pauses and 522.769906 CPU seconds. Main testhost accounts for 267,919,737,512 bytes and 77.865377 pause seconds. These are instrumented process-global observations, include logger allocations/IO and concurrent work, and omit native/unstaged child GC and early/late unobserved runtime work. Per-scope global allocation deltas overlap and are never added as allocations attributable to individual methods. Process pauses overlap each other and source spans; do not deduct or sum them as independent wall costs.

Overhead controls: disabled-recording capture 118.346311 s, failed/incomplete active captures 118.556767/125.578110 s, final bounded-write capture 124.964019 s. Final active is 12.592436 s (11.21%) above the build-inclusive baseline median. The disabled control uses the earlier exit-writer binary; the final logger differs and no matched statistical correction is inferred. Original baseline remains uninstrumented. Counters/timing rankings are observations under that declared overhead, not corrected source-only CPU estimates. Final source/binaries are restored and unchanged passing baseline evidence is reused; no source-unmodified extra full run is needed solely because a Session or tool version changed.

### Analyzer timing inputs (all names)

Every Record observation is retained. `First`, `Second` and `Probe` are synthetic duration controls from AnalysisTimingsTests, StandardStageDetailsTests and StandardPipelineProgressTests. Their 16 records/19.75 s are not measured analyzer runtime. The other 80,602 records over 39 real analyzer names sum to 994.814123 s of overlapping stopwatch work. Runner.Run is 1,038.213827 s, leaving 43.399704 s outside those real analyzer timings (inclusive scope/clone/gating/recording work, not isolated CPU).

| Analyzer | Records | Recorded seconds | Kind |
|---|---:|---:|---|
| AccessibilityAnalyzer | 2,124 | 2.9604308 | runtime stopwatch |
| AccessorAnalyzer | 2,124 | 0.3159963 | runtime stopwatch |
| AssignabilityAnalyzer | 2,124 | 6.9732849 | runtime stopwatch |
| AsyncResultAnalyzer | 2,124 | 5.5765622 | runtime stopwatch |
| CastAnalyzer | 2,124 | 0.1131482 | runtime stopwatch |
| ConformanceAnalyzer | 2,124 | 460.8811480 | runtime stopwatch |
| ConstraintAnalyzer | 2,124 | 0.9947979 | runtime stopwatch |
| ContextAnalyzer | 2,124 | 1.2211406 | runtime stopwatch |
| DeclarationPlacementAnalyzer | 2,124 | 0.8767641 | runtime stopwatch |
| DeclarationShapeAnalyzer | 2,124 | 6.6570473 | runtime stopwatch |
| DeclarationTierAnalyzer | 2,124 | 5.6438527 | runtime stopwatch |
| DefaultabilityAnalyzer | 2,124 | 0.4024636 | runtime stopwatch |
| DefiniteAssignmentAnalyzer | 2,124 | 13.4280773 | runtime stopwatch |
| DisciplineAnalyzer | 2,124 | 110.5063490 | runtime stopwatch |
| EntryPointAnalyzer | 1,007 | 11.8271522 | runtime stopwatch |
| EscapeAnalyzer | 2,124 | 4.1073889 | runtime stopwatch |
| ExchangeAnalyzer | 2,124 | 0.1367777 | runtime stopwatch |
| ExhaustivenessAnalyzer | 2,124 | 0.1241987 | runtime stopwatch |
| FailedExpressionAnalyzer | 2,124 | 2.2456858 | runtime stopwatch |
| First | 8 | 12.5000000 | synthetic control |
| InheritanceCycleAnalyzer | 1,007 | 0.0465166 | runtime stopwatch |
| InitializerAnalyzer | 2,124 | 0.0732895 | runtime stopwatch |
| NativeSlotAnalyzer | 2,124 | 0.3116622 | runtime stopwatch |
| OperatorAnalyzer | 2,124 | 3.3644768 | runtime stopwatch |
| OwnedCompositeAnalyzer | 2,124 | 28.6056412 | runtime stopwatch |
| OwnedFieldTypeAnalyzer | 2,124 | 0.0993728 | runtime stopwatch |
| OwnedTypeArgumentAnalyzer | 2,124 | 6.8047601 | runtime stopwatch |
| OwnershipCheckAnalyzer | 2,124 | 33.1902595 | runtime stopwatch |
| PatternAnalyzer | 2,124 | 0.3827632 | runtime stopwatch |
| PositionAnalyzer | 2,124 | 0.9152263 | runtime stopwatch |
| Probe | 1 | 1.0000000 | synthetic control |
| PurityAnalyzer | 2,124 | 110.3630762 | runtime stopwatch |
| QualifiedMemberAnalyzer | 2,124 | 0.3809724 | runtime stopwatch |
| ReadonlyAnalyzer | 2,124 | 137.1264578 | runtime stopwatch |
| RefStructPositionAnalyzer | 2,124 | 0.4004972 | runtime stopwatch |
| RefinementAnalyzer | 2,124 | 26.3538266 | runtime stopwatch |
| RegexAnalyzer | 2,124 | 1.2025785 | runtime stopwatch |
| ResultAnalyzer | 2,124 | 6.9420856 | runtime stopwatch |
| Second | 7 | 6.2500000 | synthetic control |
| StampabilityAnalyzer | 2,124 | 0.1629948 | runtime stopwatch |
| TupleDisciplineAnalyzer | 2,124 | 3.0142153 | runtime stopwatch |
| UnknownClosureAnalyzer | 2,124 | 0.0811841 | runtime stopwatch |

## Source-backed leads returned to the coordinator

All following observations originate in the native profile key above at source `2f66b1d1`, with provenance in this bundle's case/counter inputs. They are research leads, not authorized changes, dispatched obligations or an exhaustive inventory. Their elapsed-saving bounds are unresolved because overlap/GC dominate. Each needs the separately funded inventory to reconcile callers/residuals before implementation. Typical bounded research is roughly one worker Session plus independent review/delivery; algorithm/ownership leads may need 1–2 research Sessions and separate authority. Estimates are uncertain and not measured spending.

1. **Analyzer conformance work.** 2,124 records / 460.881148 s for ConformanceAnalyzer. Source: ProgramAnalysis runner and analyzer. Investigate repeated conformance/closing queries on the same finished model, preserving diagnostics, scopes and model immutability. Falsify with per-query counts and a lower-overhead owner-domain probe; totals are not 460 s of available savings. Production algorithm changes need separate authority.

2. **Readonly, discipline and purity work.** Respective inclusive observations: 137.126458, 110.506349 and 110.363076 s over 2,124 records each. These are distinct rule mechanisms, not one invented caching fix. Map body/flow/refinement traversals and clone scopes separately; retain refusal/independent-finding sensitivity. Lower-tier/owner inputs must establish any change.

3. **Other analyzer families and common runner work.** The complete table above exposes every measured rule, including ownership, refinements, definite assignment and declaration checks, plus 43.399704 s of runner residual. Inventory must explain each family's intended versus repeated work; count graphs/walks and isolate common setup before assigning savings. Historical MIST-1251 is not current cause evidence.

4. **Fresh standard-library models.** StandardModelProbe.Build's 299 calls and 370.331753 inclusive seconds show repeated model work after cached parsing. Source: Helpers/StandardModelProbe.cs, StdlibTestHelper.cs and ProgramModelBuilder.cs. Determine which assertions require real Standard declarations and which need smaller owned inputs; never share mutable models/providers or weaken cases/tier ownership to remove the cost. First falsifying probe: split model-input/owner-time observations by stdlib flags and actual callers.

5. **General model construction/binding.** ProgramModelBuilder.Build runs 2,809 times, mostly 2,442 single-unit non-stdlib inputs; 332 have 39 units/38 stdlib units. Declaration/signature/body construction and metadata overlaps need owner-domain attribution, distinct from the stdlib lead. Source algorithms and broad tier migrations require explicit separate authority.

6. **Metadata loading versus projection.** BuildAndRegister: 78 calls/32.480510 s; ProjectTypes: 98/24.322297 s (some direct tests); factory CreateOver: 14/0.474098 s. Existing interop fixtures already have class ownership. Distinguish intended projection coverage from duplicate SDK/provider construction, preserve nullable/generic/member/fresh-state tests, and validate immutability/disposal before any sharing proposal.

7. **Parser/lexer/helper work.** 20,575 parse and 21,864 lex observations span 96.593748/4.584782 inclusive seconds; root parser residual includes overlapping helper scopes and GC. Map token counts, stdlib cache and property helpers before changing parser/Storm memo policy (outside this authority). Cache hits/first-use parsing are observed, not a claim that the existing parse cache is absent.

8. **Constructor/field/property-trial churn and allocations.** The 47,153 constructor and 85,585 instance-initializer invocations exceed outer case counts; helper/property lifetimes and fresh models need attribution. Main-host 267.9 GB/77.9 s GC is substantial but not sufficient to blame a site's overlapping global-allocation delta. Next probe: owner-thread allocation/caller counts or supported allocation sampling on fixed owned inputs; preserve cold/concurrent/failure semantics.

9. **In-process C# backend and direct Roslyn seams.** Backend compile runs 35 times/62.258562 s, transpile 43/41.657519 s. Direct Roslyn work in Storm/emission-boundary tests lies in their helper/test spans rather than a universal BCL hook. Source audit and caller counts must distinguish syntax/reference setup, emit, deployment and required runtime coverage. No Roslyn/package implementation change is authorized here.

10. **Spawned builds and runtimes.** All 45 explicit launch observations retain arguments/PIDs/site; DotnetProcess.Run accounts for 13 calls/9.486016 inclusive seconds. SDK discovery, CLI invocations, C# project references, Testing and runtime DLLs are distinct purposes. Audit loops and BCL/MSBuild descendants before proposing batching; preserve CLI ordering, clean-root/reference behavior and runtime failure/stdout sensitivity. External child GC and grandchildren remain named blind spots.

11. **Incremental invocation/reporting overhead.** Build-inclusive and test-only medians cannot resolve build cost by subtraction. Component timings and wrapper-minus-assembly residual identify a built/restored loop, not edit/clean performance. A future changed-source claim needs its own matched edit/rebuild policy; do not change build-order or node-reuse semantics merely to improve a timer.

12. **Serial collections, waits and framework gaps.** Complete case spans preserve WallClockCollection and snippet-application serialization. Guard delays and async readiness/teardown may be required behavior. Separate intentional waits from fixture/framework gaps using case and setup counters; changing thresholds/timeouts/parallel scheduling is not a permitted optimization.

13. **Ledger nested-output attribution.** In the failed probe the ledger reports `Testing.dll started and never finished` even while nested stdout says its five tests passed. `failures.py` STARTED scans unscoped console lines; the normalized extractor correctly reconciles all four outer assemblies. This is current source/reproduction evidence for intake, not attribution to historical MIST-1652/1654 or a repair in this task. Falsify with a bounded parser fixture containing nested test output and explicit outer assembly identity.

14. **Timing-control attribution.** Synthetic First/Second/Probe durations add 19.75 s to an unclassified sum of Record calls. Their source and all values remain retained and excluded only from runtime-duration interpretation. Future instrumentation must distinguish supplied test controls from stopwatch measurements, not remove tests.

## Reproducibility, checks and limits

`SCHEMA.md` identifies exact commands/format. Every raw TRX/ledger input has local path, bytes and SHA-256; raw XML is ignored scratch, not durable archival access. Extraction validates every raw result attribute, all definition nodes, mappings, multiplicities, counters/outcomes and exact pack/gzip roundtrips. Counter extraction validates every site/counter field, retains every metric/spawn/GC snapshot and checks complete-record/scope/part counters. Recomputed normalized aggregates match the event-derived results. Independent review must repeat extractor validation against its own raw full-stratum run and a decisive attribution probe.

All case attempts, failures and exclusions are retained. Optional source event timelines and the 85.6 MB event-normalization scratch file are not Git inputs; normalized source counters and all metric/snapshot observations support aggregate claims. Missing source data in failed captures stays explicitly missing. Successful XML stdout/config/collector fields not retained by the projection are listed in SCHEMA.md; no dependent claim is made.

Validated source checks: restored `dotnet build Mist.slnx` succeeds, 0 warnings/0 errors (25.07 s MSBuild); `dotnet format Mist.slnx --verify-no-changes` exits 0 with empty output; Source/Test/submodule/run.sh diff is empty and all 851 original binary/runtime hashes match. Final `git diff --check`, Git readback recomputation and cumulative unique-blob accounting are required before handoff. No upload, push or PR occurs in this stage.

**Storage authority:** the frozen brief initially caps cumulative new evidence blobs at 8,388,608 bytes. Native request `mist_2459_evidence_budget` presented the complete 12,720,475-byte proposed bundle; the operator answered **“Approve 16 MiB (Recommended)”** on 2026-12-10. The revised cumulative limit is **16,777,216 bytes**, for this task's local evidence only. `budget-authority.json` records the exact decision. Upload/publication authority is unchanged. Final per-file and cumulative unique-blob accounting appears in `BYTE-INVENTORY.md` and the handoff.
