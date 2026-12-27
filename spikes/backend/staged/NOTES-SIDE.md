## Step 2e · Which members wait (MIST-4600)

### The answer

`ProgramAnalysis/Flow/MemberWaits.Analyze` starts with the requested
declarations. A `WaitMember` names a declaration or accessor, its receiver
and a `TypeSubstitution`. For example, pass `WaitMember.Of(method, closing)`
as a root, then ask `Waits` or `Suspends` with that reading. Equal bindings
use the model's structural closing comparer. A different argument can
select a different implementation on the very same graph.

Each reachable step supplies its runs through `FlowContent`. The analysis
follows the selected implementation, accessor or constructor, including
delegation, argument expressions and initializers. A writer can supply its
bindings for a call on self. For a pattern projection the enclosing pattern
gives the narrowed receiver type. An indirect or caught call depends on
the function type. A method reference adds its call to the deferred body.
A lambda and lifted work have their own nodes. The graph inlines a lifted
operand, so the analysis assigns its steps to the work alone.

The lifetime plan supplies obligations. A release can run a drop, end its
result, open a union, visit storage or await a task. Release nodes share
the same worklist, including when a drop yields its own type. Analysis
registers a reading before following its edges. It then propagates explicit
waits, task releases and declared async bodies back to dependents until
nothing changes. An async declaration hands its caller a task. A synchronous
body that waits requires suspension at the call. A waiting synchronous
function makes its function type wait, including other values with that
signature. Creation and starting work have no such edge to the maker.

`Facts/WaitFacts.cs` translates signatures and writer bindings into roots,
then projects the answers onto keys, function origins and types. Only that
translation knows about the staged keys. Stage 4 rewrites calls using the
answers. The provisional graph and the unused step inventory flag
`BodyReferences.Suspends` are gone.

### Comparison with existing analysis

The four readers keep their existing clients and decisions. The table
compares local edges, before any client-specific filtering.

| Edge | MemberWaits | ReferenceReceivers | Refinements/ObjectMembers |
| --- | --- | --- | --- |
| Direct call | Selected synchronous implementation, including a closed constraint | Known non-abstract synchronous declaration and registered task drops | Follows the declaration and also counts an async start |
| Construction | Construction, delegation, arguments and initializers | Explicit constructor body at new | Chain and initializers once inside construction, misses entry at new |
| Unary, binary and compound operators | Selected operator | Selected operator | No operator edge |
| Explicit and implicit conversions | Selected conversion | Selected conversion | No conversion edge |
| Ordinary property or indexer | Selected accessor | Read and write projections | Both accessor bodies |
| Extension property | Selected getter or setter | Missing | Missing |
| Collection and object entries | Add or setter on the fresh instance | Missing | Missing |
| Counted index and slice | Count, indexer or slice method as demanded | Ordinary indexer only | Ordinary indexer only |
| Property and list patterns | Demanded getter, count, position and slice | Missing | Missing |
| Other implicit runs | Enumeration, copy, formatting, comparison and release members recorded by content or lifetime obligations | No general projection of these runs | No general projection of these runs |
| Deferred execution | Activation through the function type, separate started work | Skips deferred bodies | Walks into nested bodies and counts async expressions |

`BlockingWaits` follows none of these edges. It classifies a synchronous
abstract signature and switches context at lambdas, local functions and
lifts. `PatternSuspensions` follows no callee edge either. It checks active
pattern lifetimes at direct task drops, deferred and pattern cleanup exits,
and any extra wait sites its caller supplies. Neither computes transitive
waits or a set of waiting function types. In particular the C13 receiver
diagnostics and captured Count proof remain questions for those existing
rules.

### Census

The before and after TSVs differ only in the waiting count. Of 2,148
bodies and 10,436 statements, 1,486 bodies and 3,473 statements lower.
There are 662 refused bodies, zero check rejections and zero crashes.

All 35 previously waiting members still wait. Analysis can follow a
declaration even when its body is refused by staged lowering. It can also
see functions created in those bodies. The former census discarded the
outgoing edges of a refused body. A temporary comparison of both sets and
a predecessor trace accounted for the 36 additions below. Each row names
the newly marked members and one sufficient path. The sample name qualifies
each member. Bare Main and RunDemo belong to Program.

| Sample | Added members | Wait reached |
| --- | --- | --- |
| SubstructuralFieldDiscipline | Main | RunDemo awaits holder.Resolve |
| StructuredConcurrency | Main | RunDemo calls Reader.Read, which calls ComputeAsync |
| FirstClassFunctions | Main | RunDemo awaits the inner task |
| StructuredContext | Main | RunDemo reaches FlowIsolation.RunDemo and its child tasks |
| LocalFunctions | Main | RunDemo calls the async local Fetch |
| StandardSurface | Main | RunDemo calls Joined, which drops pending |
| ResultFoundation | Main, RunDemo | Cases.RunDemo calls AsyncRead |
| ClrCatch | Main, RunDemo | Tasks.RunDemo awaits pending |
| QualifiedArrayStorage | Main, RunDemo | RetainPendingTask awaits pending |
| RuntimeDependentValues | Main | RunDemo calls ClosingAsync.NarrowedOptional |
| ClrFlags | Main, RunDemo | ChangeOrderDemo calls ChangeAfterWaiting |
| PackedTypes | Main | RunDemo calls AwaitedUpdate |
| StandardList | Main | RunDemo calls Asynchronous |

For the remaining paths the function type is shared across the composed
program. These are possible calls by signature. A particular execution
can receive a synchronous value.

| Sample | Added members | Invocation | Waiting value |
| --- | --- | --- | --- |
| Variadics | Main | RunDemo | FirstClassFunctions syncLookup, `func<int, string>` |
| OpenUnions | Program.Apply | Apply | Same syncLookup |
| OpenUnions | Main | RunDemo | AsyncDropChaining syncFetch, `func<string, string>` |
| CallableInference | Main | Api.Transform | Same syncFetch |
| Purity | Main, RunDemo | FunctionDemo.Run | AsyncDropChaining computeVia, `func<int, int>` |
| VariadicSpecialization | Main | ResidualShapes.Apply | Same computeVia |
| NewtypeClones | Main | Ocelot's explicit conversion | ClrCatch Tasks lambda awaiting raw, `func<int>` |
| ExplicitClosingImplementations | Main | RunDemo | Same Tasks lambda |
| RuntimeDependentValues | ClosingAsync.Combine | Combine | Same Tasks lambda |
| RuntimeDependentValues | ClosingRoutedCalls.Result, ClosingRoutedCalls.Contextual closed with unknown | Contextual | Same Tasks lambda |
| RuntimeDependentValues | Program.GridValuesFromCapture | GridBox.Values | Same Tasks lambda |
| SourceList | Main, RunDemo | ReentrantOperations | Same Tasks lambda |
| SourceList | Program.Throwing, Program.Failed | Failed | Same Tasks lambda |
| StandardList | Program.Throwing, Program.Failed | Failed | Same Tasks lambda |

### Stopping results

1. **Did a wait require emitted steps? No.** The constructor, accessor,
   operator, conversion, collection and pattern tests start with hand-built
   bound nodes. The drop-result test reaches a wait through the release
   obligation alone. The census found all 35 old positives from declarations,
   content and analysis inputs.
2. **Did analysis need to know which copies are made? No.** The generic
   test asks about one open body and two closings together. One reaches
   the waiting filler and the other stays synchronous. The trace also
   follows declarations that have no lowered body. The new analysis
   files have no backend dependency.
3. **Did the emitter have to decide a wait? No.** The door projects P49–P51.
   The rewriter consumes answers even for nested functions and started
   work. Only the facts folder imports analysis. Storage and safety still
   choose how to represent or refuse a wait.

### Scope and verification

Relative to `82ddcc50`, Git counts 574 added lines under ProgramAnalysis
and 153 removed under the staged emitter, including 138 for WaitGraph.
The staged folder adds 80 lines, a net reduction of 73. These counts
exclude tests, documentation and the driver. The one driver line passes
the program's facts to stage 4.

* SDK 10.0.113 on macOS, with background priority. The standard
  AllFeaturesV2 run exited 0 with empty stderr and matched all 112,314
  baseline bytes.
* The focused ledger `TestResults/ledger/20261227-041742-4-C5j00L/`
  passed 310 cases. The 26 new Tier 2 cases use hand-built inputs.
  They include the two invariants of the retired propagation tests,
  recursion and distinct arguments. The Tier 1 rewrite tests take stub
  answers. Other fixture changes remove the obsolete flag.
* All 51 projects under `programs/`, the three observation probes and
  HelloMist, GenericOptionals, AsyncDropChaining, StructInheritance and
  AbstractTypes matched the starting revision byte for byte on stdout and
  stderr. All exits matched too. There were 50 successes, eight identical
  MIST0736 refusals and the deliberate ConstructorThatThrows exception
  after cleanup (exit 134).
* CallDiscardedProperty printed `True, getter, True`. CallDiscardedIndex
  printed `True, length, True, length, index, True`. CallSwitchObservation
  printed `guard, getter, 30`. Commas separate lines.
* The census trace and uninstrumented TSV agree. The 17 additions in
  the first table and 19 in the second account for all 36. The inventory
  retains all 91 IDs exactly once.
* At code revision `45bbb9100`, `dotnet build Mist.slnx` succeeded with
  zero warnings and zero errors. `dotnet format Mist.slnx --verify-no-changes`
  exited 0. The full `dotnet test Mist.slnx` run passed all 39,615 cases
  with no skips or failures in `TestResults/ledger/20261227-041941-5-qPA0X1/`.
  A Release rebuild without tracing reproduced the final census byte for byte.

### Documentation observations

* Stage 4 in `STAGES.md` still names the provisional graph as the provider.
* The introduction in `FACTS.md` retains the earlier counts. Moving P49–P51 brings flow content to 17 and provisional facts to 37.
