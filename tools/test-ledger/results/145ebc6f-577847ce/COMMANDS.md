# Reproduction and schema 1

Run from this checkpoint in an isolated worktree, with the pinned Storm submodule initialized. The source checkpoint was actual fetched `origin/main` = `145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2`; the compiler, selected helper files and Storm pin match the accepted inputs. SDK 10.0.113, runtime 10.0.13, macOS Darwin 27 arm64, Apple M5 Pro, 18 logical CPUs, 64 GiB memory. `manifest.json` records the allowlisted identities and the nine unrelated Test-file changes since the accepted source. No current enlarged-suite profile or elapsed comparison is performed.

Worker preparation and checks:

```bash
export PATH=/Users/lynxstar/.dotnet:$PATH
export DOTNET_USE_POLLING_FILE_WATCHER=1
export MSBUILDDISABLENODEREUSE=1
git fetch origin main
git submodule update --init --recursive
python3 tools/test-ledger/syntax-lifetime/prepare.py tools/test-ledger/results/145ebc6f-577847ce/inputs.json.gz
dotnet build tools/test-ledger/syntax-lifetime/probe4/Probe.csproj --nologo
dotnet build tools/test-ledger/syntax-lifetime/probe5/Probe.csproj --nologo
dotnet format tools/test-ledger/syntax-lifetime/probe4/Probe.csproj --no-restore --verify-no-changes
dotnet format tools/test-ledger/syntax-lifetime/probe5/Probe.csproj --no-restore --verify-no-changes
```

Preparation is untimed and completed before each final capture. Nothing in a measured region restores/builds, reads a file, generates Storm sources or invokes another process. The two tiny projects intentionally use their owning domains' Roslyn versions, 4.12.0 and 5.0.0; no existing dependency is changed. Builds succeed with zero warnings/errors. During probe development, two builds reported CA1829 as an error (zero warnings); replacing SyntaxTrees.Count() with Length fixed it. Formatter errors for local-function naming/parentheses were fixed without suppression. All final checks are recorded separately in `build-checks.json` and `checks.json`.

The capture wrapper acquires `/tmp/mist-performance-runner.lock`, refuses a non-owned dotnet/testhost/MSBuild process before launch and samples process identity every 0.2 seconds. It records each refusal/contaminated attempt, never terminates another process and inherits only the two explicitly documented runner settings in addition to the existing environment. The unchanged runner checks cannot rule out a foreign process shorter than the sampling interval. Read `attempts.json` for every launch/deferral and its disposition. Do not run builds, dotnet identity commands or other probes alongside a capture.

Final worker capture commands, executed sequentially:

```bash
python3 tools/test-ledger/syntax-lifetime/capture.py tools/test-ledger/results/145ebc6f-577847ce/attempts.json dotnet tools/test-ledger/syntax-lifetime/probe4/bin/Debug/net10.0/Probe.dll tools/test-ledger/results/145ebc6f-577847ce/inputs.json.gz TestResults/syntax2508/probe4.json
python3 tools/test-ledger/syntax-lifetime/capture.py tools/test-ledger/results/145ebc6f-577847ce/attempts.json dotnet tools/test-ledger/syntax-lifetime/probe5/bin/Debug/net10.0/Probe.dll tools/test-ledger/results/145ebc6f-577847ce/inputs.json.gz TestResults/syntax2508/probe5.json
python3 tools/test-ledger/syntax-lifetime/analyze.py extract tools/test-ledger/results/145ebc6f-577847ce --scratch TestResults/syntax2508
python3 tools/test-ledger/syntax-lifetime/analyze.py analyze tools/test-ledger/results/145ebc6f-577847ce
git diff --exit-code -- Source Test
git -C Source/Storm.SourceGenerator diff --exit-code
git diff --check
python3 tools/test-ledger/syntax-lifetime/analyze.py readback tools/test-ledger/results/145ebc6f-577847ce --checkpoint HEAD
```

The precise executed commands use `/Users/lynxstar/.dotnet/dotnet`; `attempts.json` is authoritative for spelling, output locations, UTC times and order. These standalone tools write JSON to their supplied output file; ledger output is never piped or redirected. There is no new suite TRX or test ledger invocation in this evidence-only task. Accepted case/ledger evidence remains at the exact commits/paths in `manifest.json`, with accepted identity ledger `TestResults/ledger/20261210-181732` as historical provenance only.

## Ordered research attempts

1. Initial 4.12 capture: 16 exact helper-input sets, 44 individual keys, 72 allocation rows, 16 adversary rows. All fields retained in `probe4-initial.json.gz`. Initial 5.0 capture: 11 keys, 16 adversary rows, no affected generator helper sets. `initial-program.cs.txt.gz` preserves their exact pre-format standalone source. Their diagnostic projection lacks source-tree identity. The first analysis asserted ordered diagnostic equality and failed because hidden diagnostics were permuted; this is retained negative evidence, not a dropped case or test flake.
2. Diagnostic-identity 4.12/5.0 captures: add source-tree hashes to diagnostics and semantic key controls. `probe*-diagnostic.json.gz` and `diagnostic-program.cs.txt.gz` preserve these complete intermediate observations/code. Diagnostic multisets compare exactly; order differences remain explicit. No tree/content difference is hidden by sorting the retained rows.
3. Parse-only extension: one 4.12 capture overlaps a worker-launched `dotnet --version` identity command; process sampler also records a foreign dotnet PID. Exact ownership of that sampled PID is not claimed. All normalized rows are retained in `probe4-overlap.json.gz`; its allocations are excluded from conclusions. The following retry is refused for a busy runner, with all non-owned executable/PID observations retained. These are changed measurement conditions justifying the bounded retry, not new scope or a suite reprofile.
4. Final 4.12/5.0 captures run after the runner becomes free. `probe4.json.gz` and `probe5.json.gz` contain the final decisive observations, including the parse-only isolation extension. Each final allocation arm gets an untimed lazy/eager Create warmup. No stopwatch/elapsed timing is recorded or interpreted. Final analysis also validates every earlier observation file and preserves all negative and excluded captures.

## Allocation boundary and overhead

Twelve exact five-source sets belong to the three original lazy helpers. Each gets three ordered lazy/eager pairs, AB/BA/AB, in one owner thread. References, strings, arrays of JSON inputs, reconstruction/diagnostic snapshots, parse schedules, output rows and observer lists are prepared outside measurement. The Create measurement uses the original default `CSharpSyntaxTree.ParseText(string)` projection over source strings; it contains no per-parse observer. Its scope includes ParseText plus compilation creation with an already prepared ordered reference array, excluding reference-list construction and all diagnostics/Emit/setup.

The parse-only control replays the actually observed ordered eleven-parse schedule versus the five-source eager schedule, with default ParseText(string). It retains only the last returned tree, uses no per-parse observer/list, records owner-thread allocated bytes, and holds that last tree alive after the measured region. The matched no-parser arm walks the same index schedule against already prepared trees. Its zero allocated bytes and ten zero-byte empty allocation-read brackets bound managed harness overhead; they do not measure profiler/JIT/native overhead or elapsed noise. Create warmups also warm ParseText. GC collection counts on the combined rows are process-level context, not exclusive owner-thread GC cost. Other Roslyn worker-thread/native allocations and reference creation are outside these claims. No micro-allocation difference is extrapolated to elapsed savings or summed across overlapping populations.

## Extraction and durable inputs

All JSON gzip files use deterministic UTF-8 canonical JSON and gzip mtime=0. `inputs.json.gz` retains the complete accepted parse/compilation partition, every exact source/options/path/encoding/checksum key, process/sequence/object identities, all 16 distinct replay input sets and their ordered reference names, the full per-key/host/source-role map and per-helper source hashes. Selected source values in these newly derived replay inputs are included in the new evidence byte budget. The accepted observations, original source bodies/assertions and complete 184-case population are referenced by reachable Git commit/path, not copied or recollected.

Each `probe*.json.gz` is a lossless projection of every field of its raw standalone JSON capture, preserving array order and multiplicity. It retains every parse evaluation and its retained flag, ordered tree snapshots, exact diagnostic rows (including messages, severity, spans, paths and final source-tree hash), Emit outcomes, all allocation/GC rows, all adversarial traces/exceptions/disposal events, immutable-tree/key controls and fresh-runtime observations. `extraction-validation.json` compares the entire parsed raw object against its decompressed extraction and records every row count plus raw relative path/length/SHA-256. No raw field is omitted and no missing field is filled. The omitted raw whitespace is not analysis input. Raw files are ignored debugging references, not attachments or a promise of cross-session access.

`derived.json.gz` is recomputed solely from these tracked inputs and earlier accepted Git-readable evidence. It includes all 36 final combined-allocation pairs, 36 parse-only pairs, lifetime and constant-source partitions, exact checks and separately reported diagnostic order differences. `analyze.py readback` reads every bundle file with git show, verifies script hashes and all 17 pinned source hashes, derives the partition afresh from accepted Git evidence and checks byte-identical derived/input gzip readback. `size.py` lists every evidence file and cumulative unique Git blobs against 8,388,608 bytes, including scripts and earlier committed versions.

## Independent review rerun

Use new owned ignored directories. Do not overwrite worker inputs, attempt history or normalized observations. After checking out the checkpoint and initializing Storm, build/format the two probe projects, then:

```bash
mkdir -p TestResults/syntax2508-review
cp tools/test-ledger/results/145ebc6f-577847ce/inputs.json.gz TestResults/syntax2508-review/inputs.json.gz
python3 tools/test-ledger/syntax-lifetime/capture.py TestResults/syntax2508-review/attempts.json dotnet tools/test-ledger/syntax-lifetime/probe4/bin/Debug/net10.0/Probe.dll TestResults/syntax2508-review/inputs.json.gz TestResults/syntax2508-review/probe4.json
python3 tools/test-ledger/syntax-lifetime/capture.py TestResults/syntax2508-review/attempts.json dotnet tools/test-ledger/syntax-lifetime/probe5/bin/Debug/net10.0/Probe.dll TestResults/syntax2508-review/inputs.json.gz TestResults/syntax2508-review/probe5.json
python3 tools/test-ledger/syntax-lifetime/analyze.py extract TestResults/syntax2508-review --scratch TestResults/syntax2508-review --versions 4 5
python3 tools/test-ledger/syntax-lifetime/analyze.py probe-check TestResults/syntax2508-review
python3 tools/test-ledger/syntax-lifetime/analyze.py readback tools/test-ledger/results/145ebc6f-577847ce --checkpoint HEAD
python3 tools/test-ledger/syntax-lifetime/size.py
```

Retry a busy refusal only when the runner is free; preserve every attempt. For a contaminated review capture, retain its complete rows and repeat just that arm in fresh outputs, explicitly excluding it from the review pair. The simple probe-check expects two successful uncontaminated final runs and tolerates preserved busy deferrals. Reviewer should inspect every adversarial trace, exact ordered source/key identity, diagnostic multiset/order distinction, fresh-runtime outcomes and constant-source prerequisites, validate extraction against their own raw JSON and independently recompute the worker checkpoint from Git. Allocation magnitudes and diagnostic order can vary; correctness controls and the actual retained arrays, rather than byte-identical performance numbers, govern the assessment. Record vetting in Carbonek under review-stage authority. This implement checkpoint does not perform that review or publish.
