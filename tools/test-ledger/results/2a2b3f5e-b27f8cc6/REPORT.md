# Program model construction by input class and caller

MIST-3044, mode `input-class-owner-counts-v1`, native scope item `opportunity-model-binding-general-inputs` (`c174dae5-b0e1-42d7-bd3d-5152325f5c77`). Run `b27f8cc6-c63a-456a-b61e-3811189b93ff`, implementation Session `60aa7bf8-d42d-43fd-ab79-a29ffac3c842`, 2026-12-22. Evidence only: the probe is reverted, no Source, Test, tooling or configuration change is retained, and no speed claim is made. This report holds measurements, not a work queue. Independent review and delivery are later stages.

Every number below is computed by `analyze.py` from the committed inputs and rendered in `TABLES.md`; table numbers refer to that file.

## Result

1. **2,663 model builds per suite run, in two probed runs with identical partitions.** 2,657 run in the Mist.Tests host and 6 in child `mist` CLI processes. 2,390 are single-unit builds with no stdlib, 17 are two-unit builds with one referenced project, and 256 load the 38 Standard units. There are no zero-unit builds any more. The accepted population was 2,809.
2. **The general-input population is most of the builds and very little of the work.** The 2,407 builds without stdlib are 90.4% of builds and 3.08% of counted owner-thread bytes (1.24 GB). The 256 stdlib-loading builds are 9.6% of builds and 96.92% of bytes (39.04 GB).
3. **216 of the 256 stdlib-loading builds are the Standard helper's** and belong to the other native item. They are counted here and then left alone. Forty are not: 33 driver compiles and one `TypeInspector` fixture build in the host, and six driver compiles in child CLI processes.
4. **Body binding dominates every stdlib-loading build, and nearly all of it is the Standard library's own bodies.** A fixed input whose own unit is 223 characters binds bodies in 111,241,624 bytes; the same shape without stdlib units binds in 64,400. No stdlib-loading build in the suite binds in fewer than 111,219,584 bytes.
5. **Of the forty builds outside the helper, 29 are required by what their assertions read and 11 are undetermined.** None is shown to be replaceable, because nothing smaller was built.
6. **No elapsed claim.** The host carried a one-minute load average of 19 to 50 throughout. The limits section says what the counts do and do not imply for wall time.

Three evidenced mechanisms are returned under "New opportunities".

## Identity

| Item | Value |
|---|---|
| Source | `2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f`, which was `origin/main` when fetched at the start of the Session; worktree clean at start |
| `origin/main` later | The shared tracking ref had advanced to `119311f06dfe1fe34d4de1df20a290907895a544` by extraction time (two concurrent deliveries, 45 Source and Test files). Nothing here was measured on it |
| Storm gitlink | `b71f605438263e820b6271123f1eb703af458563`, initialised here; restore ran as part of the first build |
| Runner | macOS 27.0.1 (26A434), Apple M5 Pro, arm64, 18 logical CPUs, 64 GiB, shared with other sessions |
| Toolchain | SDK 10.0.113, MSBuild 18.0.36, runtime 10.0.13, Python 3.12.15; `/Users/lynxstar/.dotnet/dotnet`; no `global.json` |
| Test libraries | xUnit 2.9.3, xunit.runner.visualstudio 3.1.4, FsCheck.Xunit 3.1.0, Microsoft.NET.Test.Sdk 17.14.1 |
| GC and tiering | Runtime defaults: no runtimeconfig knob, project property, environment variable, `xunit.runner.json` or runsettings sets them (`environment.json`) |
| Wrapper environment | `DOTNET_USE_POLLING_FILE_WATCHER=1`, `MSBUILDDISABLENODEREUSE=1` (the ledger's macOS default), `LEDGER_NO_BUILD=1` |
| Probe | `probe.patch.gz`, SHA-256 of the decompressed patch `80bfa7b2d8ab62f9c9e7bffe92016d89333688b422ed8905dc261a4b9eb975d1`; probed `Mist.Core.dll` `7c88caa9d494…`, unprobed `8d29ac4bc98a…` |
| Accepted inputs reused by path | `tools/test-ledger/results/9c9f8dee-f3717105/REPORT.md` (the 2,809 partition), `44314c04-d5dead48/derived.json.gz` (MIST-2496 helper callers), `60f9a0f5-f82b0c72/` (MIST-3043 host allocation and its TRX extractor) |

Test files named `*Test.cs` or `*Tests.cs` under `Test`: 1,841.

## Where the builder is now

The brief says `Source/Mist/ProgramModel/ProgramModelBuilder.cs` no longer exists. It did not exist at the accepted source either: at `2f66b1d1` the builder is already `Source/Mist/ProgramModel/Construction/ProgramModelBuilder.cs`, the same path as today. The accepted profile's row label `ProgramModelBuilder.cs.Build` is a file name, not a path. Nothing moved.

`ProgramModelBuilder.Build` has seven call sites. The accepted source had these seven and one more:

- Production: `Source/Mist/Driver/StandardPipeline.cs:103` (every driver compile) and `Source/Mist/Backends/CSharpTranspiler/TypeInspector.cs:132`.
- Test helpers: `Test/Mist.Tests/Helpers/ProgramModelProbe.cs:188` and `Helpers/StandardModelProbe.cs:69`.
- Test classes with their own private harness: `Integration/BodyBindingIntegrationTests.cs:379`, `Integration/UnknownStorageBanTests.cs:239`, `Semantics/TargetTypedNewTests.cs:318`.
- Gone: `Construction/AssemblyNameUniquenessTests.cs` called `Build` at `2f66b1d1` and now calls `RegisterAssemblies` and `ValidateUniqueAssemblyNames` directly.

## Protocol as executed

The probe adds one class and nine marks. `Build` becomes a wrapper that opens a record, calls the unchanged body and closes the record in a `finally`. A record holds the input class, the calling frames and, at each mark, `GC.GetAllocatedBytesForCurrentThread` and `Stopwatch.GetTimestamp`. The record object, its arrays and the stack capture exist before the first reading, so a mark allocates nothing. The probe is inert unless `MIST3044_DIR` is set, and child processes inherit that variable, so every process that builds a model writes its own file. `SCHEMA.md` describes the fields.

Each full-suite attempt ran `capture.py`: one untimed `dotnet build Mist.slnx` (zero warnings every time), then `LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Mist.slnx` under `time.perf_counter`, with inherited output. Order (table 1): smoke-1 (a filtered run of 167 tests to check the record format), probe-1, plain-1, plain-2, probe-2, then the fixed-input harness. All ten attempts are retained, including harness-1, whose build failed because an output-path property reached a referenced project; it wrote no observation and is excluded for that reason.

No attempt failed a test, so there is no flake sighting to record.

Disclosures:

- The host was busy the whole time: one-minute load averages of 18.9 to 26.9 before the full-suite attempts and 24.5 to 49.8 before the harness runs, with other sessions' `dotnet` and compiler-server processes at up to 451% CPU (table 1). Nothing of theirs was stopped.
- The per-site reading for question 3 ran as a read-only source audit while plain-2 and probe-2 were executing. It reads files only.
- Scripts were being written during plain-2 and probe-2. Counts and bytes do not depend on that; times are not a claim.

## Question 1: population by input class and caller

### Counts

Tables 3 to 5. Both probed attempts record 2,663 builds in seven processes, and the multiset of (class, shape, provider, helper, owner frame, process kind, source characters) is identical between them. Every record reached the last mark and no build ran inside another.

| Class | Builds | Share |
|---|---:|---:|
| No stdlib, 1 unit | 2,390 | 89.75% |
| No stdlib, 2 units (1 referenced project) | 17 | 0.64% |
| Stdlib, Standard helper | 216 | 8.11% |
| Stdlib, driver, stub or fixture provider | 28 | 1.05% |
| Stdlib, driver, real CLR provider | 11 | 0.41% |
| Stdlib only, `TypeInspector` | 1 | 0.04% |
| Zero-unit | 0 | 0.00% |

Table 5 is the full partition by unit count, stdlib units, referenced units, projects, provider type, production entry and process.

### Callers

Table 7 gives the helper nearest each build and table 10 gives all 163 owning classes. `ProgramModelProbe.Build` makes 2,363 builds (2,346 single-unit and all 17 two-unit). The three private harnesses make 44: `UnknownStorageBanTests` 19, `TargetTypedNewTests` 17, `BodyBindingIntegrationTests` 8. `StandardModelProbe.Build` makes 216. `CompilerDriver.Compile` makes 33 in the host and 6 in CLI children, and `TypeInspector.ProjectBesideStandard` makes 1.

The largest owners are `DeclarationShapeDecisionTests` (214), `RefinementDecisionTests` (172), `FlowDecisionTests` and `OverloadSelectionTests` (101 each).

### Reconciliation with the test population

Tables 2, 8 and 9. All four full-suite attempts ran **26,781 executions over 26,745 definitions**, all passed, with an identical (assembly, class, method, display name, outcome) multiset, probed or not.

Each build's owner is the outermost test-assembly frame on its stack:

- 2,653 builds are owned by a frame whose (class, method) is a TRX definition of the same run.
- 4 are owned by a class-fixture constructor: `StandardIntrinsicFixture`, `StandardResultArithmeticFixture`, `TypeInspectorProjectionFixture`, `NativeDefaultInterfaceRuntimeFixture`.
- 6 run in child CLI processes and carry the command line; `SITES.md` names the test that spawns each.
- None is unmatched.

1,066 of the 12,365 distinct (class, method) pairs own at least one build, and those pairs have 2,480 executions. For 967 pairs the build count equals the execution count; 93 have more (up to 4 per execution) and 6 have fewer, which are shared or conditional builds. The other 11,299 pairs build no model.

Limits: a theory's rows share one (class, method), so builds are attributed to the method and not to a row. A build made inside a `Lazy` is owned by whichever test triggered it first.

### Change from the accepted 2,809

Table 6. The net change is −146.

| Shape | Accepted | Now | Change | Explanation |
|---|---:|---:|---:|---|
| Stdlib, 39 units | 332 | 249 | −83 | Entirely the Standard helper: 299 then, 216 now (table 11). The 33 other 39-unit builds are 33 in both |
| No stdlib, 1 unit | 2,442 | 2,390 | −52 | Net of classes leaving and joining `ProgramModelProbe`; not attributable per caller, see below |
| No stdlib, 2 units | 24 | 17 | −7 | Same |
| Zero-unit, with and without stdlib flag | 4 | 0 | −4 | `AssemblyNameUniquenessTests` no longer calls `Build` |
| Stdlib, 218 units | 1 | 0 | −1 | The AllFeaturesV2 build, which is now 241 units |
| Stdlib, 241 units | 0 | 1 | +1 | Same build |
| Stdlib, 38, 40, 41 and 42 units | 6 | 6 | 0 | |

For the helper, table 11 compares calling types with the MIST-2496 capture. Sixteen calling types make 87 fewer calls. Fourteen dropped to zero, 83 calls between them (`ImplicitConversionEmissionTests` 21, `VoidPatternEmissionTests` 12, `GenericMethodGroupEmissionTests` 11, `UnionSpecializationTests` 10 and ten smaller ones); `ClrSpellingTests` went from 5 to 2 and `NewtypeLiteralDecisionTests` from 18 to 17. Two new callers add 4. Twenty-seven calling types are unchanged.

For the shell classes the accepted evidence holds input flags only, with no caller, so the −59 cannot be split per caller. Source shows the direction: six classes no longer derive from `ProgramModelProbe` (`AttributeEmissionTests`, `CloneCopyEmissionTests`, `DerivedCloneEmissionTests`, `EnumVariantIdentityTests`, `InheritedGenericEmissionTests`, `UnionSpecializationTests`) and six `RuntimeDependentValues` classes now do. 112 files derive from it at both revisions.

### Probe overhead control

Tables 15 and 16.

- **Bytes.** In all 18 probed processes, 1,000 empty brackets read 0 bytes in total and 1,000 brackets around `new byte[100]` read exactly 128 each. The probe adds nothing to the bytes it reports.
- **Counts.** Every process wrote a trailer at exit, and each trailer's record count equals the rows extracted.
- **Probe time.** The probe times its own entry and exit outside the phase readings: 4.240 and 4.032 thread-summed seconds per run for 2,657 host builds, 1.5 to 1.6 ms a build, of which 3.3 to 3.5 s is stack capture. That is spread over parallel test threads and includes any collection that landed inside it. It is 1.3% to 1.6% of the builds' own inclusive thread time.
- **Wrapper time.** Unprobed 96.433 and 105.419 s; probed 78.527 and 102.033 s. The ranges overlap and the probed runs are not slower. With this load the wrapper cannot resolve an effect of a few seconds, and no overhead percentage is claimed.
- **Behaviour.** The population multiset and all outcomes are identical with and without the probe.

## Overlap with the Standard helper

Table 11. 256 builds load stdlib units. 216 have `StandardModelProbe.Build` on the stack; each is 38 Standard units plus one probe unit with `StandardInteropAmbient`. They are excluded from the per-site map and from the opportunity sizing below, apart from being named where a mechanism plainly covers them too. Forty builds remain.

## Question 2: phase cost on fixed owned inputs

`harness/Harness.cs` owns seven inputs and builds each one 5 warm-up times and 30 measured times on its main thread, in three separate processes. It links four test-helper files unchanged so the providers are the ones the tests use. Tables 14 and 14b.

Whole build, median owner-thread bytes and median time across the three processes:

| Input | Units | Own source characters | Provider | Bytes per build | Median ms |
|---|---:|---:|---|---:|---:|
| `zero-unit` | 0 | 0 | none | 14,296 | 0.005–0.008 |
| `shell-small` | 1 | 267 | Standard shells | 203,064 | 0.162–0.251 |
| `shell-median` | 1 | 771 | Standard shells | 289,856 | 0.220–0.390 |
| `shell-large` | 1 | 1,854 | Standard shells | 549,848 | 0.518–1.046 |
| `shell-referenced` | 2 | 295 | Standard shells | 202,192 | 0.152–0.253 |
| `standard-stub` | 39 | 223 | `StubAmbientTypeSource` | 121,636,208 | 73.2–110.3 |
| `standard-clr` | 39 | 223 | real `AmbientTypeProviderV2` | 696,105,216–697,804,596 | 921–1,296 |

Bytes are exact. For the five inputs without stdlib every one of the 90 measured builds of an input allocates the same number of bytes in every phase. `standard-stub` varies by at most 47,920 bytes in 121.6 MB.

Phase split of the whole build, in bytes (harness-2):

| Input | Declaration | Ambient provider | Signature, import and base population | Body binding |
|---|---:|---:|---:|---:|
| `zero-unit` | 4,600 | 0 | 8,912 | 784 |
| `shell-small` | 9,640 | 102,112 | 26,912 | 64,400 |
| `shell-median` | 15,728 | 101,864 | 72,512 | 99,752 |
| `shell-large` | 21,584 | 101,336 | 115,432 | 311,496 |
| `shell-referenced` | 12,032 | 102,200 | 26,312 | 61,648 |
| `standard-stub` | 187,696 | 2,424 | 10,204,464 | 111,241,624 |
| `standard-clr` | 187,696 | 562,858,172 | 11,192,640 | 123,551,360 |

Readings:

- **Zero control.** A build of nothing allocates 14,296 bytes in about 6 microseconds. The probe's empty bracket reads 0 bytes and averages 42 to 50 ns.
- **Shell builds.** The Standard shell registration costs a flat 101 to 102 KB whatever the source, which is half of a small build. The rest scales with the source, and body binding is the largest source-dependent phase.
- **Stdlib builds.** 91.5% of a stub-provider build is body binding and 8.4% is signature population. Declaring 39 units costs 183 KB.
- **Real CLR provider.** `BuildAndRegister` adds 561 to 563 MB and 0.8 to 1.2 s to each build. Body binding is 12.3 MB larger than with the stub.

Times are indicative only. They come from one thread in an otherwise idle process on a loaded host, and the three processes differ by up to 2x from each other.

The suite's own builds agree with the fixed inputs (table 13): stub-provider driver builds have a median of 121,646,872 bytes against 121,636,208 for `standard-stub`, and the five host builds with the real provider have a median of 710,400,560 against 697,789,868 for `standard-clr`.

## Question 3: required coverage against input setup

`SITES.md` lists all forty builds outside the helper in 24 site rows, with the file and line of each call, the tier, the provider, whether the test program names Standard declarations, and what the assertions read. `analyze.py` joins every build to exactly one row (table 17: 40 builds, 0 unmatched, every count as the map expects).

One fact shapes every driver row: `CompilerDriver.Compile` loads the stdlib unconditionally (`CompilerDriver.cs:241`). A test whose subject is the driver cannot be handed a smaller input. A cheaper equivalent would have to enter at a different seam, which is a test change and outside this task.

| Judgement | Builds | Model-build bytes | Inclusive thread s in the suite |
|---|---:|---:|---:|
| Required | 29 | 11,183,246,712 | 66.273 |
| Undetermined | 11 | 1,338,209,984 | 10.841 |
| Demonstrably equivalent to a smaller input | 0 | | |

- **Required (29).** The assertions read something that exists only at or after Stage 4 through the entry point under test: runtime output of the compiled program (S09, S10, S11, S17b to S17f), C# acceptance (S02, S03, S06, S12), an MSBuild result (S13), a model-derived project-file fact (S04a), a stage list or diagnostic from Stages 4 to 6 (S05a, S07, S15, S17a), binding against real Standard declarations (S01, S02), or the Standard model itself (S16).
- **Undetermined (11).** The asserted fact is fixed before Stage 4 or by a function that takes no model, and the compile carries on through the model build anyway:
  - S05b, eight builds in `PackageResolutionStageTests`: Stage 1.5 events and `MIST0036` delivery. Resolution failures are held in a separate bag and do not stop Stage 4.
  - S08, one build in `StdlibParseCacheTests`: the parse cache's content after Stage 3.
  - S04b, one build in `LibraryOutputEmissionTests`: `MIST0116`, decided by the static `EntryPointSelection.Decide`.
  - S14, one build in `ReferencedManifestDependenciesTests`: a framework reference that travels through options to the project file. Its `Succeeded` assertion does span the whole pipeline.

These eleven are candidates, not findings of redundancy. Each test's declared tier is 4, and what a Tier 4 seam test is entitled to run is the owner's call.

## Question 4: plausible elapsed effect

### Share of counted model work

Table 12a (probe-1; probe-2 agrees to within 0.01 percentage points on bytes).

| Class | Builds | Allocated bytes | Share of bytes | Inclusive thread s | Share of time |
|---|---:|---:|---:|---:|---:|
| No stdlib, 1 unit | 2,390 | 1,232,005,952 | 3.06% | 18.275 | 6.66% |
| No stdlib, 2 units | 17 | 10,189,592 | 0.03% | 0.124 | 0.05% |
| Stdlib, Standard helper | 216 | 26,520,610,048 | 65.83% | 179.010 | 65.21% |
| Stdlib, driver, stub or fixture provider | 28 | 3,406,887,792 | 8.46% | 27.647 | 10.07% |
| Stdlib, driver, real CLR provider | 11 | 8,983,882,352 | 22.30% | 48.358 | 17.62% |
| Stdlib only, `TypeInspector` | 1 | 130,686,552 | 0.32% | 1.109 | 0.40% |
| **Total** | 2,663 | 40,284,262,288 | | 274.524 | |

By phase over all builds: body binding 29.74 GB (73.8%), ambient provider 7.19 GB (17.8%), signature population 3.24 GB (8.0%), declaration 0.12 GB (0.3%).

The inclusive seconds are each building thread's elapsed time inside `Build`. They include time the thread was suspended for collections triggered by any thread, they are summed over about 18 parallel threads, and they were read on a loaded host. They are not wall time and are not a saving.

### Against the host's total allocation

Table 19. The 2,657 host builds allocate 34.84 GB. MIST-3043 measured the Mist.Tests host at 122.68 GB (122.50 to 123.01 GB) at `60f9a0f5`. Against that reference, model builds are about 28% of the host's allocation, the Standard helper about 22%, and the 2,407 builds without stdlib about 1%. The reference is from an earlier revision (eight Source and Test files differ, 25,465 executions then and 25,469 now), so these shares are indicative.

### What that does and does not imply

- **The general-input population cannot yield a material saving.** Its 2,407 builds allocate 1.24 GB, about 1% of the host's allocation. In isolation one such build takes 0.15 to 1.05 ms, so the whole population is of the order of one CPU-second. These builds are also the tests' subject: each test asserts on the model it built.
- **In the suite a build takes far longer than the same build alone** (table 18). A single-unit build has a median of 4.4 ms in the suite against 0.16 to 1.05 ms alone. A stub-provider stdlib build takes 0.95 to 1.10 s against 73 to 110 ms. The bytes are the same in both settings. The difference is what the parallel suite adds: collections, contention for 18 cores, cold code and competing load. This probe cannot separate those. MIST-3043 measured GC pause at 62% of that host's lifetime, which is consistent with it.
- **So bytes are the better lead indicator than thread-seconds.** If a class's time in the suite is mostly waiting on collections, removing its allocation removes pressure for every thread, and removing its CPU work alone would not. That is a hypothesis. This task measured no before and after.
- **Limits.** Thread-summed inclusive time over parallel tests is not critical-path time. The Mist.Tests host finishes when its longest serial chain does, and no table here says which builds sit on that chain. GC pause is not linear in bytes allocated. Six of the forty outside-helper builds run in child processes whose allocation does not touch the test host's collector. No whole-suite elapsed number in this report supports a comparison.

## Preservation and restoration

- The probe was removed with `probe.py restore` (`git apply -R`), and the harness build output was deleted. `git status` is clean for `Source`, `Test`, `samples`, `Mist.slnx` and the Storm submodule, and `git diff` against the starting commit is empty there (`checks.json`).
- After restoration `dotnet build Mist.slnx` reported 0 warnings and 0 errors, and the rebuilt `Mist.Core.dll` has the same SHA-256 as in both unprobed attempts.
- `dotnet format Mist.slnx --verify-no-changes` exited 0 on the restored tree.
- No test, assertion, case, property iteration, seed, tier, fixture, scheduling collection or build-order reference was touched at any point. The probe changes one production file and adds one, both reverted. The harness links test helper files without editing them.
- Raw TRX, ledger text and probe files stay in ignored `TestResults/`; `attempts.json.gz` records each raw file's path, size and SHA-256.

## Extraction validation

`extraction-validation.json`: 41 validations, all valid.

- 17 TRX files (four per full-suite attempt and one for the smoke run): every retained field round-trips exactly from the committed table to a fresh parse of the raw file, and the total, passed and failed counters equal the row counts. The TRX packer is the delivered MIST-3043 extractor, imported unchanged.
- 18 probe files: every build row round-trips exactly, including its full frame list, the raw `B` line count equals the rows kept, and the trailer count equals the rows.
- Re-running the extractor over the same scratch gives byte-identical `attempts`, `executions` and `builds` files.

Not retained from TRX: the random execution GUID and the XML row order.

## New opportunities

Each is evidenced at source `2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f` by this run (`b27f8cc6`, task MIST-3044, bundle `tools/test-ledger/results/2a2b3f5e-b27f8cc6/`). None is implemented. The coordinator should compare each with the existing catalogue before adding it.

### 1. Standard library bodies are bound again in every stdlib-loading model build

- **Observation.** Tables 13, 14 and 20. Every one of the 256 stdlib-loading builds spends at least 111,219,584 bytes in body binding and at least 9,648,808 in member signatures. A fixed input whose own unit is 223 characters spends 111,241,624 bytes in body binding; the same shape without stdlib spends 64,400. The floor times 256 builds is 28.47 GB, 70.7% of all counted model-build bytes. Body binding in the host's own builds is 28.47 GB as well, about 23% of the reference host total (table 19).
- **Mechanism.** `MemberBinder.BindAll` runs over every source type, and Standard's 38 units are source types in any compilation that loads them. The cost is fixed per build and independent of what the test wrote.
- **Hypothesis.** A consumer that reads only its own unit's bodies, or only declarations, does not need Standard's bodies bound in its model. Binding them on demand, or once per process into something provably immutable, would remove most of the model-build allocation.
- **Population.** All 256 builds. 216 are the Standard helper's, which is the population of `opportunity-fresh-standard-models-test-inputs`; this is a different mechanism (a phase inside each build, not the number of builds) and it also covers the 40 driver and inspector builds and every production compile.
- **Constraints.** A production algorithm change in `ProgramModel` construction, which needs separate authority. Fresh mutable model state per build must be preserved; nothing may share a mutable model. Analyzers and the emitter read Standard bodies in real compiles.
- **Elapsed.** Unknown. Bytes are certain; how much of the suite's wait follows from them is the open question.
- **Next falsifying probe.** A temporary, reverted count per stdlib-loading build of which bound Standard members are later read by Stage 5 or emission, to learn whether "unread" is common. Or a temporary switch that skips body binding for Standard-assembly types, with the 256 builds' tests rerun to see which outcomes change, followed by same-runner uninstrumented pairs if the answer is "few". About two sessions.

### 2. Driver compiles whose asserted facts are fixed before Stage 4 still run the whole pipeline

- **Observation.** `SITES.md` rows S05b, S08, S04b and S14: eleven builds in four Tier 4 classes, 1.34 GB of model-build bytes and 10.8 inclusive thread-seconds in the suite. Each then also runs analysis, and the compiles that succeed run emission and an in-process C# compile, which this probe did not measure.
- **Mechanism.** Stage 1.5 failures are deliberately kept out of the entry gate (`CompilerDriver.cs:96`, `:122`), the driver has no stop-after-stage mode, and it always loads the stdlib.
- **Hypothesis.** Those assertions could be made at the resolution or parse seam without a model.
- **Constraints.** A test change in Tier 4 seam tests, and a judgement about what a seam test should cover. Not a harness-only change.
- **Elapsed.** Small: about 1% of the host's allocation and eleven builds of about one second each across parallel threads.
- **Next falsifying probe.** Read the existing stage timings (`RecordingProgressReporter`) for these ten tests to size Stages 4 to 6 including the C# compile, then show for one test that its assertions hold against a pipeline stopped after the asserted stage. About one session.

### 3. Real CLR projection inside the model build

- **Observation.** Tables 13 and 14. With the real provider, `BuildAndRegister` allocates 561 to 566 MB per build (1.18 GB for AllFeaturesV2) and takes 0.8 to 1.2 s alone, 2.4 s at the median in the suite. Eleven builds, 6.93 GB in that phase: five in the host, about 2.8 GB, and six in CLI children.
- **Judgement.** All eleven are required by their assertions (`SITES.md`). `TypeInspectorProjectionFixture` and `CompilerDriverExternalAssemblyTests` already project over a single assembly and pay 9 MB or less.
- **Status.** This quantifies a cost the catalogue probably already holds under metadata projection. It is returned for the coordinator to attach to that item, not as a claim of novelty.
- **Next question.** Whether the five host compiles' assertions depend on the full reference-pack projection or only on the few types their programs name. That is a provider-scope question in production code, outside this task.

## Native-key outcome, limits and next question

- **Outcome for `opportunity-model-binding-general-inputs`.** The bounded question is answered. The population is counted, partitioned and reconciled. The general inputs the item is named for (2,407 builds without stdlib) hold 3.08% of counted model bytes and about 1% of the host's allocation, and their builds are the subject of their tests. No gain is available there. Model-build work sits in the 256 stdlib-loading builds, 216 of which belong to another item.
- **Limits.** One revision, one runner under load. Bytes and counts are exact and repeat across two runs; every time is indicative. Host-share figures use a reference from another revision. Theory rows are not distinguished. The per-site map is a source read; nothing smaller was built, so nothing is called equivalent.
- **Next question for this key.** None that the general-input population itself motivates. The useful follow-on is opportunity 1 above, which is a distinct mechanism and should be its own item.

## Bundle

`BYTE-INVENTORY.md` lists every file and the cumulative unique-blob total against the 8,388,608-byte budget. `readback-transcript.txt` is the output of `readback.py`: every file listed by `git ls-files` and read back with `git show`, gzip members decompressed, and `results.json` and `TABLES.md` regenerated from the Git objects and compared with the committed copies.
