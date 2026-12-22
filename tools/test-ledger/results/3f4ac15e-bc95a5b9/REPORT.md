# MIST-3042: current-main developer wait and suite critical path

Evidence only. No Source, Test or tooling change is retained and nothing here is a speed claim.
Mode `current-main-elapsed-critical-path-v1`, run `bc95a5b9-a183-474a-ba86-c752ae95881a`, worker
Session `89f5caed-fcaf-42bc-a11e-7b321a3ab805`, captured 2026-12-22.

Every figure below is in `NUMBERS.md`, which is regenerated from `rows.json.gz` and
`source-audit.json` by `readback.py`. Seconds throughout. "Work" is summed TRX duration across
parallel tests; it is not wall time and no two overlapping figures are added into a saving.

## What was measured

| | |
|---|---|
| Source | `3f4ac15e7affd0e5d000b3c79a73ceaacf6ce91d`, equal to origin `refs/heads/main` at capture; tracked tree clean apart from this untracked bundle directory |
| Submodule | Storm `b71f605438263e820b6271123f1eb703af458563`, initialised at the pinned commit |
| Host | Apple M5 Pro, 18 logical CPUs (`hw.perflevel0` 6, `hw.perflevel1` 12), 64 GiB, macOS 27.2.1, AC power |
| Tools | .NET SDK 10.0.113, runtime 10.0.13, `~/.dotnet/dotnet` first on PATH, no `global.json`; Python 3.9.6 |
| Environment | `DOTNET_USE_POLLING_FILE_WATCHER=1`, `MSBUILDDISABLENODEREUSE=1` (set by the wrapper; the second is also the ledger default); no GC or tiering variable set; no GC or tiering property in any test `runtimeconfig.json` |
| Strata | build-inclusive `tools/test-ledger/run.sh Mist.slnx`; test-only `LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Mist.slnx`; default Debug, unfiltered |
| Preparation | the same untimed `dotnet build Mist.slnx` before every attempt, each exit 0 with 0 warnings |
| Timing | accepted `tools/test-ledger/profile_capture.py`, unchanged: `time.perf_counter` around the whole ledger subprocess, inherited stdout and stderr, native background execution |
| Order | bi-warmup, to-warmup, bi-1, to-1, bi-2, to-2, bi-3, to-3, strictly serial |
| Quiet gate | before each attempt, three consecutive `top` samples at ≥ 90 % idle and no dotnet-family process above 1 % CPU; all eight gates passed at 93.7–98.7 % idle |

Other sessions' idle MSBuild nodes and one compiler server were present throughout, recorded in
every attempt's process snapshot, and left alone. The 1-minute load average before attempts was
2.5–7.1 while instantaneous idle was above 93 %; the load figure lags the previous attempt.

All eight attempts are retained. None failed, was interrupted or was excluded; the two warm-ups
are discarded by design. One earlier launch of the series was stopped by this Session during
its first quiet gate, before any build or ledger process started, because the driver would have
redirected ledger output; it produced no attempt record. No fail-then-pass sighting occurred.

## A. `developer-wait-baseline`

### Result

| Stratum | Samples | Median | Range | Historical median at `2f66b1d1` | Difference |
|---|---|---|---|---|---|
| Build-inclusive | 81.623415, 68.869839, 70.812530 | **70.812530** | 68.869839–81.623415 (12.753576) | 112.371583 | −41.559054 (−36.98 %) |
| Test-only | 77.669640, 69.442310, 69.751451 | **69.751451** | 69.442310–77.669640 (8.227330) | 112.918118 | −43.166667 (−38.23 %) |

The difference is a cross-revision description: different source, population and day. It is not
a paired comparison and attributes nothing to any change. Warm-ups were 65.613275 and 65.733888.

Population, identical in all eight attempts (one population-and-outcome hash,
`1234dc00…aca0181`): **26,777 executions of 26,741 definitions in four assemblies, all Passed**,
no skip, no failure, no missing or unexpected assembly. Historical: 20,982 executions of 20,946
definitions.

| Assembly | Definitions | Executions | Passed |
|---|---|---|---|
| mist.tests.dll | 25,446 | 25,465 | 25,465 |
| storm.sourcegenerator.tests.dll | 918 | 935 | 935 |
| mist.cli.tests.dll | 331 | 331 | 331 |
| storm.consumerintegration.tests.dll | 46 | 46 | 46 |

Six definitions run more than once (theory rows sharing a display name), giving the 36 extra
executions: three in the generator tests (3, 6 and 11 executions) and three in Mist.Tests (7, 7
and 8). TRX counters equal the row counts for every assembly in every attempt.

### Limits

- Three samples per stratum. The spread is not measurement noise: section B traces the two slow
  samples to test ordering, which changes every run. Three samples do not pin the median of that
  distribution.
- A built and restored loop with a warm file cache. Nothing here describes an edit, clean or
  restore loop, and the two strata cannot be subtracted into a build cost.
- One host. Other sessions' idle processes were present.

### Next question

How is the wrapper elapsed distributed over many runs at one revision, given that ordering
changes each run? Two of eight attempts here took 77.7 s and 81.6 s against 65.6–70.8 s for
the other six.

## B. `opportunity-serial-waits-framework-gaps-suite`

### Source audit at `3f4ac15e`

- No `xunit.runner.json`, `.runsettings`, `Directory.Build.*` or assembly-level
  `CollectionBehavior` exists in any of the four projects, and no line matches a thread-limit,
  parallel-algorithm, orderer, GC or tiering setting. All four use xunit 2.9.3,
  xunit.runner.visualstudio 3.1.4 and Microsoft.NET.Test.Sdk 17.14.1 at their defaults: each
  class is its own collection, collections run in parallel, tests inside a class run one at a
  time, and the thread limit is the logical CPU count, 18.
- Two collections are declared, both in Mist.Tests and both `DisableParallelization = true`:
  `WallClockCollection` (`Test/Mist.Tests/Helpers/WallClockCollection.cs:8`, three classes) and
  `SnippetConsoleCollection` (`Test/Mist.Tests/Tools/SnippetApplicationTests.cs:6`, two classes).
  No class derives from any of the five. The other three assemblies declare none.
- The rows agree with that reading: no class ever has two of its own tests overlapping; Mist.Tests
  peaks at exactly 18 simultaneous tests and never exceeds it; both declared collections run
  after every parallel class has finished, one test at a time, with 0.000 s of any other test
  running inside their spans.

### Assemblies run concurrently and Mist.Tests is the whole span

In every attempt the four assemblies start within 0.05 s of each other and every pair overlaps.
Spans over the six valid samples (min / median / max):

| Assembly | Span | Work | Work ÷ span | Max concurrency | Time at 18 |
|---|---|---|---|---|---|
| mist.tests.dll | 64.821 / 66.820 / 77.631 | 879.582 / 890.861 / 917.798 | 11.486 / 13.460 / 13.705 | 18 | 13.589 / 17.615 / 21.534 |
| storm.sourcegenerator.tests.dll | 7.628 / 8.871 / 9.651 | 25.122 / 26.662 / 27.916 | 2.893 / 2.969 / 3.293 | 17 | 0 |
| mist.cli.tests.dll | 4.890 / 5.098 / 5.198 | 6.719 / 6.918 / 7.251 | 1.323 / 1.369 / 1.404 | 16–17 | 0 |
| storm.consumerintegration.tests.dll | 1.957 / 1.990 / 2.062 | 2.424 / 2.469 / 2.539 | 1.223 / 1.237 / 1.246 | 4 | 0 |

The union of the four spans exceeds the Mist.Tests span by 0.012–0.047 s. The other three finish
inside its first 10 s and each is bounded by one class chain: `SyntacticPredicateTests`
(6.850–9.053 s of a 7.628–9.651 s span), `RepeatedCliInvocationTests` (4.573–4.866 of
4.890–5.198) and `MistGrammarMigrationPropertyTests` (1.649–1.711 of 1.957–2.062). Their spans
are 0.994–1.052 times chain plus start and end gaps. None of them is on the suite's critical path.

### Where the Mist.Tests span goes

Per valid sample, the span is the sum of five consecutive pieces:

| Piece | Min / median / max | What it is |
|---|---|---|
| Run start → first test | 4.484 / 4.741 / 4.931 | Nothing running. 0.24–0.40 s in the other three assemblies |
| Parallel phase | 58.108 / 59.977 / 71.289 | 1,804 class chains on up to 18 threads |
| Serial collections | 1.819 / 1.947 / 2.201 | Wall clock (4 tests, 1.8–2.2 s) then snippet console (5 tests, 0.01 s) |
| Last test → run finish | 0.037 / 0.039 / 0.044 | |
| No test running between tests | 0.001 | |

**The parallel phase is not saturated.** Concurrency reaches 18 for only 13.6–21.5 s of it.
After concurrency is last at 18 the run continues for 13.586 / 20.717 / 25.658 s; after it is
last at 9 or more, 8.438 / 10.112 / 22.354 s; after it is last at 2 or more, 2.351 / 3.103 /
15.382 s.

**The tail is a few long class chains.** Thirteen classes each carry 12–53 s of serial work in
at most 172 tests (`NUMBERS.md` section 7), among them `RefinedReferenceContractDecisionTests`
(12 tests, 26.3–49.2 s), `IntrinsicIndexDecisionTests` (20 tests, 17.3–53.4 s),
`NewtypeLiteralDecisionTests` (17 tests, 19.3–52.7 s), `SpanLengthDecisionTests` (34 tests,
21.6–52.8 s) and `SamplesCompileAndMatchBaselineTest` (4 tests, 30.5–38.4 s). The last parallel
class to finish is always one of them.

**Which one finishes last is chance.** Class start order is unrelated from run to run: the rank
correlation of the 1,809 class start times between the first attempt and each other attempt is
between −0.006 and 0.025. When a long chain happens to start late it runs alone at the end. In `bi-1` and
`to-1`, `SamplesCompileAndMatchBaselineTest` started 45.2 s and 42.0 s into the run and ran for
30.5 s and 31.0 s, leaving exactly one test running for 15.3 s and 13.2 s. Those are the two
slow samples (81.6 s and 77.7 s); in the other six attempts that class started at 6.5–22.3 s
and the time at exactly one running test was 2.2–3.3 s.

**Work is not a fixed quantity.** For the same chain, the later it starts the less it costs:
over the 27 classes with median work of at least 10 s, start offset against work has a median
Pearson r of −0.776, 24 of 27 are negative, and the thirteen largest chains are at −0.82 to
−0.99. `IntrinsicIndexDecisionTests` took 53.4 s when it started at 7.0 s and 17.3 s
when it started at 47.0 s, the same 20 tests. Tests run up to three times faster in the
low-concurrency tail than in the saturated middle. So the 880–918 s of summed duration includes
slowdown from running 18 wide, and "work ÷ 18" is not a physical floor. The rows cannot say
whether the slowdown is CPU oversubscription, garbage collection or a shared lock.

A fixed-duration replay of each attempt's chains in their observed start order on 18 workers
lands 1.3–2.8 s under the observed parallel phase in all eight attempts, so "one serial chain
per class on 18 workers" describes the scheduling. Shuffling the same fixed durations does not
describe other runs, because durations shrink when chains run late; the shuffled figures in
`NUMBERS.md` are an attribution aid only.

### The binding constraint and a lower bound

Today the suite's elapsed time is the Mist.Tests span, and that span is set by three things in
series: a 4.5–4.9 s start gap, then the long class chains, whose finish time depends on when
each happens to start and how much the saturated phase slows it, then 1.8–2.2 s of
deliberately serial collections. Thread saturation is not what holds the run open at the end.

Lower bounds for the Mist.Tests span under unchanged tests and scheduling:

| Bound | Min / median / max | Meaning |
|---|---|---|
| At observed durations: start gap + max(longest chain, parallel work ÷ 18) + serial collections + end gap | 55.468 / 57.855 / 59.906 | Observed span is 1.114 / 1.177 / 1.392 times this |
| Order-independent: smallest start gap + the largest chain at its smallest observed work + smallest serial phase + end gap, over all eight attempts | 36.648 | `SamplesCompileAndMatchBaselineTest` never cost less than 30.532 s |

The first is the tighter description of today's runs but inherits the contention-inflated
durations. The second assumes only that a class stays serial; it is weak because every long chain
was observed fast at least once.

### Gaps

- Start: above. End: 0.026–0.044 s in every assembly.
- Between tests with nothing running: at most 0.004 s per assembly.
- Inside class chains, time between one test's end and the next one's start sums to
  12.0–14.5 s across all 1,809 Mist.Tests classes. It overlaps other classes' tests and is not
  wall time.
- Stamp accuracy: `end − start` differs from `duration` in almost every row, and is smaller in
  about 16,200–16,900 of 25,465 Mist.Tests rows, by up to 1.05 s, and larger by up to 4.17 s.
  The start and end stamps are therefore observation times near the test, not exact execution
  bounds. Concurrency and tail figures carry that uncertainty; span, order and work do not.

### Limits

- No source instrumentation. Fixture, constructor, discovery and collector time are visible only
  as gaps. The cause of the start gap and of the slowdown under saturation is not established.
- The default thread limit and per-class collections are read from the absence of configuration
  plus the observed maximum of 18 and zero intra-class overlap; no runner diagnostic was captured.
- Eight orderings. The frequency of a late long chain is not estimated.

### Next question

What do the thirteen long chains cost when nothing else is running, and what slows them 2–3×
in the saturated phase? An uninstrumented filtered ledger run of those classes alone, compared
with their in-suite work, separates intrinsic cost from contention without changing a test.

## C. `opportunity-incremental-ledger-invocation-overhead`

### Result

Wrapper elapsed minus the union of the four assembly spans:

| Stratum | Samples | Median | Prior accepted range at `2f66b1d1` |
|---|---|---|---|
| Build-inclusive | 3.945932, 4.032076, 4.133197 | 4.032076 | 3.523435–3.882214 |
| Test-only | 2.686359, 2.759458, 2.753899 | 2.753899 | 2.338173–2.482763 |

Split from existing timestamps only: the creation and last-write times of the ledger's own
files and the TRX run stamps. No timer was added. The pieces are consecutive, so they sum to the
wrapper elapsed exactly. Ranges over the three valid samples of each stratum:

| Component | Build-inclusive | Test-only | Boundaries |
|---|---|---|---|
| Outside the ledger directory's lifetime | 0.039–0.041 | 0.037–0.040 | Process start, Python probe, lock and `mktemp` before; printing the summary and exit after |
| Environment snapshot | 0.134–0.138 | 0.131–0.132 | Ledger directory created → first step's log created |
| Up-to-date build | 1.266–1.345 | — | `build.log` created → last written. MSBuild reports 1.18–1.26 of it; 0.077–0.086 is outside MSBuild's own figure |
| Build → test hand-off | 0.018–0.021 | — | `build.log` last written → `test.log` created |
| `dotnet test` before the first run starts | 0.504–0.552 | 0.492–0.555 | `test.log` created → earliest TRX run start |
| After the last run finishes | 1.545–1.603 | 1.583–1.611 | Latest TRX run finish → `test.log` last written |
| Reporting | 0.431–0.439 | 0.437–0.439 | `test.log` last written → `summary.txt` written |

Almost all of the "after" piece is the Mist.Tests result file: it is created 1.367–1.454 s after
that run's finish stamp and last written at 1.528–1.594 s, against 0.007–0.079 s for the other
three. That file is about 40 MB. After its last write the test log closes within 0.016–0.017 s.

The first warm-up alone spent 0.191 s outside the ledger directory's lifetime; every later
attempt spent 0.037–0.041 s.

### Limits

- A log's last-write time is not the process exit, so time between a step's last output and its
  exit is counted in the following piece.
- The build figure is an up-to-date incremental build after an identical preparation build. It
  says nothing about a build after an edit.
- What happens during the 1.4 s before the Mist.Tests result file is created (logger
  serialisation, testhost shutdown, or both) is not separated.
- The start gap inside each assembly span (4.5–4.9 s for Mist.Tests) is part of the span, not of
  this residual; it is reported under B.

### Next question

Is the 1.4–1.6 s after the last test proportional to the number of results written? A filtered
ledger run with a small population on the same build answers it without any timer.

## Preservation

No assertion, case, property iteration, seed, threshold, timeout, negative diagnostic,
collection, isolation, teardown or build ordering was touched. No file under `Source/`, `Test/`,
`samples/` or `stdlib/` was edited, even temporarily, so `dotnet format` was not owed. Default
population and scheduling, including both serial collections, ran in every attempt.

## Evidence integrity

- `rows-validation.json`: for all 32 TRX files, the six retained strings of every one of the
  214,216 rows, every definition, the counters and the run stamps rebuilt from `rows.json.gz`
  equal the raw XML; raw file hashes match.
- `cross-check.json`: the accepted `profile_extract.py`, run unchanged on the same raw files,
  agrees on every row, definition, counter and stamp. Its 7,544,321-byte output was not retained
  for budget reasons; see `SCHEMA.md`.
- `readback.py <commit>` regenerates `analysis.json.gz`, `tables.json.gz` and `NUMBERS.md` from
  Git blobs alone and compares bytes.
- Raw TRX, logs and attempt records stay under ignored `TestResults/` and are not committed.
- Sizes and hashes are in `BYTE-INVENTORY.md`.
