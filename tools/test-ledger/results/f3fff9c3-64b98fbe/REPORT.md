# MIST-2511 backend branch ownership audit

The bounded `branch-ownership-v1` question has a supported attribution result. The focused owner closure passes **83/83 cases** and observes **29 Compile calls**, including two early refusals, 27 parse/create/Emit paths and 25 successful outputs. Core metadata references are already process-shared. Syntax, additional references, output/deployment and failure paths have different caller contracts; a uniform shared compiled artifact or skipped Emit cannot preserve them. No optimization or elapsed saving is claimed or retained.

This is the implement step only. The checkpoint contains research tooling and complete normalized evidence; independent review and delivery are later stages. No source, test, dependency, assertion, tier, scheduling, ownership, disposal, output policy or CLI ordering change remains. Nothing is pushed.

## Identity and accepted reuse

Task `MIST-2511`; run `64b98fbe-0c1b-4e2f-85c7-64aff0d5fe0f`; Session `bba61823-eae6-405d-af5c-d7a159f4e782`. Assigned native `opportunity-backend-inprocess-compilation-tests`, ID `a08e2da9-0ae4-4eb8-b8b0-059ff4cfc1cf`, captured revision 7. Parent/origin native is `developer-wait-baseline`, ID `9ff8202f-5f91-4674-b74c-3da0c8cdc920`.

Actual starting HEAD and fetched configured origin `refs/heads/main` are `f3fff9c39da10980a1a0c39a5585fe5f8cd72afb`. Storm is initialized at the exact pinned `b71f605438263e820b6271123f1eb703af458563`; no dependency changes occur. SDK 10.0.113/runtime 10.0.13, Darwin arm64, Python and host identity are retained in `observations.json.gz`; no global.json exists. Polling watcher and disabled MSBuild node reuse are explicitly 1. Capture commands/binaries, source hashes, original/patched/restored bytes and every ordered attempt are retained.

Reuse without copying accepted captures:

- Baseline MIST-2459, source `2f66b1d1e3f758cd45e3281fde05699789ef8840`, run `cea02fd4-2830-4159-97d6-43b3639d8b8d`, implement Session `22b94114-7695-46f9-8dc7-0747b8a7e2e5`, accepted/delivered `9c9f8dee34ee02a30b250b3aecb74d0223ce3651:tools/test-ledger/results/2f66b1d1-cea02fd4/`.
- Inventory MIST-2467, source `e96cffad89ff93547eb76c90e9b298da4ede3c16`, run `f3717105-625a-4b33-9e29-1fbff8801ded`, delivered `e46ddd5777a9901026bde8fe317607fa295f9872:tools/test-ledger/results/9c9f8dee-f3717105/`.
- Caller audit MIST-2496, reviewed `e23f317d8f57db8b10c9f94dae4e963b01d529e7`, delivered `145ebc6f:tools/test-ledger/results/44314c04-d5dead48/`.
- Direct Roslyn MIST-2497, reviewed `2c26f37de73fa752b5bc1c99b37a9ffbde4df1e7`, delivered `102b473c:tools/test-ledger/results/44314c04-5601f3bf/`.

The accepted inclusive Compile 35/62.258562s, Transpile 43/41.657519s and CoreReferences construction seven times select this question. They overlap work/processes and are neither current totals nor additive saving. Their durable counters omit per-call timelines/parent IDs; no exact historical case/CLI split can be recovered by subtracting the new 29 calls from 35. Direct Roslyn's accepted 74/324/416 and 184-case population remains separate.

`source-map.json.gz` records 2,753 main-repository source/project/grammar hashes and every selected/related source contract. All **31 selected files are byte-identical to original profile source**, and their complete case/outcome multiset matches the historical 83-case subset. Later test additions are outside this closure. Five backend bridge-file changes since profile source can affect emitted inputs, so historical full-suite timings/output equivalence are not inferred. Storm's accepted direct population is pinned by its unchanged gitlink. Source deltas and exact comparisons to profile, inventory and reference-audit revisions remain in the input.

## Population, purpose and branch observations

`CALLERS.md` supplies every caller's assertion purpose, options and original static/Lazy/fixture/fresh-driver lifetime. `derived.json.gz` retains every call, full stack, options, branch counts, source/ref inputs and caller join. The sole production Compile caller is `CSharpEmitterV2.Emit` after a successful Transpile. The closure includes all existing real CompilerDriver/explicit-emitter/direct-driver caller files, plus their early-refusal cases. ScriptedDriver tests are explicitly excluded; transpile-only callers, direct Roslyn and CLI subprocess helpers have separate source maps and accepted evidence.

| Observed work in active focused capture | Count / contract |
|---|---:|
| Existing cases / selected classes | 83 / 31; all pass |
| Compile entries / reference plans | 29 / 29 |
| Planner cycle refusal / no-C# refusal | 1 / 1 |
| Source acquisitions / nonempty parse batches | 28 / 27 |
| Parsed C# files / acquired bytes / content hashes | 301 / 14,932,034 / 43 |
| Initial compilation creation / Emit attempts | 27 / 27 |
| Emit refusal / deleted partial DLL | 2 / 2 |
| Successful Emit / runtimeconfig / deployment plan | 25 / 25 / 25 |
| Process-static core construction / shared references | 1 / 167 |
| Additional retained initial reference objects | 149 |
| Successful file-copy operations / planned source bytes | 149 / 8,448,768 |
| Nonempty facade writes | 2 |

All counts are owner work or retained identities; no elapsed, allocation, GC or overhead measurement uses them. Parsed byte equality excludes paths/options and is not a sufficient syntax-cache key. Initial ordered references have the identical 167-object core prefix in every compilation; additional retained objects are per call. Two InteropFixtures uses and three Newtonsoft.Json uses retain distinct objects for equal path/image/properties inputs. Retained objects are not an upper bound on factory calls through a collaborator's lazy enumeration. Facade image references append afterward and are outside the 149 initial additional-file-reference observations.

One `ReferencedManifestDependenciesTests` framework case accounts for **140 of 149 copies**, from `Microsoft.AspNetCore.App.Ref/10.0.13/ref/net10.0/` into its fresh bin. All focused deployment plans report zero runtime assets: these are reference-path copies, distinct from packaged runtime-asset claims. The XML/framework-resolution assertion and successful compilation remain intact; this does not grant authority to change deployment policy or remove production copies. Nine other copies belong to facade consumers, external assemblies, interop fixtures and Newtonsoft.Json callers. The source/byte/copy volume is not physical disk traffic or a critical-path estimate.

Lazy progress capture and class-fixture compilation remain shared by their original consumers. Synchronous stack frames do not supply execution/property-trial IDs, and a first consumer does not exclusively own initialization. The 29/301 observations cover the selected in-process closure only. CLI builds/runs, MSBuild in GeneratedProjectNullabilityTests, generator-produced trees, external runtime work and full-suite co-scheduling are not attributed as additional backend calls or per-case time.

## Decisive positive and negative controls

The complete standalone capture passes **18 checks over 12 backend cases**, using direct C# owner inputs, plus two direct-Roslyn reference-fixture emits and four runtime launches. It creates no new regression tests or upstream Mist-generated programs. Complete sources, ordered inputs/results/diagnostics/stdout/stderr/exits, branch observations and partial failed attempts are preserved.

- No C# refuses before parse/create/Emit; an external assembly referring to the root refuses before source acquisition. Emitted-file count remains carried by the result.
- Invalid C# reaches Emit and removes the partial DLL. A warm invalid Emit removes the prior DLL but retains prior runtimeconfig; a warm early planning refusal leaves prior DLL/output untouched. Fresh-bin emptiness must not be generalized to every failed compile.
- Library and executable outputs both write runtimeconfig. The executable launches with exact `owner-control` stdout. Planned ASP.NET-marked paths select the frameworks form even when that additional path is absent; this is a source-backed branch observation, not a new product policy or defect implementation.
- A present Support reference plus an absent path compiles and runs with `reference` stdout; missing additional files are filtered from compilation. Repeating the same source/bin/reference skips the already-current reference copy while still compiling/emitting.
- A managed runtime asset replaces the reference copy even with existing output, producing `runtime` stdout. A missing native asset contributes no deployed claim. A blocked destination exercises swallowed copy IOException while the backend reports success. Counted runtime-asset claims and copy success are distinct contracts.
- The existing two facade cases independently pass exact exported-type assertions for origins versus no origins, including emitted/support/nested names. Their two facade writes and metadata inputs remain preserved.

These controls reject substituting a successful cached result for negative/runtime/fresh-output/asset behavior. They do not prove a global immutable cache safe or identify a useful elapsed saving. The accepted Roslyn alias/version/path-replacement/ownership controls remain prerequisites to any future reference reuse proposal; this task does not repeat or override their policies.

## Preservation, execution and limitations

The observer returns original objects/results, records each call through its own disposable scope and retains per-process row order. Source acquisition and reference hashing add observation work; no overhead percentage or per-caller time is inferred. Existing Source/Test files are restored byte-for-byte; default xUnit scheduling within the focused closure, assertions, all cases/property declarations/seeds, diagnostic/failure guards, process order, fresh mutable state, per-class CompilerDriver ownership and disposal remain unchanged. No full-suite population/timing equivalence is claimed from a filter.

The initial observer build and final unique-object/reference-properties observer build pass with zero warnings/errors. The initial control build has one **CA1820 error and zero warnings**; its empty-string check is corrected to Length. The first standalone run fails because a repository path containing spaces was supplied as an unquoted Arguments string; it is corrected to ArgumentList. Both failures, partial control rows and complete prior tool sources/hashes are retained. They are tooling faults, not product-test flakes. No product test fails in this investigation.

Campaign lock/prechecks/monitoring and every busy deferral are retained. The active 83-case capture starts with no foreign dotnet runner; later host work can still appear and is retained. Repeated unrelated jobs and reusable-node services delay subsequent commands. Two owned **prelaunch waiters** are stopped to refine count-only admission; no foreign process is stopped. Later count/outcome commands retain foreign-at-launch/during activity and separate idle reusable-node CPU/flag samples. They hold the campaign lock but permit explicit count-only concurrency. No elapsed/allocation/GC/overhead comparison is authorized by that mode. The full unfiltered suite is not reprofiled; accepted evidence is reused only at its recorded scope/revision.

`observations.json.gz` preserves every ordered attempt and complete TRX definitions/entries/results/counters/outcomes/timestamps/durations/failures; every JSONL branch row, control row and raw input hash; source patches and tool corrections. Unchanged accepted `profile_extract.py`/`profile_codec.py` reconcile every raw result attribute, definition node, mapping, multiplicity, outcome and counter. Three other full-suite assemblies are intentionally absent from the focused project capture and explicitly listed. Raw successful test stdout/full logs/XML remain ignored; decisive native messages and control stdout are durable normalized inputs. `SCHEMA.md` states exclusions and default-array normalization; raw hashes are provenance, not archival access.

The restored solution build passes with zero warnings/errors; both focused ledger runs pass 83/83 with the complete historical 83-case subset unchanged; format and diff checks pass. Instrumented ledger: `TestResults/ledger/20261210-210749/`; restored ledger: `TestResults/ledger/20261210-212416/`. Their summaries/failures and raw provenance are retained in normalized data. A collector invocation initially rejects a relative scratch path; resolving it before normalization fixes the tool, and the prior source is retained. All 20 capture requests, including seven busy deferrals, two stopped prelaunch waits, two tooling failures and nine successful commands, remain in the data. Final Git-readback/checkpoint results are recorded in the Session evidence. `audit.py check/readback` recomputes from Git-readable complete inputs and checks all 2,753 source hashes; `summarize.py check/readback` recomputes every work/identity/volume number. `BYTE-INVENTORY.md` and `size.py` account for all new unique evidence blobs across task checkpoints within 8,388,608 bytes, without an inherited storage exception or uploads.

## Native result, distinct mechanisms and next questions

For `opportunity-backend-inprocess-compilation-tests`, the bounded **branch/caller/required-work attribution is Supported**. Already-cached core preparation is confirmed; uniform compile/result reuse is rejected by distinct options/inputs and negative/runtime/asset controls. NoGain/Improved or a wall-saving estimate is not established. Useful campaign questions remain; this stage does not change native lifecycle/leases or claim routine exhaustion.

Each mechanism below inherits the exact source/input `f3fff9c39da10980a1a0c39a5585fe5f8cd72afb`, pinned Storm, parent/native/task/run/Session provenance above. Durable evidence is this bundle's `observations.json.gz`, `derived.json.gz`, `summary.json`, construction/extractor scripts and source-map, with accepted original profile/inventory provenance above. They are research observations for coordinator reconciliation, not a new repository work queue or permission to implement them.

| Distinct evidenced mechanism | Observed cost, preservation constraint and next useful question |
|---|---|
| Repeated generated C# acquisition/parsing | 301 source occurrences, 43 content hashes and 14.9 MB acquired. Reuse remains conditional on exact path/parse options, diagnostics and fresh compiler ownership, not content alone. Next: identify the minimal owner-local repeated exact input, including source locations, before any separately authorized preparation prototype. Elapsed impact unquantified. |
| Per-call additional metadata preparation beside cached core | One 167-object core set; 149 retained additional objects, including repeated InteropFixtures/Newtonsoft inputs with fresh identities. This refines the backend native population separately from direct Roslyn. Next: count factory/enumeration work only if required for a concrete ownership-safe proposal; retain ordered properties/image/version/owner constraints from accepted reference controls. No allocation or timing reduction inferred. |
| Framework-reference deployment to fresh output | 140 successful copies in one framework caller, within 149 total and 8,448,768 planned bytes. Fresh bins and runtime/deployment policy are independent contracts; no mutable output sharing is permitted. Next: an owner-approved clarification/probe of framework reference versus runtime implementation deployment, with exact output/failure/runtime requirements, before any change. |
| Runtimeconfig and freshness/asset branch work | 25 runtimeconfigs including libraries; controls separate warm-copy skips, managed override, missing asset and copy refusal. Next: preserve the caller's actual output/runtime contract when investigating repeated preparation; claim counts/volume only until comparable controls exist. |
| Facade and failure/refusal work | Two facade writes, two Emit failures and two earlier refusals have different input/output semantics. Origin/no-origin export assertions, native diagnostics and fresh/warm cleanup cannot be replaced by generic success setup. Next: keep these named negative controls for any later authorized harness proposal rather than infer unnecessary work from assertion names. |

Core sharing, facade/refusal paths and existing unasserted output checks are bounded explanations/refinements, not new product defects. MIST-2461/MIST-2462 remain separate Unverified observations and are neither implemented nor promoted. All newly evidenced mechanisms, including the framework copy concentration, are returned for coordinator duplicate/catalog checks and native registration where distinct. Future useful probes belong in campaign next-question evidence; there is no completion blocker or essential storage decision in this bounded audit.

Independent review must rerun decisive positive/negative probes, audit source restoration/caller/tier/ownership and count-only runner limits, validate the new JSONL/control normalization against reviewer-owned raw, and recompute Git readback/size. `COMMANDS.md` supplies fresh scratch/output instructions that preserve this checkpoint. Shared delivery alone may publish accepted evidence to configured origin `refs/heads/main` by normal non-force push; no PR or other branch is authorized.
