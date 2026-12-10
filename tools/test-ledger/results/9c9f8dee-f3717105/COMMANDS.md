# Schema and exact probe commands

New JSON uses schema 1, UTF-8, deterministic gzip with mtime zero. Accepted TRX schemas/codecs remain unchanged; accepted scripts are byte-checked at readback. `source-index.json.gz` is an array of per-file path/SHA-256/member records: line/kind/owner/name/attributes/bases/signature, all invocation expressions/arguments with syntactic loop/lambda context and explicit creation types. It omits generated/bin/obj sources. Index expressions can include source strings; they are not executed as shell commands. Base-namespace/type owner names join the accepted TestMethod class/method identity; no missing methods are silently assigned a tier.

`roslyn-probe.json.gz`, `survey-probe.json.gz` and `graph-control.json.gz` retain ordered attempts, all per-file normalized TRX definitions/entries/results/counters/timestamps/failure details and validation; raw relative paths/sizes/SHA-256; summaries/failures; exact temporary changed-site inventories; and all per-process site counts. Raw hashes identify ignored scratch and do not promise archival XML. Counts tabulate successful value-returning calls or executed iterator entries, not failing attempts, allocations or timings. A zero-case TRX retains assembly=null. The extractor is invoked once per file to retain such empty files without sorting None against named assemblies. It validates every result attribute (including timestamps/duration precision), every definition and raw counters/outcomes; its implementation/schema is unchanged. No successful stdout claim depends on omitted XML. Normal FsCheck randomness remains enabled; no matched-seed or timing claim is made.

`inventory.json.gz` is derived solely from reachable accepted normalized Git blobs and the new source index/count inputs. It contains all source/case/class joins, tier/kind counts, all class spans/attempt summaries, every analyzer/metric distribution, lifetime-site observations, every explicit launch and wrapper/assembly residual. Source invocations are syntactic: overload resolution, delegate calls and runtime callers cannot be inferred merely from their occurrence. The source remains reproducible from the identified commits rather than copied into another bundle. `nested-transcript.json` holds complete generated parser-fixture inputs, exact reporter hash, exit and output. It is a controlled fixture, not raw suite TRX. `verification.json` records allowlisted identities, build/format outcomes and raw provenance. No unabridged environment/process dump is committed.

Run in a clean isolated checkout at accepted main; initialize pinned Storm. Use `/Users/lynxstar/.dotnet/dotnet` on this host (SDK 10.0.113, runtime 10.0.13, arm64). No other dotnet/testhost process was active at the initial count-probe check. Do not run probes beside another build/suite or terminate other work. These are counts, not full-suite timing pairs. All builds and ledger invocations set `DOTNET_USE_POLLING_FILE_WATCHER=1` and `MSBUILDDISABLENODEREUSE=1`; retain default Debug/framework/architecture and scheduling.

```bash
export PATH="/Users/lynxstar/.dotnet:$PATH"
export DOTNET_USE_POLLING_FILE_WATCHER=1
export MSBUILDDISABLENODEREUSE=1
git submodule update --init --recursive
dotnet build tools/test-ledger/inventory-probe/InventoryProbe.csproj
dotnet run --no-build --project tools/test-ledger/inventory-probe -- index "$PWD" "$PWD/TestResults/inventory2467/source"
dotnet run --no-build --project tools/test-ledger/inventory-probe -- apply "$PWD" "$PWD/TestResults/inventory2467/roslyn-probe"
dotnet build Mist.slnx
LEDGER_NO_BUILD=1 MIST_INVENTORY_COUNTS="$PWD/TestResults/inventory2467/roslyn-probe/counts" tools/test-ledger/run.sh Mist.slnx --filter 'FullyQualifiedName~GeneratedParserFidelityTests|FullyQualifiedName~SyntacticPredicateTests|FullyQualifiedName~RuleLiteralTokenReuseTests|FullyQualifiedName~NamespacedImportParserTests|FullyQualifiedName~MemoizationTransparencyPropertyTests|FullyQualifiedName~MemoizationEmitterTests|FullyQualifiedName~GeneratorPipelineTests|FullyQualifiedName~MistGrammarMigrationPropertyTests|FullyQualifiedName~StructuredContextRuntimeBoundaryTests|FullyQualifiedName~SizedSequenceRuntimeBoundaryTests|FullyQualifiedName~PredicatePatternRuntimeBoundaryTests|FullyQualifiedName~PropertyPatternRuntimeBoundaryTests|FullyQualifiedName~AsyncPromotionRuntimeBoundaryTests|FullyQualifiedName~ResourceTransferRuntimeBoundaryTests|FullyQualifiedName~CallableOverloadRoslynBoundaryTests'
LEDGER_NO_BUILD=1 MIST_INVENTORY_COUNTS="$PWD/TestResults/inventory2467/roslyn-probe/missing-counts" tools/test-ledger/run.sh Mist.slnx --filter 'FullyQualifiedName~MistGrammarIntegrationTests|FullyQualifiedName~StormGeneratorDeterminismPropertyTests'
python3 tools/test-ledger/inventory_probes.py normalize tools/test-ledger/results/9c9f8dee-f3717105 --ledgers TestResults/ledger/20261210-170038 TestResults/ledger/20261210-170102
python3 tools/test-ledger/inventory_probes.py restore tools/test-ledger/results/9c9f8dee-f3717105
dotnet build Mist.slnx
LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Test/Mist.Tests --filter 'FullyQualifiedName~AnalysisContextGraphTests|FullyQualifiedName~AnalysisRunnerGraphTests|FullyQualifiedName~OwnershipResultsTests|FullyQualifiedName~AnalysisTimingsTests'
dotnet run --no-build --project tools/test-ledger/inventory-probe -- surveys "$PWD" "$PWD/TestResults/inventory2467/survey-probe"
dotnet build Mist.slnx
LEDGER_NO_BUILD=1 MIST_INVENTORY_COUNTS="$PWD/TestResults/inventory2467/survey-probe/counts" tools/test-ledger/run.sh Test/Mist.Tests --filter 'FullyQualifiedName~AnalysisTimingsTests.TheRunnerTimesEachAnalyzerOnceAcrossTheScopesItActuallyAnalyses'
python3 tools/test-ledger/inventory_probes.py normalize tools/test-ledger/results/9c9f8dee-f3717105 --scratch TestResults/inventory2467/survey-probe --ledgers TestResults/ledger/20261210-170445 --name survey-probe.json.gz
python3 tools/test-ledger/inventory_probes.py restore tools/test-ledger/results/9c9f8dee-f3717105 --scratch TestResults/inventory2467/survey-probe
dotnet build Mist.slnx
dotnet format Mist.slnx --verify-no-changes
python3 tools/test-ledger/inventory_probes.py nested tools/test-ledger/results/9c9f8dee-f3717105
python3 tools/test-ledger/inventory_recompute.py tools/test-ledger/results/9c9f8dee-f3717105
git diff --check
python3 tools/test-ledger/inventory_readback.py HEAD tools/test-ledger/results/9c9f8dee-f3717105
python3 tools/test-ledger/profile_size.py 9c9f8dee34ee02a30b250b3aecb74d0223ce3651 HEAD
```

For a reproduction, substitute actual new ledger stamps, not the worker's raw directories. The graph-control capture has `changed=[]` and no counts; normalize it with an empty scratch directory containing `changed.json` equal to `[]`, using `--name graph-control.json.gz`. Compress the index once with `gzip.compress(source_json_bytes, mtime=0)` as source-index.json.gz. `index` itself writes plain source-index.json under ignored scratch. `apply`/`surveys` refuse to overwrite existing backups; use fresh owned scratch for a rerun and restore before another mode. Tool source compilation is a setup step, not a test or a new tiered assertion. `Observe` counts once after expression evaluation and returns the original value; original argument evaluation, assertions, loops and public APIs remain intact. Count snapshots flush at normal process exit; all expected instrumented hosts wrote output.

Review must independently inspect source/all family and residual coverage, rerun a decisive disputed/missing-count or negative-control probe, verify reversion and reproduce inventory from Git. Exact accepted extractor validation can be reused; a new Session alone is no reason for a full reprofile. Do not apply the legacy MIST-2459 full instrumentation to perform this inventory review. No publication occurs in implementation.

## Concurrent main addition

Before this checkpoint was committed, `git ls-remote origin refs/heads/main` returned `e96cffad89ff93547eb76c90e9b298da4ede3c16`. `git fetch origin main` and `git merge --ff-only origin/main` preserved that commit. Its entire delta is the new ten-case CastHiddenPurityDecisionTests file; no production, Storm, previous tests or extraction code changed. The source index was regenerated at e96cffad8, the solution rebuilt (zero warnings/errors), and this exact probe passed ten cases:

```bash
LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Test/Mist.Tests --filter 'FullyQualifiedName~CastHiddenPurityDecisionTests'
python3 tools/test-ledger/inventory_probes.py normalize tools/test-ledger/results/9c9f8dee-f3717105 --scratch TestResults/inventory2467/graph-control --ledgers TestResults/ledger/20261210-171251 --name main-delta.json.gz
```

The empty graph-control scratch is also used for this uninstrumented normalization. Recompute keeps the ten-case delta separate from accepted full-suite attempts. Current full-suite elapsed/GC/source invocation counts for the enlarged population remain unmeasured; original data applies to its exact prior inputs. Subsequent delivery must check destination containment again rather than assume main remains at e96cffad8.
