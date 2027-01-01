# Compilation-owned analysis state

> **Taken out afterwards.** The change to the Storm-generated parser described below is not on this branch any more. The owner ruled on 2026-12-27 that Storm is exempt and this work covers Mist only. `Source/Storm.SourceGenerator`, `Source/Mist/Mist.csproj`, `Source/Mist/Parsing` and the parsing tests are as they were at `2bfe473bc`, and Mist uses the static parser Storm generates by default.

MIST-4624 starts from `2bfe473bc`. The standard pipeline and staged
emitter receive the same `FlowGraphs` for a bound program. The old
emitter passes the graph value from `EmissionFlow` at the call sites
that need it. Its standalone tests can establish that scope explicitly.

| State | Owner and readers |
| --- | --- |
| `CompoundAssignments.LongForms` | `FlowGraphs.Compounds` interns the expanded assignment and its binary result. Refinement replay, write reach, reference-scope analysis, and standard emission use that instance so proof entries keyed by expression identity still match. |
| `Chain.Projections` and `Chain.Pairs` | `FactValues` owns the weak-key memo tables. A projection uses the value being projected, and a pair proof uses the first value in contract order to find its table. A hit still charges the original derivation cost. |
| `Value.nextId` | `FlowGraphs.FactValues` allocates ordinals. Fact readers, flow transfers, joins, and nested-body entry construction use that factory. Fixtures that combine terms share a factory. |
| `HandlingSignature.Nothing.Ambient` | The empty signature supplies an eagerly initialized immutable empty array. Nonempty signatures can still derive their immutable ambient inputs on demand on the signature instance. |
| `ReadonlyStorage.Deferred` | Each `AnalysisContext` owns its constructor-write set. The readonly check still bases that set on the context's walked nodes and their owning members. |
| `BodyHolders.None.objects` | The shared empty holder returns the already constructed empty `ObjectReach`. A holder for a body can still analyze object reach lazily and receives the same graph value as the rule. |
| `ResultErrorFlow.Yields` | Each root judgment creates one lattice. Its nested solves and replays share the lattice's synthetic replacement locals. |
| `SlotFillers.Programs` | A `SlotFillers` instance builds the indexed answers for the clone derivation supplied to its constructor. The indexed lookup has direct decision-test callers. Production queries that enumerate one type's answers take the existing clone derivation and remain stateless. |
| `ThisEscapes` decisions and summaries | `FlowGraphs.ReceiverEscapes` owns the four tables. Origin surveys, refinement object reach, constructor retention, and yielded reads get that instance explicitly. |
| `TypeInitializer.Keys` | `FlowGraphs.InitializerOf` supplies the identity shared by purity and readonly inference. Declaration-only readers can inspect a transient `TypeInitializer` because they do not key their answers by its identity. |
| Unknown drop member | Exit and inherited-release queries use the synthetic method on their `FlowGraphs`. A standalone type query can construct the placeholder when it reaches an open drop. |

`LifetimePlan.Empty` keeps a stable identity for existing emitter checks.
Its mutation methods reject that instance, and restating a mark can only
rewrite an entry that already exists. `RefLocalScopes.Empty` has no
declarations, receiver views, or compound memo and only memoizes depths
for locals with initializers. Each `Signatures.Empty` request gets its own
recording scope over immutable empty tables. Exposed shared empty
collections and the well-known type lists are read-only. The ambient and
synthetic assembly markers have immutable empty member lists and reject
updates to global usings. Shared placeholder types have no declaration
storage or settable assembly.

There are no handwritten lazily initialized static values in the two
folders. The C# compiler emits delegate caches for static lambdas and
method groups. Those slots cache immutable delegates. Ordinary lookup
tables and sentinel values are initialized with their declaring types.

The Storm-generated Mist parser also had nine thread-static fields.
Mist opts into Storm's instance parser. Each main parse has its own
parser, and type-argument recovery has a separate parser for its trials.
Storm's default static parser remains available to other consumers, and
the existing Storm assertions for that mode still apply. The companion
branch starts from Storm's `origin/main`, as required when the destination
does not yet exist.

## In-process reproduction

In a single process, build a class `Widget`, receiver locals `self` and
`other`, and one accessor whose body evaluates `self`. Give the accessor
to the receiver-escape check first with `self` and then with `other` under
a second graph owner. The old cache keyed the answer only by accessor and
reused it across the two owners. The probe exposes the dependency by
sharing one hand-built accessor across two analysis owners. The Tier 2 test
`AnAccessorDoesNotReuseAnotherCompilationsAnswer` pins this case.

| Probe | Starting revision | This change |
| --- | --- | --- |
| Does the accessor leak the supplied receiver in each owner? | `True, True` | `True, False` |
| ID of the first symbolic value in each of two graph owners | `1, 2` | `1, 1` |

The global counter changed absolute IDs. The proof order only reads
relative IDs within one compilation. The parity runs check observable
results and generated C#.

## State audit

The compiled assembly has zero writable static fields in the analysis
and model namespaces after excluding the 2,498 compiler-generated
delegate slots. The source audit also covered objects reached through
readonly fields, including the shared empty answers. Compiler metadata
reports 162 thread-static fields in `Emitter` and 139 in `Lowering`,
with zero elsewhere. Before the change it also reported nine in
`Mist.Generated`. The source search found no `ThreadLocal<T>` or
`AsyncLocal<T>` fields.

## Standard pipeline

Each comparison used the SDK `10.0.113`, background priority on macOS,
and the same input and output paths across revisions. The timed command
was `mist build samples/AllFeaturesV2 --pipeline standard --quiet`
with fresh output and binary directories, including compilation of the
generated C#. The machine also ran work in other checkouts during the
capture, so the wall times describe those runs.

| Revision | Run 1 | Run 2 | Run 3 | Median |
| --- | ---: | ---: | ---: | ---: |
| `2bfe473bc` | 22.624 s | 17.750 s | 18.993 s | 18.993 s |
| `1b17969db` | 29.531 s | 37.023 s | 25.059 s | 29.531 s |

Each of the three builds and the separate run wrote 248 C# files. All
992 files matched byte for byte across corresponding invocations. All
four commands exited 0 with empty stderr. The run's 112,314-byte stdout
matched [AllFeaturesV2.out](../../../../samples/__baselines__/AllFeaturesV2.out).

A later adjacent pair, while staged captures were running, took
50.207 s on the starting revision and 32.904 s on the changed revision.
Those builds also produced 248 byte-identical C# files. The captures
show how much the wall times varied with the workload.

## Staged pipeline

The comparison used `--pipeline staged` with fresh destinations.
Executables used `run` and libraries used `build`. Each corresponding
invocation matched in exit status, stdout, stderr, emitted paths, and
C# bytes.

| Inputs | Exit 0 | Exit 1 | Exit 134 | Identical C# files |
| --- | ---: | ---: | ---: | ---: |
| 125 staged programs | 116 | 8 | 1 | 343 |
| 39 staged fact programs | 18 | 21 | 0 | 30 |
| 125 sample manifests, including AllFeaturesV2 | 79 | 46 | 0 | 647 |

The AllFeaturesV2 census also matched byte for byte across all 9,721
lines. The separate `mist test samples/Testing --pipeline staged` run
passed all five tests on both revisions. Its Mist-emitted C#, exit
status, and stderr matched. The test runner's stdout varied in restore
and test durations, and the SDK's intermediate assembly-info file
embedded the corresponding Git revision.

## Checks

`dotnet build Mist.slnx` completed with zero warnings.
`dotnet format Mist.slnx --verify-no-changes` passed. The full solution
test ledger recorded 39,784 passing tests, zero failures, and zero skips
at `TestResults/ledger/20261227-134415-2-uWgR0F`, using
`DOTNET_USE_POLLING_FILE_WATCHER=1`. The run includes the new Tier 2
receiver-cache test and the existing Tier 6 AllFeaturesV2 test. Existing
expected results were preserved.

The preceding ledger showed 19 formatting-related failures. Freezing
the empty formatter answer had also frozen the local dependency set.
Restoring that local accumulator cleared all 19 failures in the full
rerun.
