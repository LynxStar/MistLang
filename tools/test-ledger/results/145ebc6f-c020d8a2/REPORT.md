# MIST-2509: analyzer survey ownership audit

Both native questions have a **Supported, bounded allocation result**, without a retained optimization or elapsed-saving claim. On directly constructed finished owner models, each survey produces equal ordered fields on repeated enumeration but fresh result records. Arrays of those results remain stable within the original scope across subsequent analyses. Scope and source identity prevent reuse across arbitrary models, clone scopes or conversion scopes. Required judgments remain independent and materially allocate beyond survey construction.

This implements only `survey-cardinality-v1`. Independent review and shared delivery remain later workflow stages. No production representation, cache, analyzer algorithm, test, assertion, tier, scheduling or CLI ordering change is retained. All newly tracked files are this reproducibility bundle. Nothing is pushed.

## Provenance and population

Task MIST-2509; run `c020d8a2-57a6-4680-8501-391070cde659`; implementation Session `a41ab840-1e6f-4595-9dd9-28583a3ba908`.

Source and starting/current fetched origin/main are `145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2`. Storm is pinned to `b71f605438263e820b6271123f1eb703af458563`. The snapshot was trusted; no startup backlog/context refetch occurred. `manifest.json.gz` gives exact source hashes, dependency identity, host/SDK and full input-revision delta. There are **19 added test files and no Source changes** since inventory source `e96cffad89ff93547eb76c90e9b298da4ede3c16`. No full-suite population or elapsed equivalence is inferred for those additions. `global.json` is absent; the supplied SDK is 10.0.113/runtime 10.0.13 on macOS arm64.

Reuse, without copying or reprofiling:

- Accepted baseline `9c9f8dee34ee02a30b250b3aecb74d0223ce3651:tools/test-ledger/results/2f66b1d1-cea02fd4/`.
- Accepted inventory `e46ddd5777a9901026bde8fe317607fa295f9872:tools/test-ledger/results/9c9f8dee-f3717105/`, including `survey-probe.json.gz` and `ANALYZERS.md`.
- Accepted Roslyn audit `2c26f37de73fa752b5bc1c99b37a9ffbde4df1e7:tools/test-ledger/results/44314c04-5601f3bf/`, delivered via `102b473c`.

The accepted three-scope runner probe's nine enumerations per producer are historical count evidence on its exact input. Current producer, runner and consumer source is unchanged from the inventory source. That count is not a cardinality, cost, or current-suite timing estimate. The historical combined inclusive rule times (14.2346302 s for declaration-site consumers; 10.8200566 s for predicate consumers) overlap other activity and are not divided by nine or added into wall savings.

Native provenance remains separate:

| Native key | Captured identity | Original input/provenance |
| --- | --- | --- |
| opportunity-declaration-site-surveys-analyzers | `86ef81c6-61ab-4830-8c9a-1c7acdf86005`, revision 5 | `e96cffad89ff93547eb76c90e9b298da4ede3c16`; MIST-2467 inventory run `f3717105-625a-4b33-9e29-1fbff8801ded` |
| opportunity-declared-predicate-surveys-analyzers | `b96466c7-a000-4c1b-8470-f05397729191`, revision 5 | Same source and inventory, own producer/consumer evidence |

No native lifecycle, lease, task kind, finding or owner decision is changed. MIST-2508 is independent and was neither used as a prerequisite nor inspected/modified.

## Direct owner inputs and equivalence

`probe/Fixture.cs` constructs two independent source-equivalent models, A and B, directly. There is no lexer, parser, binder, compilation driver, ambient-provider load, Roslyn compilation or child process inside the probe's analyzer work. The standalone executable is measurement tooling, not a new xUnit test or a suite case. Its bounded repeated jobs measure owner-domain work; no test pyramid migration occurs.

The fixture contains every `DeclarationSites` site kind: fields/static fields, property, indexer/indexer parameter, method parameter/result/receiver, operator parameter/result, constructor result, cast result, local function parameter/result, lambda parameter and explicit/moving locals. It includes a real Task-shaped shell over the owned result to exercise async result unwrapping. Body nodes are walked with the analyzer's own `BodyWalker`.

Predicates include a single alias, a union alias with two refined constituents, dependent type/alias/method parameters, anonymous versus named/unbound parameter refinements, indexer, constructor, operator and cast signatures, projected/specialized/derived/bodiless callable controls, extension signatures with and without bodies, and local functions. Malformed regex and a private property with no getter give observable independent refusals. A synthetic generic-local metadata control is deliberately ignored by this producer: local-functions Requirement 3.8 refuses generic locals with MIST0370, so this is not evidence of a missing valid-language survey or a new defect.

Source boundaries include Self, Reference and Standard assemblies, plus a foreign ambient control excluded by `SourceTypes`. The ambient fixture entry is cleared inside this private process after source selection; no other process or checkout is touched. Source/clone declaration syntax is intentionally shared, while cloned bodies, conversion bodies and the independently built B model have their own identities. The scope constructor follows the runner's partition: conversion body first, program excluding clone-owned bodies/types, clone excluding the already analyzed conversion. An empty scope is additional tooling control.

All field-level model inputs, source text, identities, scope lists, roots, extensions and body graph nodes are retained in normalized data. `Observe.Graph` reads instance fields without invoking model getters or upstream stages. Value types are inline in the final schema; references have IDs with complete resolution. Lazy/delegate execution state is explicitly described rather than evaluated. The frozen construction code supplies that excluded execution state. The verifier establishes complete input-graph isomorphism for A/B after remapping IDs and their A/B labels, not just matching type names.

| Scope, per model | Declaration sites | Predicate rows | Distinct predicate objects | Distinct predicate sites |
| --- | ---: | ---: | ---: | ---: |
| Program | 39 | 21 | 3 | 18 |
| Clone conversion | 6 | 1 | 1 | 1 |
| Cloned type | 6 | 2 | 1 | 2 |
| Empty | 0 | 0 | 0 | 0 |

Three explicit identity enumerations in each of eight scope captures give **24 per producer per capture file**, separate from initial materialization, later lifetime checks and allocation jobs. Each repetition has a fresh context over the same scoped `AnalysisModel`. Every declaration record and predicate record is fresh across enumerations; predicate-site records are also fresh across enumerations, while several outputs legitimately share one predicate site within an enumeration. Type, syntax, predicate and owner references remain equal within the scope. Ordered fields, source membership and independently repeated diagnostics are equal between A/B after the identity mapping.

`DeclarationSites` skips cloned and projected member types and callable declarations lacking a node or having `SourceDeclaration`, `IsDerivedClone` or projected modifiers. Its body path still contributes clone/conversion local declarations. `DeclaredPredicates` traverses signatures without those same filters. Reusing one producer's population for the other is falsified. Reusing a survey across scopes is also falsified: conversion and clone declaration counts happen to be equal but their local names/anchors/owners differ; predicate counts differ. Scope restrictions and extension-body assembly ownership are retained, including null assembly for a bodiless extension.

## Allocation controls and bounds

Both complete captures use the campaign's `/tmp/mist-performance-runner.lock`, successful untimed solution and probe builds, idle dotnet/testhost/MSBuild prechecks, a second precheck after preparation, 0.1-second outsider sampling and final checks. Both have no observed competing measured process. No busy deferral or aborted measurement occurred. Compiler service processes are outside the campaign's existing busy-process filter. Sub-sampling competition cannot be excluded; no elapsed-speed claim is made.

Identity/refusal passes precede measurements, so source hashes and scope boundaries are warm. These are prepared repeat costs; no cold-start cost is claimed. The owner thread stays thread 1. Each operation has one discarded 16-invocation warmup and five retained 16-invocation samples, all preserved: 84 groups, 504 rows, 6,720 measured invocations plus 1,344 warmup invocations per capture file. Model construction, preparation, snapshotting, reflection/delegate binding, JSON, action/array allocation and per-judgment fresh context preparation occur outside the measured interval. Allocation uses `GC.GetAllocatedBytesForCurrentThread`; timestamps and all three global collection counters are retained separately. GC counters are contextual, not additive exclusive cost. `DOTNET_TieredCompilation=0` applies only to this isolated tool; the existing suite configuration is untouched.

An empty delegate with the identical counter/timestamp/loop instrumentation allocates zero bytes. Traversing each retained array allocates zero bytes. Streaming counts consume each output without `ToArray`; materialization is measured separately. Pure producer counts are stable across all five samples and both captures:

| Scope | Declaration stream B/call | Declaration materialize B/call | Predicate stream B/call | Predicate materialize B/call |
| --- | ---: | ---: | ---: | ---: |
| Program | 12,552 | 12,888 | 11,672 | 11,864 |
| Conversion | 3,352 | 3,424 | 488 | 520 |
| Clone | 3,352 | 3,424 | 1,928 | 1,968 |
| Empty | 336 | 336 | 208 | 208 |

For this exact three-scope fixture, three streaming traversals allocate **57,768 B for declarations** and **42,264 B for predicates**. One materialization per scope allocates 19,736 B and 14,352 B respectively; three array reads allocate zero. The conditional arithmetic differences are **38,032 B** and **27,912 B**. These are bounded source/fixture estimates of avoidable survey preparation if an equivalent immutable scope-owned representation were separately authorized. They are not an implemented saving, a lower bound for another population, total retained heap size, or whole-suite allocation/time savings. Holding arrays extends wrapper lifetimes and has an unmeasured peak-heap cost. Empty-output traversals also allocate: cardinality alone cannot price a survey.

## Judgments, residuals and preservation

Six full original rules run in production-relative order, each twice with fresh diagnostics/analysis state in both models. Program-scope findings per invocation are Accessibility 18, DeclarationShape 19, Regex 21, TupleDiscipline 6, DeclarationTier 18 and AsyncResult 3. Clone and conversion each report one tuple and one declaration-tier refusal; other findings are suppressed at the directly built restricted syntax boundary. Empty scope reports none. Every ordered occurrence, number, message, severity, stage, anchor, related/frame/cause and argument projection is retained. These fixture-specific refusals do not replace existing rule tests or prove arbitrary clone syntax closure.

The final capture's program-scope allocation medians are:

| Rule | Full rule B/call | Prebuilt survey decision loop B/call |
| --- | ---: | ---: |
| Accessibility | 92,432 | 77,136 |
| DeclarationShape | 100,048 | 68,136 |
| Regex | 167,576 | 115,728 |
| TupleDiscipline | 56,712 | 6,576 |
| DeclarationTier | 167,464 | 35,736 |
| AsyncResult | 31,176 | 4,968 |

Full-rule ranges, every sample, GC observation and timestamp remain in the derived inputs; a few predicate-rule samples have small additional allocations. Full-rule rows include reporting and non-survey work, followed by diagnostic-array count extraction. Decision loops for accessibility and shape bind their actual private predicate functions once outside measurement; shape's purity construction is outside that decision interval. Regex decision rows walk predicates and call regex validation without reporting. Declaration decision rows call the actual three decisions and retain a checksum, without source guards/reporting. Consequently these columns are **not interchangeable arms**, and their difference is not an exclusive survey cost or candidate gain. They explicitly separate producer preparation from required decisions/reporting and other rule work without attributing all rule cost to the producer.

Two further controls give 392 B per context shell and 23,432 B per program-scope preparation (other scope values retained). They measure this fixture's runner-shaped context/walk/model setup, not the complete runner or common-runner campaign residual. Full runner graph setup, closing inference, other rules and arbitrary source input sizes are outside these numeric claims.

Retained arrays are re-read after other scopes/models and after graph controls: field/reference/order/source-membership snapshots are unchanged and fresh re-surveys remain value-equal. Input graph differences in the final capture are only **18 SourceText.ContentHash lazy fills per model**, checked against SHA-256 of the unchanged retained text. No semantic declaration, predicate, field, root or scope changes. Lazy/delegate execution state is not a deep immutability proof. Source contracts require finished models to be read-only; records are shallowly immutable and retain model/pattern/syntax references, so any future reuse must stay within that finished model's scope lifetime. No global sharing, mutable-model sharing or cross-compilation cache safety is established.

Graph controls verify the same body/model returns the same graph, independent models have different graphs, and disposing each entered graph scope restores the prior ambient owner. They do not infer cross-clone graph equivalence. `ProgramAnalysisRunner` and `FlowGraphs` are unchanged, so graph ownership, expression failures, independent rule order, disposal and existing scheduling remain production-owned.

The preservation map is byte identity for all existing `Source/`, `Test/`, samples and CLI files. Thus every existing assertion, case, property iteration, diagnostic guard, fresh-state boundary, disposal, collection annotation, CLI build dependency and order is preserved. No candidate/reverted production identity exists: baseline and retained production are the source commit above. No new product failure or flaky-test sighting occurred.

## Per-native disposition and distinct mechanisms

For `opportunity-declaration-site-surveys-analyzers`, the repeated immutable-field preparation hypothesis is supported on this fixture; model-wide or cross-scope reuse is falsified. **Next question:** if separately authorized, can a scope-owned immutable survey preserve all declaration fields/anchors and independent async/tuple/tier reporting while avoiding the measured repeated preparation, with acceptable retained lifetime? A retained change would still require the approved contemporaneous whole-suite comparisons and independent review; no gain is promised here.

For `opportunity-declared-predicate-surveys-analyzers`, the repeated preparation hypothesis is independently supported; caching only by predicate identity or borrowing the declaration-site filtering is falsified. **Next question:** can a scope-owned immutable sequence preserve each constrained name, owner, assembly, reach and signature ordering for independent accessibility/shape/regex judgments, without extending mutable model or inference state? The 21 rows over only three predicate objects show why a predicate-only deduplication cannot replace the survey.

Every distinct evidenced refinement is returned for coordinator reconciliation, all at source/input `145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2`, with raw provenance `decisive-final.json.gz`, construction in `probe/Fixture.cs`, and source hashes in `manifest.json.gz`:

- **Per-enumeration iterator/record preparation, including empty output.** Zero-allocation controls versus positive streaming rows corroborate both native mechanisms. Source iterator/LINQ/signature construction explains the cost, but no per-allocation-stack breakdown is invented. Next: separately attribute wrapper versus iterator/display preparation if required for a concrete authorized design.
- **One predicate, several declaration meanings.** Alias union/site grouping and the 21/3/18 row/predicate/site cardinalities demonstrate distinct owners/names/reach over shared predicates. Next: retain full ordered rows rather than deduplicating judgments by predicate object. This refines the predicate native item, not a confirmed product defect.
- **Scope-local populations with unequal filters.** Equal declaration counts in clone/conversion do not imply equal rows; predicates see callable forms that declaration sites exclude. Next: retain scope/model provenance as a prerequisite for either producer's future representation work.
- **Unavoidable independent decision/reporting work and context preparation.** Prebuilt decision loops and full rules remain positive allocation populations; context/walk controls are distinct from producer streams. This refines the existing `opportunity-common-runner-setup-analysis` relationship. Next: attribute only the setup owned by that opportunity, without absorbing rule work or multiplying historical inclusive times.
- **Materialization/lifetime tradeoff.** Measured one-time arrays have their own positive cost and keep shallow references live. Next: assess actual owner-lifetime/peak-heap consequences if reuse is authorized. This is a constraint of the two existing survey mechanisms, not a delivered cache or a new performance claim.

For each mechanism, expected work reduction is conditional on preserving its named owner/input requirements; elapsed impact remains unknown. The conditional bounds above apply only to the two survey producers on this fixture.

No additional product defect, ownership policy decision or independent unassigned implementation was discovered. Generic-local exclusion and source-hash memoization are explanatory controls, not new obligations. Useful campaign questions remain open; this bounded stage does not exhaust the campaign.

## Attempts, extraction and checks

The initial setup build produced CA1822 in the probe serializer; it was fixed by making that method static under the assignment's explicit warning-fix authority. All recorded preparations then build the solution and tool with zero warnings/errors. The first complete capture is retained unchanged. Its snapshotter represented boxed value fields as new reference IDs, which cannot prove reference mutation. The final capture fixes only that evidence representation, adds graph controls and exercises actual async Task result unwrapping. All original probe sources are retained losslessly and validated against their captured hashes in `initial-probe-sources.json.gz`. The final probe source is tracked directly. The same producer cardinality/allocation results reproduce. One manifest-script check initially assumed a nonexistent `global.json`; it was corrected to record absence. These are tooling corrections, not fail/pass product tests.

`audit.py collect` validates each raw JSON hash, lossless semantic roundtrip and all retained inputs/rows, then derives the entire result. No XML/TRX is produced by this standalone probe; the accepted TRX extractor is neither changed nor falsely claimed applicable. Normalization retains every JSON field and ordered row, including warmups, GC/counter/tick data and source graphs. Raw JSON and build/format logs remain ignored scratch. Raw paths/hashes are provenance, not durable access; normalized gzip inputs and exact source code are the durable reproducibility contract.

`audit.py check` verifies reference resolution, complete input isomorphism, scope cardinalities, all 15 declaration kinds, fresh wrappers with stable fields/order, A/B/refusal equivalence, lifetime stability, the sole source-hash memoization exception, owner-thread samples/checksums, zero-allocation controls, graph ownership/disposal, preparation results and clean measured prechecks. `readback` reconstructs every bundle blob via `git show`, executes the verifier from those Git bytes, recomputes all derived gzip bytes without raw files and checks every source hash against the recorded source commit. Final execution/checkpoint and size results are in the Session report.

`dotnet format Mist.slnx --verify-no-changes` exits 0. Both capture preparations build the solution and probe with zero warnings/errors. `git diff --check` and unchanged Source/Test/submodule checks are required before the local checkpoint. No unfiltered suite rerun is required for this evidence-only tooling: accepted profile/inventory are reused only for their original source/population/schema; the new decisive probe supplies the new evidence. No full-suite speedup or regression result is claimed. `BYTE-INVENTORY.md` and `size.py` account for every new evidence file and cumulative unique blobs below 8,388,608 bytes. No upload permission is assumed and no attachment is used.

Independent review must rerun the final decisive probe, validate normalization against its own raw JSON (including every identity/measurement row), recompute this checkpoint from Git, audit the source/filter/lifetime limits and return an assessment through the review stage. `COMMANDS.md` provides a fresh scratch route that does not overwrite these captures. Shared delivery alone may publish the accepted checkpoint to configured origin `refs/heads/main` by normal non-force push; no PR or other branch is authorized.
