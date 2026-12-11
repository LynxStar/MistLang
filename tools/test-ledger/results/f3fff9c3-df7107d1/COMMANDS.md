# Reproduce MIST-2512

Use an isolated checkout based on the recorded source commit and exact Storm gitlink. Publication is owned by the later delivery stage. The worker's session uses `TestResults/metadata2512`; independent review must use fresh ignored scratch.

```bash
export PATH=/Users/lynxstar/.dotnet:$PATH
export DOTNET_USE_POLLING_FILE_WATCHER=1
export MSBUILDDISABLENODEREUSE=1
git submodule update --init Source/Storm.SourceGenerator
python3 tools/test-ledger/results/f3fff9c3-df7107d1/census.py
python3 tools/test-ledger/results/f3fff9c3-df7107d1/patch.py apply TestResults/review2512/patch
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py ledger TestResults/review2512/owning --instrument
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py ledger TestResults/review2512/factory --instrument --filter-file factory-filter.txt
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py ledger TestResults/review2512/repeated --instrument --project Test/Mist.CLI.Tests --filter-file repeated-filter.txt
python3 tools/test-ledger/results/f3fff9c3-df7107d1/patch.py restore TestResults/review2512/patch
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py owner TestResults/review2512/owner
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py ledger TestResults/review2512/control --filter-file control-filter.txt
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py ledger TestResults/review2512/control-cli --project Test/Mist.CLI.Tests --filter-file repeated-filter.txt
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py checks TestResults/review2512/checks
```

Each capture refuses an existing attempt directory. `--wait-idle` waits under the shared lock for outside jobs to finish, preserving every ten-second busy observation; no other process is stopped. For a count-only ledger, `--prepared-by <prior-attempt.json>` may reuse a successful preparation across busy deferrals only after exact source diff, source revision, every binary hash and compiled observer-source identity match. The reused command/result and input identities remain recorded. This is not a comparison timing arm. Owner allocation captures always build their current executable; an identical successful restored solution preparation may be reused with all source/binary checks, while the probe build reruns. Exit 75 retains a busy deferral; retry only after the runner is idle, using a new directory. A deferral or timeout is not a completed probe. Wait for the actual process result, read the ledger's `summary.txt` and `failures.txt` before rerunning, and retain any failure. Every measured wrapper uses `/tmp/mist-performance-runner.lock`, untimed zero-warning solution preparation, a second idle check and 0.1-second outside-process monitoring. Owner measurements also build the standalone probe separately and record its actual binary. No process belonging to another job is terminated.

The final wrapper distinguishes orphaned reusable MSBuild service nodes from active jobs. Only parent-1 nodes matching both MSBuild `/nodemode:` and `/nodeReuse:true`, without children and with unchanged CPU across two checks one second apart, enter a fixed exclusion set. The same idle qualification is repeated after untimed preparation, so preparation activity cannot be mistaken for later competition. Their CPU/identity is sampled during capture; activity, disappearance of the service signature or new child work makes them outside activity. Ordinary jobs remain blockers even when quiet. Pre-refinement deferrals remain retained. This changes process observation only, not test scheduling, MSBuild properties or other jobs. Allocation/timing evidence with outside activity is invalid; do not interpret it as a speed sample.

The count observer adds detached input/caller/identity records and streams JSONL as each observation occurs. It has no phase timers. `observer-v1.txt` preserves the initial count-only observer that supplied the first 237-case capture. observer-v2-failed.txt and observer-v3-buffered.txt preserve subsequent serialization/flush failures. Final PhaseObserver.cs uses explicit JSON type resolution and synchronous streaming, with complete per-type/member census including eligible nested types. Both source versions and all intermediate/deferral inputs remain visible. A repeated owning capture's named reason is this missing member census, not a new session or a new timing window. Fresh xUnit fixtures, cases, assertion bodies, seeds, scheduling, negative diagnostics, teardown and CLI project dependency are unchanged. The SDK capture invokes the existing owning integration/sample cases; the standalone control never projects the full runtime or invokes upstream stages to manufacture models.

Owner `Program.cs` links the existing hand-built Standard helper and direct projection context. Its assembly name grants the same internal access as tests, but it adds no xUnit test and no suite case. Each operation uses freshly prepared model/provider/context inputs. Inputs are prepared outside the measured operation unless preparation is what the row names. One warmup and five individual samples per operation include owner-thread allocation and process GC deltas. The separate empty/snapshot/count-observer/serialization-file operations quantify this tool's observer cost. A ledger with outside activity supports counts/inputs/completed outcomes only, never elapsed or overhead comparison; owner timing/allocation/GC requires clean controls. These representative phase observations are not full-suite elapsed savings or matched optimization pairs.

Validate reviewer-owned raw captures without overwriting the worker bundle:

```bash
python3 tools/test-ledger/results/f3fff9c3-df7107d1/analyze.py collect --scratch TestResults/review2512 --bundle TestResults/review2512/normalized
python3 tools/test-ledger/results/f3fff9c3-df7107d1/analyze.py recompute --bundle TestResults/review2512/normalized
```

Collection compares every raw TRX definition/entry/execution attribute/counter/outcome and roundtrips every JSON field, array, identity, negative control and measurement into normalized gzip. Independently inspect decisive rows against your own raw data. Compare phase/input counts, original case multisets, semantic output descriptors, cold/refusal/disposal/interner outcomes and overhead controls. Timing and GC need not equal another run. Reconstruct the worker checkpoint independently:

```bash
python3 tools/test-ledger/results/f3fff9c3-df7107d1/verify.py check
python3 tools/test-ledger/results/f3fff9c3-df7107d1/verify.py readback --checkpoint HEAD
python3 tools/test-ledger/results/f3fff9c3-df7107d1/size.py --checkpoint HEAD
git diff --exit-code -- Source Test samples
git -C Source/Storm.SourceGenerator diff --exit-code
git diff --check
```

`readback` rebuilds every retained file using `git show`, executes the checkpoint's scripts, decompresses complete inputs and reproduces derived and historical gzip bytes without worker raw files. It also checks all source identities against the recorded revision. It is separate from the reviewer-owned raw validation. Raw TRX/event JSON/build/test logs remain ignored local debugging references, identified by size/hash; no attachment, upload permission or raw-XML archive is assumed.

Actual worker attempts, exact commands, outcomes, source/binary/observer identities, raw provenance and ledger paths are retained in `observations.json.gz`. Format output is a structured checks-attempt transcript. The session report records the actual checkpoint, readback and cumulative size results. The worker commits locally; independent review and delivery remain separate workflow stages.


## Bounded R1 rework / review

Reuse accepted source/count/owner evidence within its recorded scope. Run only the affected three cases in a fresh ignored scratch directory; no full-suite reprofile is needed. Initialize the exact pinned Storm dependency as above. The following commands reproduce the supplement on unchanged Source/Test/samples:

```bash
python3 tools/test-ledger/results/f3fff9c3-df7107d1/resolver_patch.py apply TestResults/rework2512/patch
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py ledger TestResults/rework2512/resolver --instrument --filter-file resolver-filter.txt --wait-idle
python3 tools/test-ledger/results/f3fff9c3-df7107d1/resolver_patch.py restore TestResults/rework2512/patch
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py ledger TestResults/rework2512/restored --filter-file resolver-filter.txt --wait-idle
python3 tools/test-ledger/results/f3fff9c3-df7107d1/capture.py checks TestResults/rework2512/checks --wait-idle
python3 tools/test-ledger/results/f3fff9c3-df7107d1/resolver_audit.py collect
python3 tools/test-ledger/results/f3fff9c3-df7107d1/resolver_audit.py recompute
python3 tools/test-ledger/results/f3fff9c3-df7107d1/resolver_audit.py manifest
python3 tools/test-ledger/results/f3fff9c3-df7107d1/verify.py check
python3 tools/test-ledger/results/f3fff9c3-df7107d1/size.py
```

Read each ledger's summary/failures before any rerun. Wait for every actual command result. The observer captures all resolver paths at the factory boundary before the owning case's teardown. A fresh synthetic file's hash never describes a deleted earlier capture. To validate reviewer-owned raw data without replacing the worker evidence, pass `--scratch <fresh-root> --bundle <fresh-output>` to `resolver_audit.py collect`; normalize and inspect those inputs independently. `analyze.py collect --scratch <fresh-root> --bundle <fresh-output>` also retains the full new raw extraction for independent comparison. Use a fresh root for each reproduction, and keep original observations/coverage available when running the combined audit. Compare case identities, all descriptors/order and role/context associations; fresh MVIDs/hashes/temporary paths may differ.

After local commit, run `verify.py readback --checkpoint HEAD`, then the size and restoration/diff commands above. Supplementary raw provenance, exact commands, preparation/check transcripts, busy waits and monitored competing activity are in `resolver-observations.json.gz`. `resolver-manifest.json` is generated after the report/scripts are final; regenerate it before committing if any retained file changes. `BYTE-INVENTORY.md` is excluded from manifest self-accounting and is recomputed separately.
