# Reproduction and schema

Run from the supplied isolated repository worktree with `/Users/lynxstar/.dotnet` on PATH, macOS arm64, SDK 10.0.113/runtime 10.0.13. Use fresh owned scratch/output directories for a review capture; do not overwrite the preserved bundle or another runner's results. This is an identity/count audit, not a timing comparison. `reference_capture.py` takes a shared advisory lock, refuses a busy dotnet runner before launching, samples non-owned dotnet/testhost/MSBuild PIDs every 0.2 seconds and retains contamination observations. A refusal is a deferral, not a completed capture; retry only when the runner is free. No process is terminated. Competing processes between samples are not ruled out; no elapsed/GC/allocation/overhead claim depends on them.

The worker's successful identity ledger is `TestResults/ledger/20261210-181732`. The original accepted 17-class filter is the `--filter` argument recorded verbatim in `identities.json.gz` → capture → command. It selects 184 cases including every direct-call class; it is the union of the accepted inventory's two disjoint selections. Filtered assembly counts: generator 142, consumer 33, main 9, CLI 0. All 80 span sites execute. Accepted counts and exact population are independently compared by `reference_audit.py`.

```bash
export PATH=/Users/lynxstar/.dotnet:$PATH
export DOTNET_USE_POLLING_FILE_WATCHER=1
export MSBUILDDISABLENODEREUSE=1
git submodule update --init --recursive
dotnet build tools/test-ledger/reference-probe/ReferenceProbe.csproj
dotnet run --no-build --project tools/test-ledger/reference-probe -- apply "$PWD" "$PWD/TestResults/reference2497/identity"
dotnet build Mist.slnx
MIST_REFERENCE_IDENTITIES="$PWD/TestResults/reference2497/identity/observations" LEDGER_NO_BUILD=1 python3 tools/test-ledger/reference_capture.py TestResults/reference2497/identity-capture.json tools/test-ledger/run.sh Mist.slnx --filter '<exact recorded filter>'
python3 tools/test-ledger/reference_collect.py tools/test-ledger/results/<review-bundle> TestResults/reference2497/identity TestResults/ledger/<actual-stamp> TestResults/reference2497/identity-capture.json
python3 tools/test-ledger/inventory_probes.py restore tools/test-ledger/results/<review-bundle> --scratch TestResults/reference2497/identity
git diff --exit-code -- Source Test
git -C Source/Storm.SourceGenerator diff --exit-code
dotnet build Mist.slnx
LEDGER_NO_BUILD=1 python3 tools/test-ledger/reference_capture.py TestResults/reference2497/restored-capture.json tools/test-ledger/run.sh Mist.slnx --filter '<exact recorded filter>'
```

The collector must run while instrumentation is applied; the helper and rewriter are preserved outside Source/Test. It retains each original method body and its exact Roslyn UTF-16 span labels after BOM decoding, plus the temporary patch and restoration hashes. Its identity JSON check validates all source SHA-256 values, sequence uniqueness, non-null observations and lossless roundtrip. The unchanged accepted inventory normalizer additionally validates each raw TRX's counters, definitions, mappings, outcomes and every result attribute. Collectors may run after the capture exits; raw JSON flushes at process exit. A missing host output or unobserved expected site is a failed coverage check, not an inferred zero. `reference_audit.py` requires exactly 814 events / 80 sites / 184 passed cases.

Normalize the restored outcome control using an owned scratch directory with `changed.json` containing `[]`:

```bash
python3 tools/test-ledger/inventory_probes.py normalize tools/test-ledger/results/<review-bundle> --scratch TestResults/reference2497/empty --ledgers TestResults/ledger/<restored-stamp> --name restored-cases.json.gz
```

Standalone falsification/enumeration controls (not xUnit tests or suite additions):

```bash
dotnet build tools/test-ledger/reference-controls/ReferenceControls.csproj
dotnet run --no-build --project tools/test-ledger/reference-controls -- "$PWD/TestResults/reference2497/control-files-final" > tools/test-ledger/results/<review-bundle>/identity-controls.json
```

Only the standalone tool output above is redirected; ledger output is always inherited. The worker first ran reference-only controls, then added the five-input lazy/eager control and reran. Both complete outputs are retained as `identity-controls-initial.json.gz` and `identity-controls.json`. Emitted images have GUID-dependent build hashes; their sources, declared versions, diagnostics and equality/disposal observations are the comparison contract, not byte-identical PE hashes across independent runs. These tools exercise Roslyn as the domain under audit and are not regression tests of BCL/Roslyn behavior.

Checks/recomputation:

```bash
dotnet format Mist.slnx --verify-no-changes
python3 tools/test-ledger/reference_audit.py analyze tools/test-ledger/results/44314c04-5601f3bf
git diff --check
python3 tools/test-ledger/reference_audit.py readback tools/test-ledger/results/44314c04-5601f3bf --checkpoint HEAD
python3 tools/test-ledger/reference_size.py
python3 tools/test-ledger/profile_size.py 44314c04628c6b68864c4110b6f78a50319fc22d HEAD
```

`readback` reads bundle files via `git show`, recomputes analysis byte-for-byte without raw XML/JSON, checks all 17 original source hashes against Git, and reuses the accepted population by its exact reachable commit. Source hashes in the Storm gitlink resolve at its pinned commit. New complete TRX projections have the exact accepted inventory schema 1; original raw fields remain missing if absent, and successful stdout is omitted. No source, caller, reference or timing data is manufactured for backend CoreReferences construction, Roslyn generator AddSource parsing, Emit internals or descendant processes.

All new gzip files use UTF-8 JSON and deterministic `gzip.compress(..., mtime=0)`. `identities.json.gz`: schema 1, all process observations and immutable-file identities. `source-audit.json.gz`: schema 1, original file/method/call/assertion census and reversible patch inventory. `analysis.json.gz`: schema 1, complete derived calls/sites/case/assertion/source maps, all reference/input groups and per-file cardinalities; it is not a top-N summary. Compiler assembly names are retained in raw normalized observations; only the explicitly named *excludingAssemblyName* analysis field excludes them to study equal preparation, without assuming runtime assembly interchangeability. Options not exposed by the explicit observer projection are recoverable from the pinned source; arbitrary future option objects are outside this schema. Cancellation tokens are not semantic cache identity evidence.

Raw paths/lengths/SHA-256 are provenance for ignored Session scratch. They are not retained attachments or a claim that future sessions can access original XML. Complete normalized rows are the durable input to independent review and recomputation. Size accounting includes all new tool/report/normalized blobs across this task's checkpoints; no uploads or inherited exception apply.
