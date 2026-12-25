# Reproduction and review

Use the isolated checkout at this checkpoint, with its recorded source unchanged and Storm initialized at the exact gitlink. The scripts use `/Users/lynxstar/.dotnet/dotnet` and prepend its directory to child PATH. There is no global.json. All captures are counts/identities/outcomes only. Timing, allocation, GC and overhead measurements require an otherwise idle runner; none is attempted here. `capture.py` takes `/tmp/mist-performance-runner.lock`, records prechecks/foreign-process samples, sets polling watcher and disabled node reuse to 1, and never terminates another job. Exit 75 is a retained busy deferral, not a failed product test. `MIST_AUDIT_WAIT=1` records each ten-second busy precheck and waits; it does not launch until the precheck is clear. VBCSCompiler is a compiler service outside the measured-process filter. `MIST_AUDIT_ALLOW_IDLE_NODES=1` separately records orphan reusable MSBuild nodes admitted only after identical parent/flags/CPU time in two samples one second apart; subsequent CPU/parent/flag changes become foreign activity. `MIST_AUDIT_COUNT_ONLY_CONCURRENT=1` permits a count-only capture after recording active foreign processes, while retaining the campaign lock and monitoring; it never authorizes elapsed/allocation/GC/overhead comparisons. The worker uses that explicit mode after repeated unrelated jobs; all deferrals and the two stopped owned prelaunch waiters remain in the normalized input. Counts/identities/outcomes only: no elapsed/allocation/GC/overhead claim uses these runs.

Choose a fresh owned scratch directory; do not overwrite the worker's normalized bundle or another capture. Native background execution is required; inspect command completion and ledger `summary.txt`/`failures.txt` before continuing. The command filter is read literally from `filter.txt`; no extra runsettings, scheduling, seed or iteration overrides apply.

```bash
export MIST_AUDIT_SCRATCH="$PWD/TestResults/review2511"
export MIST_AUDIT_WAIT=1
export MIST_AUDIT_ALLOW_IDLE_NODES=1
export MIST_AUDIT_COUNT_ONLY_CONCURRENT=1
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/probe.py apply "$MIST_AUDIT_SCRATCH/patch"
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/capture.py build-observer /Users/lynxstar/.dotnet/dotnet build Mist.slnx
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/capture.py active-ledger tools/test-ledger/run.sh Test/Mist.Tests --filter "$(cat tools/test-ledger/results/f3fff9c3-64b98fbe/filter.txt)"
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/capture.py controls-build /Users/lynxstar/.dotnet/dotnet build tools/test-ledger/results/f3fff9c3-64b98fbe/Controls.csproj
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/capture.py controls-final /Users/lynxstar/.dotnet/dotnet run --project tools/test-ledger/results/f3fff9c3-64b98fbe/Controls.csproj --no-build -- "$MIST_AUDIT_SCRATCH/controls-final/output"
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/probe.py restore "$MIST_AUDIT_SCRATCH/patch"
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/capture.py build-restored /Users/lynxstar/.dotnet/dotnet build Mist.slnx
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/capture.py control-ledger tools/test-ledger/run.sh Test/Mist.Tests --filter "$(cat tools/test-ledger/results/f3fff9c3-64b98fbe/filter.txt)"
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/capture.py format-restored /Users/lynxstar/.dotnet/dotnet format Mist.slnx --verify-no-changes
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/audit.py collect "$MIST_AUDIT_SCRATCH" --output "$MIST_AUDIT_SCRATCH/normalized"
```

Review can reuse accepted exact `profile_extract.py`/`profile_codec.py` validation; the new branch JSONL normalization must still be checked against reviewer-owned raw captures. Collect validates every raw TRX attribute/definition/counter/outcome and lossless JSONL/control roundtrip, then recomputes the independent normalized result. Inspect the reviewer output, including any absent assemblies/failure details; a successful collector exit alone is not acceptance. Source restoration uses backup hashes and refuses concurrent edits.

Worker checks (read-only for the preserved checkpoint):

```bash
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/audit.py check
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/audit.py readback HEAD
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/verify.py
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/verify.py HEAD
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/summarize.py check
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/summarize.py readback HEAD
python3 tools/test-ledger/results/f3fff9c3-64b98fbe/size.py
git diff --check
git diff --exit-code f3fff9c39da10980a1a0c39a5585fe5f8cd72afb -- Source Test samples
git submodule status
```

`size.py` regenerates the byte inventory, so use it in an owned review scratch/copy if the preserved checkpoint must remain untouched. Git readback runs from Git bytes in a temporary tree and requires no original raw files. `source_map.py` regenerates the complete recorded source map from the fixed source commit; it does not scan classic history. All raw hashes are provenance only. No periodic unfiltered profile is part of this evidence-only question. Independent review and shared delivery are later stages; these commands do not publish.
