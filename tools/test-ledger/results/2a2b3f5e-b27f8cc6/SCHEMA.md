# Schema and reproduction

Bundle for MIST-3044, source `2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f`. All `*.json.gz` files are gzip level 9 with mtime 0 over compact JSON with sorted keys. Read them with `python3 -c "import gzip, json, sys; print(json.load(gzip.open(sys.argv[1])).keys())" <file>`.

## Files

| File | Content |
|---|---|
| `probe.patch.gz` | The exact temporary probe, a gzipped unified diff (a plain patch file has whitespace-only context lines, which `git diff --check` rejects): a new `Source/Mist/ProgramModel/Construction/M3044Probe.cs` and nine marks in `ProgramModelBuilder.cs`. SHA-256 of the decompressed text `80bfa7b2d8ab62f9c9e7bffe92016d89333688b422ed8905dc261a4b9eb975d1`; `gzip -dc probe.patch.gz \| git apply` applies it |
| `probe.py` | `apply`, `restore`, `status` for the patch |
| `capture.py` | Wrapper: untimed `dotnet build Mist.slnx`, then the ledger under `time.perf_counter` with inherited output |
| `harness/`, `harness.py` | Fixed-input harness project and its runner |
| `extract.py` | Scratch to committed inputs, with validation against raw |
| `attempts.json.gz` | Every attempt in order, schema 1 |
| `executions.json.gz` | Normalised TRX rows of the four full-suite attempts and the smoke run, execution schema 2 |
| `builds.json.gz` | Every probe record of every probed attempt and harness process, schema 1 |
| `environment.json` | Allow-listed environment manifest |
| `extraction-validation.json` | Raw hashes, row counts and round-trip results |
| `sites.json`, `SITES.md` | Join rules and the per-site assertion map |
| `analyze.py`, `results.json`, `TABLES.md` | Analysis and its outputs |
| `checks.py`, `checks.json` | Restoration, build and format checks |
| `readback.py`, `readback-transcript.txt` | Git readback and recomputation |
| `REPORT.md`, `BYTE-INVENTORY.md` | Report and size inventory |

## `attempts.json.gz`

`{"schema": 1, "attempts": [...]}` ordered by start time. Each attempt: `label`, `variant` (`plain`, `probe`, `harness`), `head`, `git_status`, `probe_patch_sha256`, `preparation` (command, exit, zero-warning flags, transcript hash), `mist_core_sha256`, `command`, `environment` (allow-listed variables only), `before` and `after` (UTC, load averages, every dotnet, testhost, MSBuild and compiler-server process with its CPU share), `exit`, `elapsed_seconds`, `ledger`, `raw` (path, size and SHA-256 of every raw ledger file), `summary`, `failures`, `ledger_outcome`, `exclusion`. Repository and home paths are replaced by `<repo>` and `<home>`, and the per-user temporary folder by `<tmp>`.

## `executions.json.gz`

Execution schema 2 of the delivered MIST-3043 extractor, `tools/test-ledger/results/60f9a0f5-f82b0c72/extract.py`, which this bundle imports unchanged. `definitions` is a sorted list of `[assembly, className, methodName, nameSuffix]`; a suffix starting with U+0000 holds a full display name that does not begin with `class.method`. `attempts[label]` is one object per TRX file with `columns` (`definition_delta`, `duration` in ticks, `start_us` from `origin`, `elapsed_us_minus_duration_us`), `sparse` maps by row index (`outcome` when not Passed, `trials`, `stdout`, `error`, `name_differs`), `counters`, `summary_outcome`, `times`, `zone`, `origin` and the raw file's path, size and hash. `extract.unpack_trx` rebuilds every retained field. Not retained from TRX: the random execution GUID and the XML row order.

## `builds.json.gz`

- `frames`: `[assembly, type, method, compiler_generated]`. The probe keeps frames from assemblies whose name starts with `Mist` or `Storm`, plus the thread's outermost frame whatever its assembly.
- `stacks`: lists of frame indexes, innermost first. The first frame is `ProgramModelBuilder.Build`.
- `strings`: interned text values.
- `attempts[label]`: one object per process that built at least one model, with `file`, `headers` (`pid`, `frequency` of the Stopwatch in ticks per second, `entry` assembly, `base` directory, `command` argument list, `started`), `control`, `trailer`, `raw` and `rows`.
- `control`: `[brackets, empty_bytes_sum, empty_bytes_max, empty_ticks_sum, empty_ticks_max, known_min_bytes, known_max_bytes]` from 1,000 brackets run when the process's first record is written.
- `trailer`: `[records_written, probe_self_ticks]`, written at process exit.
- `rows`, one per build, with the columns in `row_columns`: `sequence` (per process), `thread`, `depth` (1 unless a build ran inside a build on the same thread), `utc_ticks`, `units`, `stdlib_units` (`CompilationUnit.IsStdlib`), `referenced_units` (non-null `OriginProjectPath`), `astless_units`, `chars` (source characters of non-stdlib units), `stdlib_chars`, `projects`, `has_standard_library`, `output_type`, `project_name`, `ambient` (the provider's runtime type; the last three are indexes into `strings`), `stack` (index into `stacks`), `marks` (8 when the build returned normally), `begin_cost_ticks` (probe entry cost), `previous_write_ticks` (the same thread's previous record write), `phase_bytes` and `phase_ticks` (eight values each).

The eight phases, in order: setup (assembly registration and builder context), declare units, ambient provider (`BuildAndRegister`), usings and newtype clones, aliases and domains, member signatures (through `Domains.Settle` and newtype conversion synthesis), extensions with conformances and clone and drop synthesis, body binding. `analyze.py` groups them as declaration (first two), ambient provider, signature with import and base population (next four) and body binding.

`phase_bytes` are differences of `GC.GetAllocatedBytesForCurrentThread` read on the building thread. The probe object, its arrays and the stack capture are allocated before the first reading and a mark allocates nothing, so the bytes are the build's own. `phase_ticks` are `Stopwatch.GetTimestamp` differences; the frequency in every process here is 1,000,000,000, so a tick is a nanosecond.

## Reproduction

```bash
export PATH=/Users/lynxstar/.dotnet:$PATH
B=tools/test-ledger/results/2a2b3f5e-b27f8cc6
git submodule update --init --recursive && dotnet build Mist.slnx
python3 $B/probe.py apply
python3 $B/capture.py TestResults/mist3044 probe probe-1
python3 $B/probe.py restore
python3 $B/capture.py TestResults/mist3044 plain plain-1
python3 $B/capture.py TestResults/mist3044 plain plain-2
python3 $B/probe.py apply
python3 $B/capture.py TestResults/mist3044 probe probe-2
python3 $B/harness.py TestResults/mist3044 harness-2     # and harness-3, harness-4
python3 $B/probe.py restore && rm -rf $B/harness/bin $B/harness/obj
dotnet build Mist.slnx > TestResults/mist3044/restored-build.txt 2>&1
(dotnet format Mist.slnx --verify-no-changes > TestResults/mist3044/format.txt 2>&1; echo "exit $?" >> TestResults/mist3044/format.txt)
python3 $B/extract.py TestResults/mist3044
python3 $B/analyze.py
python3 $B/checks.py TestResults/mist3044
python3 $B/readback.py HEAD
```

A reviewer needs only `probe.py apply`, one `capture.py ... probe <label>` into their own scratch directory, `probe.py restore`, and `extract.py` and `analyze.py` pointed at that scratch to re-derive the partition; `analyze.py --git <commit>` recomputes this bundle's tables from Git alone. `analyze.py` expects the attempt labels used here.
