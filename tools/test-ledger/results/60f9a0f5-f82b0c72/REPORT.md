# Test-host allocation and GC attribution on fixed owners

MIST-3043, mode `owner-allocation-gc-attribution-v1`, native scope item `opportunity-initializer-churn-allocations-tests` (`3d4911e3-2801-4364-b525-2adda168c6e0`). Run `f82b0c72-2351-444b-a68b-8550896570da`, implementation Session `18ed1aab-125e-4bfb-80ab-24db21480073`, 2026-12-22. Evidence only: every probe is reverted, no Source, Test, tooling or configuration change is retained, and no speed claim is made. This report holds measurements, not a work queue. Independent review and delivery are later stages.

Every number below is computed by `analyze.py` from the committed inputs and rendered in `TABLES.md`; table numbers refer to that file.

## Result

1. **Constructor and initializer churn does not explain the main host's allocation.** In the Mist.Tests host, the outermost owner-thread bytes of every constructor body and every field or property initializer in the test project total 2,361,799,256 bytes, **1.92%** of the host's 122,867,137,552 allocated bytes (attempt owner-1; owner-2 gives 1.93%). Five once-per-class fixture sites account for 2,057,855,096 of those bytes. Without them the per-case and per-helper churn is 303,944,160 bytes, **0.25%**. Static initializers are 2,011,256 bytes.
2. **Test bodies own the allocation.** Synchronous test and property bodies allocate 111,444,134,016 bytes on their own threads, **90.70%** of the host total. The union of bodies and setup sites is 92.52%, leaving a **7.48%** remainder (9,191,150,016 bytes) that no bracket covers.
3. **GC pause is material to elapsed time.** With only the end-of-process recorder, the Mist.Tests host allocated a median 122,683,392,640 bytes, ran 14,751 / 3,282 / 17 collections of generation 0 / 1 / 2, and spent a median **40.892 s** in GC pause during a 65.764 s process lifetime (**62.2%**), 59.5% of the wrapper-timed run. The pause share is 69–70% of wall time while 13 or more tests are running and 12% while none are.
4. **The recorder has no measurable overhead.** Five interleaved pairs give a median wrapper time of 69.180 s without it and 68.732 s with it (−0.448 s, −0.65%), inside the plain samples' own 15.062 s range.

Three new evidenced mechanisms are returned under "New opportunities".

## Identity

| Item | Value |
|---|---|
| Source and `origin/main` at measurement | `60f9a0f51898abc440430ec049799ab9996a195e` (worktree clean at start) |
| Storm gitlink | `b71f605438263e820b6271123f1eb703af458563`, initialised here, then `dotnet restore Mist.slnx` |
| Runner | macOS 27.0.1 (26A434), Apple M5 Pro, arm64, 18 logical CPUs, 64 GiB |
| Toolchain | SDK 10.0.113, MSBuild 18.0.36, runtime 10.0.13, Python 3.12.15; `/Users/lynxstar/.dotnet/dotnet`; no `global.json` |
| Test libraries | xUnit 2.9.3, xunit.runner.visualstudio 3.1.4, FsCheck.Xunit 3.1.0, Microsoft.NET.Test.Sdk 17.14.1 |
| Wrapper environment | `DOTNET_USE_POLLING_FILE_WATCHER=1`, `MSBUILDDISABLENODEREUSE=1` (the ledger's macOS default), `LEDGER_NO_BUILD=1` |
| Recorder | `recorder/StartupHook.cs`, built DLL SHA-256 `d774dd420b74c70b2831988c30cf150c6fedad5c191e97381e5e7168e58862b7` |
| Owner probe | `owner-probe/Program.cs` and `OwnerTemplate.cs`; exact patch in `owner-patch.json.gz` |
| Accepted inputs reused | `tools/test-ledger/results/2f66b1d1-cea02fd4/` (profile, source `2f66b1d1`) and `tools/test-ledger/results/9c9f8dee-f3717105/` (inventory), read by path; the profile was not repeated |

`environment.json` holds the full manifest, including each test host's `runtimeconfig.json`. Shared compiler-server, OS and NuGet caches were left as found; a fresh test host is not a cold OS cache.

## Protocol as executed

Each attempt ran `capture.py`: one untimed `dotnet build Mist.slnx` (zero warnings every time), then `tools/test-ledger/run.sh Mist.slnx` with `LEDGER_NO_BUILD=1`, timed with `time.perf_counter` around the whole ledger subprocess with inherited stdout and stderr. Variants:

- `plain`: no instrumentation.
- `end`: `DOTNET_STARTUP_HOOKS` loads the recorder, which reads the runtime's counters once at `ProcessExit`. No Source or Test byte changes. Every .NET process the suite starts inherits it, so each test host is observed.
- `timeline`: the same recorder plus a 250 ms sample of the same counters and a listener for the runtime's tiered-compilation events.
- `owner`: the temporary owner-thread patch applied, with the recorder in `end` mode.

Order: one warm-up per variant, then plain-1, end-1, timeline-1, end-2, plain-2, timeline-2, plain-3, end-3, timeline-3. Because plain-3 was 12 s slower than its neighbours, two further interleaved pairs were added before any analysis of the control: plain-4, end-4, end-5, plain-5. Then owner-1, owner-2 and the two fixed-input runs. All twenty attempts are retained (table 1). All twenty passed with no skipped or not-executed row, so there is no flake sighting to record.

Population at `60f9a0f5`: **26,777 executions over 26,741 definitions** (Mist.Tests 25,465 / 25,446; Storm.SourceGenerator.Tests 935 / 918; Mist.CLI.Tests 331 / 331; Storm.ConsumerIntegration.Tests 46 / 46). All 18 full-suite attempts have the identical population multiset (table 22).

Disclosures:

- An extractor dry-run (a few seconds on one core) overlapped `timeline-warmup`, a discarded warm-up. No recorded sample overlapped any other work of this Session.
- `capture.py` gained `--target` and `--filter` after the timed series, for the fixed-input runs. The timed series used SHA-256 `5481fd6bcf1cc8f34a4c4ea46bdedf4e87272c861c1947e1f9469e86c58230cd`; the default path is unchanged.
- The only other .NET process seen before any attempt was the SDK's shared `VBCSCompiler` server at 0.0% CPU, which the preparation builds themselves use. One-minute load average before attempts ranged 1.9–11.0, driven by the back-to-back series.
- One of the 59 hooked processes per full-suite attempt left a start marker but no exit record (none in `timeline-warmup`, where 59 finished). The marker is empty, so its identity is unknown. All five test hosts and all five `vstest.console` processes have complete records in every attempt.

## Question 1: low-overhead process totals

### Recorder overhead control

Tables 2, 3 and 3b. Plain: 66.181, 67.343, 69.180, 69.506, 81.243 s (median 69.180). End: 67.634, 68.204, 68.732, 68.898, 70.487 s (median 68.732). Paired end-minus-plain differences are −10.756, −1.872, −0.977, +1.389 and +2.717 s. The recorder's effect is not distinguishable from zero at this sample size; the pairs bound it at a few seconds either way and the medians differ by −0.448 s.

The −10.756 s pair is plain-3, whose excess is the scheduling tail described under "New opportunities" (12.48 s with the samples class running alone), not the recorder. Table 3b sets that tail aside descriptively: the four pairs without it give a median difference of +0.206 s. That view is not a correction and no sample is excluded.

### Main Mist.Tests host

Five valid `end` samples (table 4):

| Quantity | Min | Median | Max |
|---|---:|---:|---:|
| Allocated bytes | 122,576,411,112 | 122,683,392,640 | 122,911,877,392 |
| Generation 0 collections | 14,740 | 14,751 | 14,770 |
| Generation 1 collections | 3,272 | 3,282 | 3,394 |
| Generation 2 collections | 16 | 17 | 19 |
| GC pause s | 40.514 | 40.892 | 41.896 |
| Process lifetime s | 64.658 | 65.764 | 67.397 |
| Pause / process lifetime | 0.6167 | 0.6218 | 0.6361 |
| Process CPU s | 241.7 | 248.1 | 258.0 |
| Bytes per generation 0 collection | 8,314,971 | 8,320,129 | 8,323,161 |
| Pause ms per collection | 2.240 | 2.265 | 2.306 |

Across all twelve recorded full-suite attempts, including the timeline and patched ones, allocated bytes stay within 0.42% (122,502,894,232–123,008,925,760) and generation 0 collections within 0.49% (14,718–14,789); generation 1 ranges 3,095–4,592 and generation 2 ranges 16–24 (table 5). Across every .NET process of attempt end-1 the totals are 134,068,925,336 allocated bytes and 43.916 s of pause, so the main host holds 91.7% of the bytes and 92.3% of the pause. Process pauses in different processes overlap in time and are not a wall-clock sum.

### Comparison with the accepted instrumented figures

Table 6. The accepted capture (`probe-active-v3`, source `2f66b1d1`, broad instrumentation, 11.21% above its uninstrumented median) recorded 267,919,474,656 bytes, 31,304 / 7,768 / 52 collections and 77.865377 s of pause for the main host. The current recorder-only medians are 0.458, 0.471 / 0.423 / 0.327 and 0.525 of those. Two things changed at once, the source (the suite now runs 26,777 executions in about 69 s where 20,982 took about 112 s) and the instrumentation, so the ratio cannot be split between them. What carries over unchanged is the shape: about 8.3–8.6 MB allocated per generation 0 collection, about 2.0–2.3 ms of pause per collection, and pause at 62–64% of the host's lifetime in both captures.

### Observed GC and JIT configuration

Table 8. All five test hosts (the four assemblies and the nested `Testing` host that `mist test` starts) report one identical configuration in every recorded attempt:

| Setting | Observed value | How it was observed | Where it comes from |
|---|---|---|---|
| Server GC | False | `GCSettings.IsServerGC`, `GC.GetConfigurationVariables()["ServerGC"]` | Runtime default: no `System.GC.Server` in any `runtimeconfig.json`, no `ServerGarbageCollection` project property, no `DOTNET_gcServer` or `COMPlus_gcServer` |
| Concurrent GC | True | `GetConfigurationVariables()["ConcurrentGC"]` | Runtime default: `System.GC.Concurrent` absent from AppContext, no project property, no environment variable |
| Heap count | 1 | `GetConfigurationVariables()["HeapCount"]` | Follows from workstation GC |
| `GCGen0MaxBudget` | 8,388,608 | `GetConfigurationVariables()` | Value the runtime reports; no setting for it exists in the environment, runtimeconfig or projects. The measured 8.32 MB per generation 0 collection agrees with it |
| `GCDynamicAdaptationMode` | 1 | `GetConfigurationVariables()` | Runtime-reported; not set anywhere |
| Latency mode | Interactive | `GCSettings.LatencyMode` | Runtime default for concurrent workstation GC |
| Processors | 18 | `Environment.ProcessorCount` | Host |
| Tiered compilation | Active | Runtime events 281–284 seen in every host that ran long enough: the main host logged 1,040–1,203 background tier-1 batches covering 51,199–57,252 methods | Runtime default: `System.Runtime.TieredCompilation`, `.QuickJit`, `.QuickJitForLoops` and `System.Runtime.TieredPGO` are all absent from AppContext; no `DOTNET_Tiered*`, `DOTNET_TC_*`, `DOTNET_ReadyToRun` or `COMPlus_` equivalent is set |
| xUnit | Defaults | No tracked `xunit.runner.json`, `.runsettings` or `CollectionBehavior` attribute | Two collections declare `DisableParallelization`; otherwise collections run in parallel |

The only runtimeconfig `configProperties` in the test hosts are `MSTest.EnableParentProcessQuery` and `System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization`. The runtime did not deliver its settings event (280) to a listener attached after start-up, so the individual quick-JIT and PGO flags are stated from their sources, not from a runtime read-back. The main host compiled 161,947–168,221 methods and `JitInfo.GetCompilationTime` reports 36.1–40.7 s summed over threads. That figure is thread-summed wall time, which includes time a compiling thread spent suspended for GC, so it is not CPU time and not comparable with elapsed time.

## Question 2: owner attribution

### Method

`owner-probe/Program.cs` rewrites the four test projects only. Each constructor body, each field and property initializer, and each `[Fact]`, `[Theory]` and `[Property]` body gets a bracket that reads `GC.GetAllocatedBytesForCurrentThread` on entry and exit and adds the difference to a per-thread `long[]` created before the entry reading. A bracket allocates nothing. Constructor and initializer brackets share one nesting depth per thread, and bytes are also summed for the outermost bracket only, so the category total never counts a nested site twice. Test bodies have their own depth; bytes of a setup site that ran inside a test body are tracked separately so the union can be formed without double counting. `async` bodies are counted but not bracketed, because an owner-thread reading is meaningless across an `await`.

15,367 sites were instrumented in 2,025 files and the patched solution built with zero warnings on the first attempt after one template fix (a nested type's accessibility). The full suite passed under the patch twice. This measures every invocation of the actual population in place, so nothing is multiplied; per-site count, total, minimum and maximum are retained for all 15,367 sites in `owner.json.gz`.

### Controls

Table 14. Each host runs 1,000 brackets of each control when the probe initialises. In every one of the ten host captures: the empty bracket reads **0** bytes, `new object()` reads 24, the nested pair reads 48 outer and 24 inner with only the outer counted as outermost, and an initializer returning `new byte[100]` reads 128, each with minimum equal to maximum. No bracket ever ended on a different thread from the one it started on (0 mismatches). The patched hosts allocated 122,867,137,552 and 122,502,894,232 bytes, inside the recorder-only range, so the patch did not shift the total it is compared with.

### Categories

Mist.Tests host, attempt owner-1 (table 12):

| Category | Sites observed | Invocations | Inclusive bytes | Outermost bytes | Share of host |
|---|---:|---:|---:|---:|---:|
| Constructor bodies | 516 | 33,940 | 2,165,753,256 | 2,049,733,912 | 1.668% |
| Instance initializers | 1,489 | 93,628 | 446,449,840 | 310,054,088 | 0.252% |
| Static initializers | 836 | 836 | 2,012,192 | 2,011,256 | 0.002% |
| **Constructors and initializers** | 2,841 | 128,404 | | **2,361,799,256** | **1.922%** |
| Test bodies (synchronous) | 11,231 | 25,278 | | 109,776,971,488 | 89.346% |
| Property bodies | 162 | 17,150 | | 1,667,162,528 | 1.357% |
| Union of bodies and setup | | | | 113,675,987,536 | 92.519% |
| **Remainder** | | | | **9,191,150,016** | **7.481%** |

129,945,736 of the setup bytes were allocated inside a test body and are counted once in the union.

Five sites hold 87% of the setup bytes and each runs once per class (table 15): `NativeDefaultInterfaceRuntimeFixture..ctor` 1,448,792,888 bytes in one call, `TypeInspectorProjectionFixture..ctor` 203,916,064, `AmbientTypeProviderV2InteropFixture..ctor` 159,575,544 over 14 calls, `StandardIntrinsicFixture..ctor` 123,708,760 and `StandardResultArithmeticFixture.instance-init:model` 121,861,840. These are class fixtures doing their one compile or model build, not churn.

The helper populations that the accepted inventory singled out for their counts are small in bytes (tables 16 and 17). Per invocation, steady-state minimum and observed maximum:

| Site | Invocations | Min bytes | Max bytes | Total inclusive bytes |
|---|---:|---:|---:|---:|
| `HandBuiltModel.instance-init:Model` | 17,295 | 3,112 | 3,408 | 53,822,704 |
| `HandBuiltModel.instance-init:primitives` | 17,295 | 80 | 80 | 1,383,600 |
| `SyntaxTreeMetricsPropertyTests.TestNode..ctor` | 5,405 | 0 | 0 | 0 |
| `HandBuiltRefinements.instance-init:Built` | 4,179 | 3,224 | 3,296 | 13,473,168 |
| `ProgramModelProbe..ctor` | 2,169 | 720 | 3,168 | 1,660,400 |
| `LifetimeFragments..ctor` | 1,845 | 26,968 | 26,968 | 49,755,960 |
| `HandBuiltSlots..ctor` | 1,796 | 6,920 | 6,968 | 12,428,368 |
| `BindingFragments..ctor` | 1,687 | 19,504 | 19,840 | 32,903,584 |
| `OwnedSlotFragments..ctor` | 1,444 | 18,088 | 18,536 | 26,285,784 |
| `AssignabilityTypes..ctor` | 181 | 95,944 | 96,016 | 17,373,208 |

Homogeneity: of the 501 constructor sites invoked at least twice, 441 have minimum equal to maximum; of 1,462 such initializer sites, 1,309 do. Where they differ the spread is a few hundred bytes on the first call or two, as the table shows, so a per-invocation figure is well defined for these populations. Property-trial record constructors (`TestNode`, `NameCursor`, `ExpectedField`, `ExpectedGroup`) read 0 bytes: their bodies only assign fields.

Other hosts (table 13): setup sites explain 0.26% of Storm.SourceGenerator.Tests, 0.04% of Mist.CLI.Tests and under 0.001% of Storm.ConsumerIntegration.Tests. Bodies explain 82.1% and 89.7% of the CLI and consumer hosts but only 26.8% of the generator host, whose 3,561,309,200-byte remainder (72.9%) is allocated outside any test body or setup site. That host lives about 7 s and is not on the critical path; the cause was not investigated.

### Fixed inputs and reproducibility

The two full-suite captures agree: all 2,841 setup sites appear in both, 2,840 with the same invocation count and 2,637 with byte-identical totals; the setup total differs by 603,136 bytes and the body total by 30,652,496 (0.03%).

For a fixed, directly owned input, eight named classes (730 executions, filter in `results.json.gz` under `owner_fixed_inputs`) were run twice under the same patch (table 19). All 52 setup sites they reach appear in both runs, 51 with the same count and 38 with byte-identical totals; the largest relative difference in any site total is 0.13%. The setup totals are 30,722,224 and 30,709,608 bytes and the body totals 113,570,752 and 113,572,160. Per-invocation minima match the full-suite capture exactly for every listed helper (for example 95,944 for `AssignabilityTypes..ctor`, 19,504 for `BindingFragments..ctor`, 3,112 for `HandBuiltModel.instance-init:Model`), which is the sense in which these populations are homogeneous.

### Property trial counts

FsCheck prints the trial count to each property's test output, which the extractor retains: 245 property executions ran **27,440 trials** (Mist.Tests 162 / 17,150; Storm.SourceGenerator.Tests 69 / 8,940; Mist.CLI.Tests 13 / 1,300; Storm.ConsumerIntegration.Tests 1 / 50), identical in every full-suite attempt (table 22). The property-body bracket counts agree with those trial counts for 244 of the 245; the exception, `StormRegexLiteralEmitterPropertyTests.Emitter_CompilesRegexIntoDfaTables`, shows 203 body invocations for 100 reported trials.

### Site map from the accepted inventory

Table 21; vanished and production-source sites are listed by label in `results.json.gz` under `site_map`.

| Accepted category | Accepted sites / invocations | Same file and line | Same file, line moved | Vanished | Production source | New at `60f9a0f5` |
|---|---:|---:|---:|---:|---:|---:|
| Explicit constructors | 408 / 31,206 | 362 | 33 | 7 | 6 | 131 |
| Field and property initializers | 2,084 / 86,459 | 1,944 | 118 | 22 | 0 | 398 |
| Implicit constructors | 1,260 / 15,947 | 1,252 (same file) | | 8 | 0 | 289 |

Matching is by file path, enclosing type chain and member name; no site moved to a different file. The six production constructors (`CompilerDriver`, `StandardPipeline`, `CSharpEmitterV2`, `AmbientTypeProviderV2`; 352 accepted invocations) were not re-instrumented, because this probe touches test projects only. The accepted 874 static and 85,585 instance initializer invocations are one category here (86,459). Implicit constructors have no body to bracket: their accepted timers measured an inserted empty body, and their initializers are measured as initializer sites. The 131 new constructor sites include expression-bodied constructors, which the accepted rewriter skipped.

### Limits of the attribution

- A bracket covers a constructor body or an initializer expression. The instance's own object header and fields are allocated by `new` before the body runs. For helpers created inside a test body those bytes are in the body bracket; for test-class instances created by xUnit they are in the remainder.
- Base-constructor and `this(...)` arguments are evaluated before the body, outside its bracket.
- Positional records and primary-constructor types have no constructor body, so only their initializers are sites.
- An initializer that captures a primary-constructor parameter costs one closure and delegate per call, allocated by the patch outside its own bracket but inside any enclosing one. With 93,628 initializer invocations this cannot exceed about 8 MB in total.
- The per-thread counter arrays (46 threads × 685,008 bytes in the main host, about 31.5 MB) are allocated outside every bracket and sit in the remainder.
- Work a test body hands to another thread, FsCheck's generation of arguments, theory-data enumeration, the 25 `async` body executions, xUnit and the TRX logger are all in the remainder. Nothing here splits it further.
- `Lazy<T>` and other on-first-use caches run where they are first touched, usually inside a test body, not in the static initializer that declares them.

## Question 3: is GC pause on the critical path?

**Yes, on this evidence GC pause is material; how much of it can be removed cannot be concluded here.**

- The Mist.Tests host is the critical path of the run: its TRX span is 63.2–67.5 s of a 66.2–70.5 s wrapper time in the runs without a scheduling tail, and the other three assemblies finish in under 10 s alongside it.
- A GC pause suspends every managed thread in the process. Unlike per-test work, it does not overlap with parallel progress inside the same host: while the host is paused no test in it advances. The 40.9 s median is therefore wall time of the host, not a sum over threads.
- The pause is spread through the parallel phase, not concentrated in a few events (tables 9–11). In `timeline-1` each tenth of the host's lifetime carries 30–75% pause; the median 250 ms sample is 65.9% pause and 119 of 158 samples exceed 50%. By concurrency, pause is 69.8% of wall time while 13 or more tests are running (43.3 s of wall), 62.3% at 5–12, 32.2% at 1–4 and 12.0% when none is running. `timeline-2` reproduces this: 68.8%, 61.5%, 27.0%, 12.0%.
- In the runs with a scheduling tail (`timeline-3`, `timeline-warmup`) the pause total is unchanged at 40.4–40.7 s while the span grows to 82–84 s, and the 20–24 s at 1–4 running tests carry only 6–8% pause. The pause belongs to the parallel phase.
- The mechanism is visible in the counts: 122.7 GB allocated against a generation 0 budget of about 8.3 MB yields 14,751 generation 0 collections, about 225 per second, each stopping up to 18 running tests for about 2.3 ms.

What cannot be concluded:

- **No saving is established.** The pause total is an upper bound on what a different GC configuration or lower allocation could return, not an estimate. Fewer, longer collections, more GC threads or a larger heap each trade pause for something else, and no configuration was trialled.
- `GC.GetTotalPauseDuration` includes the time taken to bring threads to a safe point. Concurrent background-collection work outside a pause is not counted and still competes for CPU.
- Pause in the other processes (3.4 s in total in end-1) overlaps the main host's and is not additive.
- These are Debug builds on one 18-core machine; pause share depends on core count and allocation rate.
- The timer behind the timeline delivered 158–300 samples where 253–337 were due, itself a sign of delayed thread-pool work, so sample walls are uneven. Shares are computed per sample from its actual wall time.

## New opportunities

Each is evidence for the coordinator to reconcile against the native catalogue, with source revision `60f9a0f51898abc440430ec049799ab9996a195e` and this bundle as provenance. None was implemented or trialled.

### 1. GC configuration of the Mist.Tests host

- **Mechanism.** Workstation concurrent GC with one heap and an 8,388,608-byte generation 0 budget, under 18 parallel test threads allocating about 1.9 GB per second.
- **Cost observed.** 40.5–41.9 s of stop-the-world pause per run, 61.7–63.6% of the host's lifetime, 69–70% of wall time in the parallel phase (tables 4, 10).
- **Hypothesis.** The pause is set by collection frequency, which the budget and GC flavour control, at least as much as by allocation volume.
- **Next falsifying probe.** Environment-only matched pairs on the unchanged tree, for example `DOTNET_gcServer=1`, or a larger `DOTNET_GCgen0size`, against the default, AB/BA/AB with one warm-up each and the same recorder, comparing wrapper time, pause and peak heap. A null or negative result is as informative as a gain.
- **Constraints and uncertainty.** An environment variable also reaches every child process the tests spawn; a retained change would be a test-project runtime setting and needs its own authority. Memory rises with server GC (the managed heap at exit is 0.59–0.91 GB now). The wall-clock collections and timeout-bearing tests must be watched. Estimated cost: one worker Session plus review.

### 2. Allocation concentrated in a few test files' bodies

- **Mechanism.** 90.7% of the main host's bytes are allocated on owner threads inside test bodies, and they are concentrated: the top 5 source files hold 28.9% of the host total, the top 10 hold 47.3%, the top 25 hold 70.9% and the top 50 hold 84.1%, of 1,814 files with bodies (table 20).
- **Cost observed.** `IntrinsicIndexDecisionTests` 8.25 GB over 20 body invocations (412.6 MB each), `NewtypeLiteralDecisionTests` 7.54 GB over 17 (443.7 MB), `SpanLengthDecisionTests` 7.45 GB over 34, `ClonableNewtypeConversionDecisionTests` 6.36 GB over 33, `RefinedReferenceContractDecisionTests` 5.95 GB over 12 (495.7 MB), `PackageResolutionStageTests` 5.62 GB over 11 (511.1 MB).
- **Hypothesis.** Each such body builds or analyses a full standard-library model. This probe did not look inside the bodies, so that is unverified; it may be the same mechanism as the existing fresh-standard-models item, now with per-file owner-thread bytes.
- **Next falsifying probe.** On those files only, count `ProgramModelBuilder.Build` and `StandardModelProbe.Build` per body with the same owner-thread bracket and split their bytes from the body's other work.
- **Constraints.** Assertions that need real standard declarations keep them; no shared mutable model. Through opportunity 1's mechanism every gigabyte not allocated also removes about 120 generation 0 collections, but that link is arithmetic from this run's averages, not a measured saving.

### 3. The serial samples class running alone at the end

- **Mechanism.** `Mist.Tests.Integration.SamplesCompileAndMatchBaselineTest` runs its four tests one after another for 32.0–42.1 s (the Tier 6 `AllFeaturesV2` test alone takes 15.1–18.0 s). When xUnit starts the class late, the rest of the suite finishes first and the class runs alone.
- **Cost observed.** In 4 of 18 full-suite attempts the class started 24.3–45.6 s into the run and then ran alone for 5.49, 12.48, 16.55 and 17.16 s. Median wrapper time is 83.115 s in those four against 68.815 s in the other fourteen, where it started 0.1–23.7 s in and never ran alone: **+14.3 s** (table 23). This, not noise, is the bimodality in tables 1 and 2.
- **Hypothesis.** The run's length is the later of the parallel phase's end (about 58–60 s) and the class's start plus its span; the start is whatever position xUnit gives the collection.
- **Next falsifying probe.** Test that formula against the 18 retained start offsets and spans, then against fresh runs; it needs no instrumentation, only the retained execution rows.
- **Constraints.** Exactly one Tier 6 test, one test per sample, sequential use of the class's driver and the CLI build ordering all stand. No scheduling change was tried and none is proposed here.

## Outcome for the native key

`opportunity-initializer-churn-allocations-tests`: the falsifying probe the inventory asked for has run, and the lead is **not supported**. Constructor and initializer churn is 1.92% of the main host's allocation, 0.25% once five once-per-class fixtures are set aside, with exact controls and two agreeing captures. The accepted 66.6 GB of global-delta bytes around constructors was concurrent work by other threads, as the inventory warned. No next question remains inside this category. The allocation and the GC pause are real and are carried by the three items above.

## Preservation and restoration

The recorder changes no file in the repository. The owner patch changed 2,025 files in `Test/` and in the Storm submodule's test project, plus four project files. `owner_restore.py` copied every backup back; afterwards `git status` is empty for the main tree and for the submodule, and after one rebuild all **970** built `.dll`, `.json`, `.exe` and copied `.mist` files under the solution's `bin/Debug` folders hash identically to the manifest taken before the patch (`environment.json`, `restoration`). No assertion, case, property iteration count or seed, threshold, timeout, diagnostic, scheduling, isolation, teardown or build-ordering change was retained. No configuration value was changed or trialled; `DOTNET_STARTUP_HOOKS` was set only for instrumented attempts.

## Evidence bundle

| File | Content |
|---|---|
| `REPORT.md`, `TABLES.md` | This report; all tables, generated |
| `attempts.json.gz` | All 20 ordered attempts: wrapper elapsed, exit, preparation build, allow-listed environment, load before and after, ledger path, raw file sizes and SHA-256, ledger summary and failures text |
| `executions.json.gz` | Execution schema 2: every execution row of every attempt for all four assemblies (definition, outcome, duration at 100 ns, start and end at the TRX's microsecond precision with time zone), assembly counters and times, property trial counts and any other test output |
| `recorder.json.gz` | Every recorder record of every process in every recorded attempt, and all timeline samples |
| `owner.json.gz`, `sites.json.gz` | Every owner-probe row for all four hosts in four attempts; the 16,908-site index that names them |
| `owner-patch.json.gz` | The exact temporary patch (`git diff -U0` of the main tree and the submodule) and the four generated helper files |
| `environment.json` | Allow-listed environment manifest, runtimeconfigs, restoration proof |
| `extraction-validation.json` | Per-TRX validation of the extraction against raw, with raw SHA-256 |
| `results.json.gz` | Everything `analyze.py` computes |
| `capture.py`, `extract.py`, `analyze.py`, `tables.py`, `readback.py`, `binary_manifest.py`, `owner_restore.py` | Wrapper, extractor, analysis, table renderer, Git readback, binary manifest, restore |
| `recorder/`, `owner-probe/` | Source of the startup hook and of the rewriter with its template |

All `.gz` files are deterministic gzip (level 9, mtime 0) of compact sorted JSON. Raw TRX, logs, recorder and owner files stay in ignored `TestResults/` and are not committed.

**Extraction and its limits.** `extract.py` validated all 74 TRX files: every retained field of every row, rebuilt from the written file, equals a fresh parse of the raw XML, and the assembly counters match the row outcomes. Two raw fields are deliberately not retained, to fit the budget. First, the per-run random execution GUID. Second, the XML row order: it is the logger's hash order over those GUIDs and has no relation to test identity or time (adjacent rows are in start, end, name or identifier order 49–50% of the time), so rows are stored in canonical order by definition and start time. Definitions are identified by assembly, class, method and display name; where several test IDs share one such tuple the count is kept, with a SHA-256 over the sorted test IDs of each file so a reviewer's own raw run can be checked for the same identity set. Successful test output other than FsCheck's trial line is kept verbatim (three rows in Mist.Tests). Command lines in recorder records are reduced to their first six arguments with the repository and home paths replaced.

## Reproduction

```bash
export PATH=/Users/lynxstar/.dotnet:$PATH DOTNET_USE_POLLING_FILE_WATCHER=1 MSBUILDDISABLENODEREUSE=1
B=tools/test-ledger/results/60f9a0f5-f82b0c72; S=TestResults/mist3043
git submodule update --init --recursive && dotnet restore Mist.slnx && dotnet build Mist.slnx

# recorder measurement and its control (repeat, interleaved)
dotnet build $B/recorder/GcRecorder.csproj -c Release -o $S/recorder
python3 $B/capture.py $S plain plain-1
python3 $B/capture.py $S end end-1
python3 $B/capture.py $S timeline timeline-1

# owner probe: apply, build, capture, restore, verify
python3 $B/binary_manifest.py $S/binaries-before.json
dotnet build $B/owner-probe/OwnerProbe.csproj -c Release -o $S/owner-tool && cp $B/owner-probe/OwnerTemplate.cs $S/owner-tool/
touch $S/skips.txt && dotnet $S/owner-tool/OwnerProbe.dll "$PWD" apply $S/owner-apply $S/skips.txt
git diff -U0 -- Test > $S/owner-main.patch; git -C Source/Storm.SourceGenerator diff -U0 > $S/owner-storm.patch
python3 $B/capture.py $S owner owner-1
python3 $B/capture.py $S owner fixed-1 --target Test/Mist.Tests --filter '<the filter recorded in results.json.gz>'
python3 $B/owner_restore.py $S/owner-apply && dotnet build Mist.slnx
python3 $B/binary_manifest.py $S/binaries-after.json

# extraction (validates against raw), analysis, tables, readback
python3 $B/extract.py $S && python3 $B/analyze.py --out $B/results.json.gz && python3 $B/tables.py > $B/TABLES.md
python3 $B/readback.py HEAD
```

`extract.py` expects `$S/capture-sha-timed-series.txt` (the wrapper's SHA-256 at the time of the timed runs) and both binary manifests. A reviewer's own capture goes to a different scratch directory and a scratch output directory given as `extract.py <scratch> <output-dir>`.

## Checks

- `dotnet build Mist.slnx` on the restored tree: 0 warnings, 0 errors (and before every attempt).
- `dotnet format Mist.slnx --verify-no-changes` on the restored tree: exit 0.
- `git diff --check`: clean. `git status` for `Source/`, `Test/` and the submodule: empty; 970 of 970 binary hashes equal the pre-patch manifest.
- Git readback, recomputation from `git show` and the byte inventory are in `readback-transcript.txt` and `BYTE-INVENTORY.md`, added after the bundle commit they verify.
