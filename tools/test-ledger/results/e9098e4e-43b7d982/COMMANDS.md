# Reproduction and independent review

Run in an isolated checkout, on Virtue, with the exact pinned submodule initialized. No dependency update or source-checkout edit is needed. Put `/Users/lynxstar/.dotnet` on PATH. The wrappers set `DOTNET_USE_POLLING_FILE_WATCHER=1` and `MSBUILDDISABLENODEREUSE=1` for children. They serialize through `/tmp/mist-performance-runner.lock`, preserve busy observations and never terminate another job. Only unchanged-CPU parent-1 reusable MSBuild nodes with no children are excluded, after two one-second snapshots both before and after preparation; later activity/new child work makes them foreign. Compiler-server processes are background services, not independent test/build jobs; foreign client jobs remain blockers. Non-.NET load and jobs shorter than the polling interval remain limitations.

Candidate application/restoration uses `switch.py B` / `switch.py A`. It accepts only either exact owned source content from committed `candidate-inputs.json` and refuses concurrent changes. It changes two test-preparation files, with all original test statements/assertions/cases intact. The prototype is retained in Git history even when reverted. Do not publish in implementation/review.

Every measured invocation uses `capture.py <unique-label> <A|B> <build-inclusive|test-only> [filter]`. Without a filter, the complete unfiltered Mist.slnx runs, including all four assemblies and classified/unclassified tests. With a filter the target is Test/Mist.Tests and no whole-suite claim is made. The SAME untimed `dotnet build Mist.slnx` runs before each capture, including each switch. Its complete log is ignored scratch; each result/hash is normalized. The timed ledger subprocess inherits stdout/stderr and runs to completion. Read every summary/failure file and final wrapper result. A nonzero ledger or preparation stops the campaign; contamination is retained and retried with a new label. The perf_counter span includes complete ledger completion and the wrapper's polling latency (at most approximately 0.5 seconds plus process-query overhead), identically in both arms.

Original preservation proof:

```bash
python3 tools/test-ledger/results/e9098e4e-43b7d982/proof_capture.py reviewer-proof
```

This separately builds the solution and standalone probe with zero warnings, then compares full/reduced declaration emissions and diagnostics for all 20 existing cases, two invalid-index controls and three essential-declaration-removal controls. It also checks per-build mutable identity freshness. It does not add tests or change their metadata, iterations, seeds or scheduling. Its output is count/equivalence evidence, not a performance measurement. `preservation.json.gz` holds the complete dictionary-encoded output; use the pinned `profile_extract.expand` decoder. The raw output hash and full preparation/probe transcript are in normalized attempts.

For independent matched review, use NEW labels and a scratch extraction destination, preserving worker inputs:

```bash
python3 tools/test-ledger/results/e9098e4e-43b7d982/switch.py A
python3 tools/test-ledger/results/e9098e4e-43b7d982/capture.py review-full-A A build-inclusive
python3 tools/test-ledger/results/e9098e4e-43b7d982/capture.py review-affected-A A test-only FullyQualifiedName~Mist.Tests.ProgramAnalysis.IntrinsicIndexDecisionTests
python3 tools/test-ledger/results/e9098e4e-43b7d982/switch.py B
python3 tools/test-ledger/results/e9098e4e-43b7d982/capture.py review-full-B B build-inclusive
python3 tools/test-ledger/results/e9098e4e-43b7d982/capture.py review-affected-B B test-only FullyQualifiedName~Mist.Tests.ProgramAnalysis.IntrinsicIndexDecisionTests
python3 tools/test-ledger/results/e9098e4e-43b7d982/switch.py A
python3 tools/test-ledger/results/e9098e4e-43b7d982/extract.py TestResults/MIST-2527/reviewer-attempts.json.gz
python3 tools/test-ledger/results/e9098e4e-43b7d982/collect_probes.py TestResults/MIST-2527/reviewer-probes
```

Repeat the other stratum when the result/noise requires it. Independently audit the negative result and reversion as well as preservation/tiers. `extract.py` reads EVERY raw TRX; checks counters, names, definition/execution mappings, multiplicities, exact time/duration attributes, failure output and full ordered rows; and roundtrips the complete canonical projection through the accepted codec. Original arbitrary TRX definition/execution UUID spelling is canonicalized bijectively to complete definition signatures/duplicate ordinals and per-assembly execution ordinals; all identity relationships and definition/execution ordering remain. It does not discard cases/attempts to fit storage. Failure messages/stacks and unexpected outcomes remain exact. Successful stdout is omitted by the accepted projection; summaries, available seed lines and all raw provenance hashes/sizes/paths remain. Missing fields remain missing. Raw files stay ignored and are not promised durable.

Recompute the worker checkpoint without raw files:

```bash
python3 tools/test-ledger/results/e9098e4e-43b7d982/analyze.py HEAD
python3 tools/test-ledger/profile_size.py e9098e4e533886ceac2b2734c17a5c3422ed6c14 HEAD
```

`analyze.py <checkpoint>` reads normalized tables and the accepted codec/extractor directly with `git show`, reconstructs ordered case/execution records, reconciles complete populations/outcomes and derives every pair/median/range. Check all required bundle paths with `git ls-files --error-unmatch`, and perform the checkpoint's completeness/readback check. The cumulative budget is 8,388,608 unique new evidence-blob bytes across this task's entire history, including deleted/overwritten scripts, not just current files. Do not reuse the original profile's storage exception. No uploads are authorized.

For the bounded owner diagnostic, run `proof_capture.py reviewer-owner owner` after all timing work ends, with no concurrent formatting/build/analysis job. The final wrapper qualifies services again after preparation and records outside activity during the diagnostic. Worker owner1 (missing binary hashes) and owner2 (possible own-format overlap) remain excluded; owner3 is decisive. The original preservation run lacked binary hashes, so preservation2 repeats it with exact identical output and actual hashes. These are named evidence repairs, not new full-suite profiles.
