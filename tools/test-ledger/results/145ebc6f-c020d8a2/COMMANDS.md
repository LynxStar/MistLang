# Reproduce MIST-2509

Run from the isolated repository root. Use the supplied .NET arm64 SDK and the pinned Storm gitlink. Do not change the preserved bundle or another worker's scratch. The stage is evidence only; these commands do not authorize publication.

```bash
export PATH=/Users/lynxstar/.dotnet:$PATH
export DOTNET_USE_POLLING_FILE_WATCHER=1
export MSBUILDDISABLENODEREUSE=1
git submodule update --init --recursive
python3 tools/test-ledger/results/145ebc6f-c020d8a2/capture.py TestResults/review2509/decisive-review
```

`capture.py` refuses existing attempt directories, takes `/tmp/mist-performance-runner.lock`, performs idle-runner prechecks, builds `Mist.slnx` and the probe separately with zero-warning enforcement, records source/binary identities, then runs the built executable. It uses `DOTNET_TieredCompilation=0` for its own process only. It samples other dotnet/testhost/MSBuild jobs every 0.1 seconds, records exit/results, and never terminates another process. Exit 75 is a retained busy deferral; it is not an answer. Retry in a new attempt directory only after the runner becomes idle, retaining every deferred attempt. The entire wrapper must finish before collection. Successful measurement typically takes less than one second after builds; elapsed is not a speed comparison.

Collect into fresh ignored scratch for independent review:

```bash
python3 tools/test-ledger/results/145ebc6f-c020d8a2/audit.py collect --scratch TestResults/review2509 --bundle TestResults/review2509/normalized
python3 tools/test-ledger/results/145ebc6f-c020d8a2/audit.py check --bundle TestResults/review2509/normalized
python3 tools/test-ledger/results/145ebc6f-c020d8a2/audit.py readback --checkpoint HEAD
```

The first two commands validate **reviewer-owned raw JSON**, every input/measurement/identity/diagnostic row and all normalized fields. They copy only small probe source inputs into the ignored normalized directory. They do not overwrite worker captures. A missing raw file, nonzero process status, competing process, unresolved reference, changed checksum/source identity or normalization mismatch fails verification. Review own inputs, outcomes and allocation ranges; compare producer cardinalities, control allocations and owner/scope facts to the worker's final derived input. Do not require timing/GC identity across independent runs. Report any changed runner/SDK/source or byte differences explicitly. The worker's initial capture predates the inline-value snapshot and Task-shell refinement; use the **final** probe for the decisive rerun.

`readback` uses only `git show` to reconstruct the worker checkpoint, executes its Git-readable audit script, reproduces both derived gzip files byte-for-byte, and verifies source hashes at `145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2`. No worker raw JSON, TRX, log, build output or environment is needed for that recomputation. It does not substitute for independently running/validating the reviewer's own probe.

Worker commands and paths:

```bash
python3 tools/test-ledger/results/145ebc6f-c020d8a2/capture.py TestResults/survey2509/decisive-1
python3 tools/test-ledger/results/145ebc6f-c020d8a2/capture.py TestResults/survey2509/decisive-final
python3 tools/test-ledger/results/145ebc6f-c020d8a2/audit.py collect
python3 tools/test-ledger/results/145ebc6f-c020d8a2/audit.py manifest
python3 tools/test-ledger/results/145ebc6f-c020d8a2/audit.py check
dotnet format Mist.slnx --verify-no-changes
git diff --exit-code -- Source Test samples
git -C Source/Storm.SourceGenerator diff --exit-code
git diff --check
python3 tools/test-ledger/results/145ebc6f-c020d8a2/size.py
```

The initial setup build's raw output is `TestResults/survey2509/setup/initial-build.log`. Format output is `TestResults/survey2509/setup/format.log`. Each measured attempt owns `attempt.json`, `probe.json` and `preparation-{0,1}.log` in its directory. The final completion report records the actual local commit and successful post-commit readback/size commands. All raw files remain ignored; these are debugging references, not attachments or promised cross-session storage.

No ledger TRX is produced: this is a standalone structured measurement tool, not a test-suite invocation. Its per-attempt directories serve as the measurement ledger. No full-suite reprofile or regression run is claimed for this unchanged production/test tree. Accepted profile/inventory remain linked by exact Git checkpoint/path in `REPORT.md`. The future review stage owns vetting; the later shared delivery stage owns a normal non-force push to configured origin `refs/heads/main`.
