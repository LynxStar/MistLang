# MIST-2508: Roslyn syntax lifetime and immutable inputs

The bounded evidence-only investigation is complete. Unconditional lazy-to-eager equivalence is **rejected**: evaluation counts/order and observable exception/cancellation behavior differ. Exact immutable tree reuse is **supported within the captured host/tool/input boundary**, with three identified constant-source keys; a retained cache's initialization/cancellation/diagnostic-order contract and elapsed benefit remain unproved. No optimization, dependency change, test migration or publication occurs. Independent review and delivery remain separate workflow stages.

Task/run/session: MIST-2508 / `577847ce-821d-40b1-a751-2a86081493bf` / `735ba5c4-d4c4-4eb1-8cb9-f5af14c98470`; mode `lifetime-inputs-v1`. Work starts on actual fetched `origin/main` = `145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2`, pinned Storm `b71f605438263e820b6271123f1eb703af458563`. No source checkout outside the supplied isolated worktree is modified. The checkpoint contains only standalone research tooling and evidence. See [commands/schema](COMMANDS.md), [complete helper/lifetime map](PRESERVATION.md), `manifest.json`, `extraction-validation.json` and [byte inventory](BYTE-INVENTORY.md).

## Reused evidence and population

Accepted full-profile evidence is `9c9f8dee34ee02a30b250b3aecb74d0223ce3651:tools/test-ledger/results/2f66b1d1-cea02fd4/`; inventory is `e46ddd5777a9901026bde8fe317607fa295f9872:tools/test-ledger/results/9c9f8dee-f3717105/`; direct-Roslyn audit is `2c26f37de73fa752b5bc1c99b37a9ffbde4df1e7:tools/test-ledger/results/44314c04-5601f3bf/`, delivered through `102b473c2f77ddf7ac12c1bb80641c95bf1b5350`. That audit's actual source/input revision is `44314c04628c6b68864c4110b6f78a50319fc22d`, with the same Storm pin. All 17 direct-call files are hash-identical at this source. Nine other Test files differ; their names are retained in the manifest. No production source delta is present. The accepted 184-case population and assertion map therefore apply to these selected helpers; the earlier full-suite timing does not silently extend to the enlarged suite.

Known 416 parse evaluations, 55 exact keys and 198 unretained objects are reused, not recounted through another suite run. New work supplies the missing lifetime partition, exact-content/ownership controls and owner-thread allocation observations. There is no new TRX or ledger execution. Raw standalone JSON and build logs stay ignored under `TestResults/syntax2508/`; raw hashes are provenance, while complete normalized observations and earlier accepted Git evidence are the durable analysis inputs.

The disjoint partition is:

| Accepted parse work | Count |
| --- | ---: |
| Objects absent from their helper's returned compilation, within the same call | 198 |
| Retained tree occurrences | 217 |
| Intentional standalone generated-AST diagnostic parse | 1 |
| Total | 416 |

The 217 retained occurrences partition further into **55 first uses per process/exact key** and **162 cross-compilation repeats**. Thus `198 + 55 + 162 + 1 = 416`; this is an object/lifetime partition, not additive savings. Hosts/processes remain distinct, even when source text matches. Every event, exact key, helper, process, ordered compilation membership and role is available in `inputs.json.gz`, with every key's own conditional disposition/next question in `keyMap`.

## Native result: opportunity-lazy-syntax-enumeration-roslyn-helpers

Native ID `22d2de4d-2f7e-435f-9490-7d370bd264e4`. **Rejected as an unconditional equivalence claim; supported only for ordered tree contents on the captured fixed valid inputs.** No retained candidate is justified by this result.

The three helpers construct five non-null source strings in an array before compilation. Fidelity has two lazy class-owned assemblies, RuleLiteral one; SyntacticPredicate has thirty fresh compilations/assemblies. The necessary fixture work is preserved. The discarded parse objects are specifically 12 / 6 / 180, respectively. MemoizationEmitter and MemoizationTransparency already construct eager tree arrays; their four distinct input sets are ownership and counterfactual controls, not another observed discarded-work population.

The standalone Roslyn 4.12 probe replays all twelve distinct source sets belonging to the three lazy helpers, plus those four eager-helper sets: **16 sets / 80 ordered trees**. Every set has identical full-source hash, structural node/token hash, effective/specified language version, kind, documentation mode, feature/symbol list, file path, encoding, checksum algorithm and checksum between arms. Each lazy replay evaluates ParseText eleven times and retains five objects; eager evaluates five times and retains all five. All Emit operations succeed; all compilation/Emit diagnostic **multisets**, including final source-tree identity, message, severity, path and spans, match. This is stronger than empty-diagnostics inference.

Exact diagnostic ordering does **not** have passing evidence: **14 of 16 final paired diagnostic arrays differ in order**, despite identical multisets. Initial and intermediate counts are 11 and 15, and all ordered rows remain retained. These are hidden CS8019 unnecessary-using diagnostics in valid generated source. No source/control shows an error/warning content loss. Default Roslyn concurrency remains untouched. The probe does not causally attribute order variation to materialization; no lazy/lazy baseline-order characterization was run. An exact ordered-diagnostic contract consequently remains unproved.

Both Roslyn 4.12 and 5.0 execute eight adversarial scenarios in both arms, retaining complete enumeration/parse/reference-argument/create/disposal traces:

| Source behavior | Lazy result | Eager result |
| --- | --- | --- |
| Stable repeatable input | Three enumerations, eleven parses | One enumeration, five parses; same returned ordered sources |
| Single-use iterator | Second enumeration throws InvalidOperationException | Succeeds |
| Stateful iterator | Later enumeration's source values retained | First enumeration's source values retained |
| Throw on first enumeration | Same exception type/message, after Create entry | Same exception type/message, before reference-argument/Create entry |
| Throw on second enumeration | Throws | Succeeds |
| Cancel on second enumeration | OperationCanceledException | Succeeds |
| Null first parse string | ArgumentNullException after Create entry | Same exception before Create entry |
| Cancel ParseText token in advance | OperationCanceledException after Create entry | Same exception before Create entry |

Iterator finally/disposal events are retained in every path. These adversaries deliberately broaden the fixed helper-input domain to falsify generality; no claim is made that the actual helpers accept arbitrary iterators or cancellation tokens. The actual helpers use no cancellation token, so their current valid input domain is narrower. One-time materialization necessarily reduces evaluation count and changes where eager work occurs; it cannot meet a literal requirement to keep the lazy evaluation trace identical.

Thirty-six final AB/BA/AB owner-thread allocation pairs cover the twelve affected input sets. The combined default ParseText + Create region with prepared references allocates **8,491,520–8,885,736 fewer bytes** in the eager arm per replay; median difference **8,506,208 bytes**. A separate parse-only replay of each observed eleven-versus-five schedule gives **8,492,800–8,886,856 fewer bytes**. All 72 matched no-parser schedule rows and ten empty allocation-read brackets per host allocate zero bytes. Setup, reconstruction, source generation, references, snapshots, diagnostics, Emit and observer lists are outside these regions. Every byte/count/order/GC observation is retained, rather than only ranges. Worker-thread/native allocations and GC causation are outside the claim. No elapsed timing, whole-suite gain or extrapolated savings is claimed.

Minimal next question: before any separately funded helper candidate, define which evaluation/failure and diagnostic-order observations are contractual for these fixed helpers. A future proposal must preserve argument/reference/source-generation ordering, negative behavior, existing Lazy<Assembly> lifetimes, every case/assertion and fresh mutable runtime state. If exact evaluation count and all adversarial behavior remain requirements, this materialization mechanism stays rejected.

## Native result: opportunity-constant-syntax-reparsing-roslyn-helpers

Native ID `01862e2f-4929-4a9b-9333-f0cb26f19bbd`. **Supported for bounded immutable-tree ownership/input feasibility; inconclusive for retained-cache behavioral equivalence and developer elapsed benefit.** No cache is installed.

All **55 exact input keys** are reconstructed in their actual Roslyn version domain (44 under 4.12, eleven under 5.0). Each tree roundtrips exact source/options/path/encoding/checksum identity, is accepted by two distinct compilations as the same tree reference, and retains its original snapshot after WithChangedText creates another tree. Sixteen generated-helper compilations additionally compare exact ordered tree snapshots and diagnostic multisets with a fresh compilation sharing those trees. Two fresh emitted/loaded Counter assemblies sharing one syntax tree return 1 then 2 independently, rather than sharing static count. Syntax-tree ownership therefore need not entail sharing mutable parser/runtime state. [Microsoft documents syntax trees as immutable snapshots with concurrent-reader support](https://learn.microsoft.com/en-us/dotnet/csharp/roslyn-sdk/work-with-syntax).

Three exact constant-source keys are isolated, with full hashes and source dependencies in PRESERVATION.md and the complete keyMap:

| Constant | Parses | Within-call discarded | Retained | Process-local first uses | Cross-compilation retained repeats |
| --- | ---: | ---: | ---: | ---: | ---: |
| Runtime boilerplate, default originType=object | 108 | 66 | 42 | 2 | 40 |
| Storm.Testing NodeOrigin literal | 73 | 33 | 40 | 1 | 39 |
| Mist.Common.Source NodeOrigin literal | 2 | 0 | 2 | 1 | 1 |
| Total | 183 | 99 | 84 | 4 | 80 |

The 99 discarded constant parses are a subset of 198, and the 80 retained repeats are a subset of 162. The runtime text crosses two processes; an object cannot be cached across that boundary. These are exact captured inputs, not three universally interchangeable runtime sources.

Runtime source generation uses a local writer but depends on pinned emitter code and originType. AST/lexer/parser source depends on grammar/context, namespaces, name, memo plan, traits/bindings and shim policy. Their exact captured output trees are immutable too, but equality does not authorize skipping generation, locks, diagnostic publication or fresh compilation/loading. The standalone AST diagnostic parse is intentional and excluded from redundant work. Empty generator shells/AddSource parsing remain outside the direct ParseText population.

Negative controls vary preprocessor symbols, path, encoding, checksum algorithm, language version, documentation mode, source kind and malformed text independently. All nine snapshots differ per host. The conditional-source control reports CS0246 without SELECTED and loses that refusal with SELECTED; malformed source has real syntax diagnostics. Thus a source-only key, a default-language key without its Roslyn domain, or ignoring path/encoding/checksum is unsupported. Actual null encodings and absent feature overrides do not establish equality for arbitrary mutable encoding/feature inputs. Cancellation tokens are not immutable tree identity, but skipping a parse can skip its cancellation/failure observation.

Minimal next question: a separately funded retention proposal can start with the three exact constant keys inside their own host/tool domain, retaining fresh compilations/assemblies and all generation/refusal behavior. It must specify initialization/failure/cancellation ownership and the diagnostic-order contract, then satisfy the full approved contemporaneous suite/noise protocol before claiming a useful optimization. No parser-state, compiled-artifact, reference-list, generator-shell or dependency mechanism is implemented here.

## Secondary discovery and limits

The diagnostic-order variation above is a new preservation observation, not evidence of a new savings mechanism. Provenance: this task/run/session, source `145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2`, replay inputs from accepted source `44314c04628c6b68864c4110b6f78a50319fc22d`, Storm pin, final `probe4.json.gz` → replays and every earlier normalized capture; both native syntax keys are affected. Expected work/elapsed impact is unquantified. The next falsifying question is whether repeated unchanged lazy/lazy and eager/eager compilations already vary diagnostic order, using full source-tree identities and unchanged concurrency. That further investigation is not executed here. No other distinct new performance mechanism is evidenced, and no native item or routine is declared exhausted. Existing four sibling mechanisms retain their own ownership/provenance and receive no implementation.

No product test failure or flake is observed. Expected adversarial exceptions and the deliberately failed initial ordered-diagnostic analysis are research outcomes. One allocation capture is retained but excluded for a known worker SDK-identity overlap; a busy retry is retained as a deferral, with no process terminated. The final captures have empty competing-process samples. Setup/build/format run separately. Polling watcher and MSBuild no-node-reuse settings, owner thread, runtime, GC mode and every attempted command are retained.

## Checks and handoff

Relevant probe builds finish with **zero warnings and zero errors**; both project format verification checks and `git diff --check` pass. Source/Test and the Storm worktree have no implementation diff, so no restoration rebuild or Source/Test-triggered solution format run is needed. The evidence-only verification policy uses decisive owning-domain probes and accepted unchanged helper/case evidence; no unrelated full-suite build/profile is repeated. Checks and exact commands are in the accompanying JSON/command files.

Extraction losslessly reconciles every raw JSON field, ordered array/multiplicity and all seven capture populations. All initial, intermediate and excluded normalized inputs are preserved. Tracked decompression, script/source hashes, fresh derivation from accepted Git input and byte-identical recomputation are checked by `analyze.py readback`; the session completion report records its actual checkpoint/result. The per-file inventory and cumulative unique Git-blob check remain below **8,388,608 bytes**, with no uploads or storage blocker. Raw hashes do not promise durable access to raw files.

The clean local checkpoint is ready for independent review under the shared workflow. Review must rerun decisive positive/negative probes, validate this changed extractor against reviewer-owned raw capture, audit source/tier/ownership and all native dispositions, recompute from Git and check the cumulative budget. Only the later delivery stage may publish an accepted checkpoint to configured `origin refs/heads/main` by normal non-force push. This stage performs no push or PR.
