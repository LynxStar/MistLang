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

## Step 2f · Inheritance, run-time values and conversions (MIST-4601)

All 13 assigned rows moved. None of this group remains provisional.
Compared with `7d620aaf8`, code revision `563a77b5c` adds 304 lines under
`ProgramAnalysis/` and removes 338 under `Staged/`. The staged tree adds
206 lines for a net reduction of 132. The three deleted provisional files
account for 260 of the removed lines. These counts exclude tests and docs.

### Who supplies each answer

| Rows | Analysis | What the staged emitter does with the answer |
| --- | --- | --- |
| P01–P04 | `MemberInheritance` selects inherited instance members, walks abstract ancestors with their mappings, calls `ConformanceAnalyzer.Fillers` and `ConformanceAnswers`, and prefers current answers by slot identity. A concrete body keeps its declaring receiver. A default keeps the first ancestor that took it. | `InheritedMembers` filters unsupported contract forms, makes getter and method keys, and finds the writer's table by receiver identity. The receiver of the call still owns the key. |
| P16–P19 | `RuntimeValues` reads a capture, parameter, typed unknown or dependent `unknown` and its unrefined domain. Method and receiver substitutions select the required non-pack slots in declaration order. | `ProgramFacts` supplies the domain and slot lists. `ValueClosings` interns key arguments and lays out fields. Signatures, calls and bodies read the same parameter list. |
| P21–P22 | `RuntimeValues.Carrier` prefers an existing sequence length, then a lifted argument belonging to the slot's declaration. | `ValueCarrier` supplies the answer for a length, constant or field read. |
| P23–P25 | `ValueConversions` uses type identity, unrefined types, array elements and `ConversionRelation`. It distinguishes preserving a value from widening a number, prefers exact union membership over a unique admitting alternative, and requires all original alternatives for a spread. A closed test can succeed, fail or remain dynamic. | `ConversionFacts` maps the answer to conversion operations. It checks layout support for union and optional carriers and for sources passed to `unknown`. That keeps the existing refusals for unrepresentable types. |

`ClosingDependencies` inventories uses. `ClosingIdentity` distinguishes
captured values and refinements, and `StorageClosing` follows a stored
declaration. Sharing a carrier domain leaves those identities intact.
The length query uses the existing `Lengths.IsIndexable` set, including
`ReadOnlySpan`. A length takes precedence even when a literal is known.
The construction still requires the value, so dependent constructors
outside the supported subset keep their refusal.
`BoundSlots`, `DefaultSlots` and `AbstractDefaultCallAnalyzer` still judge
competing call answers. `FactReading` still reasons from flow evidence.
These decisions and the standard emitter have no edits.

### Differences from existing analysis

I compared the answers at the door during an instrumented AllFeaturesV2
census before the final unit-value guard and combined carrier projection.
The trace covered 76 method and 12 property comparisons. For methods
I compared the target with `SlotFillers.Answers` including dispatched
defaults, falling back to the body on the slot. For properties I compared
with `ConformanceAnswers.Property` at the matching closing from
`QualifiedAnswers.Reached`. Three targets differed, all in
`samples/ExplicitClosingImplementations/Program.mist`.

| Declaration | Existing analysis | Reading for the staged path |
| --- | --- | --- |
| `Clock.Ticking.Tick()` | The qualified method fills the slot. | No public filler or default. The declaration still reports `unfilled slot Tick`. |
| `Counter.Counted.Count` | The qualified getter fills the slot. | Falls back to the contract property. The concrete getter also encounters the existing refusal for `Length`. |
| `Counter.Counted.Label` | The qualified property fills the slot. | Falls back to the contract property. Its setter prevents a standalone getter. |

The staged reading passes the receiver and mapping without an explicit
qualifying closing, as the provisional reader did. A qualifying closing
enables the qualified lookup in `ConformanceAnswers`. The same declaration
refusals occur on the starting revision.

For each of 1,116 route queries I also called the type-pair overload of
`Assignability.Judge` with a fresh interner. No route had a negative
judgment. In 233 calls the rule returned no diagnostic and the route was
absent. The table below retains all 151 distinct pairs by displayed name.
The rule can admit a value through operators, boxing, tuple conversions,
dependent proofs and other conversions outside the six route kinds.
A missing route gives no permission to change the rule. This comparison
covers the reached pairs before layout checks, without expression-specific
constant evidence. Equal printed names can hide different type arguments.

<details>
<summary>All accepted pairs without a route, grouped by target</summary>

| Target | Sources accepted without a route |
| --- | --- |
| `(BaseTag<unknown>, Int32)` | `(ExtraTag<unknown, 3>, Int32)` |
| `(Int32 tag, unknown payload)` | `(Int32, Greeter)` |
| `(Int32, unknown)` | `(Int32, String)` |
| `(func<Int32>, Int32) \| Standard.String` | `(pure func<Int32>, Int32) \| Standard.String` |
| `(unknown, unknown)` | `(Int32, String)` |
| `AllFeaturesV2.UnknownTypeBox<unknown>` | `AllFeaturesV2.UnknownTypeBox<Int32>` |
| `EnumObjects.Mode \| Standard.Void` | `EnumObjects.Mode` |
| `EnumReadonlyRestriction.Color` | `EnumReadonlyRestriction.Palette` |
| `EnumReadonlyRestriction.Coordinate` | `EnumReadonlyRestriction.Corner` |
| `Enums.Animal` | `Enums.Pet` |
| `Enums.Label` | `Enums.Severity` |
| `Enums.Vec2` | `Enums.CardinalDir` |
| `GenericSelfReceivers.Early<unknown>` | `GenericSelfReceivers.Early<Int32>` |
| `NewtypeClones.Account<Int32>` | `NewtypeClones.IntAccount` |
| `NewtypeClones.Account<Int32> \| Standard.Void` | `NewtypeClones.IntAccount \| Standard.Void` |
| `NewtypeClones.IntPair` | `NewtypeClones.PairAgain` |
| `NewtypeClones.Money` | `NewtypeClones.Cash` |
| `NewtypeClones.Pair<Int32, Int32>` | `NewtypeClones.Twin<Int32>` |
| `NewtypeClones.Pair<Int32, String>` | `NewtypeClones.AliasedPair`, `NewtypeClones.IntPair` |
| `NewtypeClones.Pair<String, Int32>` | `NewtypeClones.Own<String>`, `NewtypeClones.Swap<Int32, String>` |
| `NewtypeClones.Point` | `NewtypeClones.Position` |
| `OpenUnions.Keep<Int32>` | `OpenUnions.IntKeep` |
| `OpenUnions.Keep<String>` | `OpenUnions.Kept<String>` |
| `PackedTypes.Permission` | `PackedTypes.UserPermission` |
| `RuntimeDependentValues.AnchoredTag<unknown>` | `RuntimeDependentValues.AnchoredTag<16>` |
| `RuntimeDependentValues.BaseClassTag<unknown>` | `RuntimeDependentValues.BaseClassTag<1>`, `RuntimeDependentValues.BaseClassTag<unknown>` |
| `RuntimeDependentValues.BaseTag<unknown>` | `RuntimeDependentValues.BaseTag<15>`, `RuntimeDependentValues.BaseTag<1>`, `RuntimeDependentValues.BaseTag<unknown>` |
| `RuntimeDependentValues.BaseTag<unknown> \| Standard.Void` | `RuntimeDependentValues.BaseTag<unknown>` |
| `RuntimeDependentValues.Cell<15>` | `RuntimeDependentValues.Cell<unknown>` |
| `RuntimeDependentValues.DerivedClassTag<unknown>` | `RuntimeDependentValues.DerivedClassTag<unknown>` |
| `RuntimeDependentValues.ExtraTag<unknown, 3>` | `RuntimeDependentValues.ExtraTag<16, 3>`, `RuntimeDependentValues.ExtraTag<unknown, 3>` |
| `RuntimeDependentValues.GridCell<Range>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<Range> \| Standard.String` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<Range> \| Standard.Void` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<n@9431>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<n@9662>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<plain.N@10610>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<plain.N@10744>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<size@10319>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<size@10395>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<size@10670>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<size@10826>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<size@11151>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<unknown>` | `RuntimeDependentValues.GridCell<12>`, `RuntimeDependentValues.GridCell<15>`, `RuntimeDependentValues.GridCell<16>`, `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridCell<x@6685>` | `RuntimeDependentValues.GridCell<unknown>` |
| `RuntimeDependentValues.GridClassHolder<unknown>` | `RuntimeDependentValues.GridClassHolder<15>` |
| `RuntimeDependentValues.GridRing<Range>` | `RuntimeDependentValues.GridRing<unknown>` |
| `RuntimeDependentValues.GridRing<Range> \| Standard.String` | `RuntimeDependentValues.GridRing<unknown>` |
| `RuntimeDependentValues.GridRing<Range> \| Standard.Void` | `RuntimeDependentValues.GridRing<unknown>` |
| `RuntimeDependentValues.GridRing<unknown>` | `RuntimeDependentValues.GridRing<16>`, `RuntimeDependentValues.GridRing<17>`, `RuntimeDependentValues.GridRing<18>` |
| `RuntimeDependentValues.GridRing<x@6734>` | `RuntimeDependentValues.GridRing<unknown>` |
| `RuntimeDependentValues.GridSized<15>` | `RuntimeDependentValues.GridFixed<unknown>`, `RuntimeDependentValues.GridSized<unknown>` |
| `RuntimeDependentValues.GridSized<Range>` | `RuntimeDependentValues.GridSized<unknown>` |
| `RuntimeDependentValues.GridSized<Range> \| Standard.String` | `RuntimeDependentValues.GridSized<unknown>` |
| `RuntimeDependentValues.GridSized<Range> \| Standard.Void` | `RuntimeDependentValues.GridSized<unknown>` |
| `RuntimeDependentValues.GridSized<unknown>` | `RuntimeDependentValues.GridFixed<15>`, `RuntimeDependentValues.GridFixed<16>` |
| `RuntimeDependentValues.GridSized<x@6784>` | `RuntimeDependentValues.GridSized<unknown>` |
| `RuntimeDependentValues.GridStructHolder<unknown>` | `RuntimeDependentValues.GridStructHolder<15>` |
| `RuntimeDependentValues.IResultSlot<unknown>` | `RuntimeDependentValues.ResultSlot` |
| `RuntimeDependentValues.ISized<unknown>` | `RuntimeDependentValues.Both` |
| `RuntimeDependentValues.ITupleSlot<unknown>` | `RuntimeDependentValues.ITupleSlot<unknown>`, `RuntimeDependentValues.TupleSlot` |
| `RuntimeDependentValues.IUpdatingMeter<unknown>` | `RuntimeDependentValues.UpdatingMeter` |
| `RuntimeDependentValues.LoopTag<unknown>` | `RuntimeDependentValues.LoopTag<15>`, `RuntimeDependentValues.LoopTag<unknown>` |
| `RuntimeDependentValues.LoopTag<unknown> \| Standard.Void` | `RuntimeDependentValues.LoopTag<15>` |
| `RuntimeDependentValues.Ring<4>` | `RuntimeDependentValues.Ring<unknown>` |
| `RuntimeDependentValues.Ring<Range>` | `RuntimeDependentValues.Ring<15>` |
| `RuntimeDependentValues.Ring<Range> \| Standard.String` | `RuntimeDependentValues.Ring<unknown>` |
| `RuntimeDependentValues.Ring<n@5080>` | `RuntimeDependentValues.Ring<unknown>` |
| `RuntimeDependentValues.Ring<unknown>` | `RuntimeDependentValues.Ring<15>`, `RuntimeDependentValues.Ring<4>`, `RuntimeDependentValues.Ring<5>`, `RuntimeDependentValues.Ring<9>` |
| `RuntimeDependentValues.Ring<unknown> \| Standard.String` | `RuntimeDependentValues.Ring<5> \| RuntimeDependentValues.Ring<7> \| Standard.String` |
| `RuntimeDependentValues.Window<Range> \| Standard.Void` | `RuntimeDependentValues.Window<unknown>` |
| `Standard.Byte` | `EnumReadonlyRestriction.Suit`, `Enums.Color`, `PackedTypes.Access` |
| `Standard.Double` | `NewtypeClones.Meters` |
| `Standard.Int32` | `15`, `EnumReadonlyRestriction.StatusCode`, `Enums.Priority`, `NewtypeClones.Age`, `System.DayOfWeek`, `System.IO.FileAttributes` |
| `Standard.Int64` | `EnumTypeArguments.Depth`, `NewtypeClones.Age` |
| `Standard.ReadOnlySpan<Int32, unknown>` | `Standard.ReadOnlySpan<Int32, 2>`, `Standard.ReadOnlySpan<Int32, 3>` |
| `Standard.SByte` | `PackedTypes.SignedAccess` |
| `Standard.Span<AllocationHost<IStackSlot<unknown>>.Entry, unknown>` | `Standard.Span<AllocationHost<IStackSlot<unknown>>.Entry, 2>` |
| `Standard.Span<Box<Int32>, unknown>` | `Standard.Span<Box<Int32>, 2>` |
| `Standard.Span<Int32, unknown>` | `Standard.Span<Int32, 4>` |
| `Standard.Span<Marker<String>, unknown>` | `Standard.Span<Marker<String>, 2>` |
| `Standard.Span<Pair<Int32>, unknown>` | `Standard.Span<Pair<Int32>, 2>` |
| `Standard.Span<Point, unknown>` | `Standard.Span<Point, 2>` |
| `Standard.String` | `EnumReadonlyRestriction.Planet`, `Enums.Direction`, `Enums.Environment`, `Enums.Permission` |
| `Standard.String \| System.IO.FileAccess` | `System.IO.FileAccess` |
| `Standard.String \| func<Int32>` | `Standard.String \| pure func<Int32>` |
| `Standard.UInt16` | `PackedTypes.Permission` |
| `Standard.Void \| System.IO.FileAccess` | `System.IO.FileAccess` |
| `System.Delegate` | `func<Int32, Boolean>` |
| `System.Object` | `(Int32, Int32)`, `ClrCallContracts.Launch`, `EnumObjects.Door`, `EnumObjects.Mode`, `EnumObjects.Mode \| Standard.Void`, `RuntimeDependentValues.Ring<4>`, `RuntimeDependentValues.Ring<unknown>`, `Standard.Array<Int32, unknown>`, `Standard.Int32`, `Standard.ListʹOwnedʹUnrestricted<Int32>`, `Standard.String` |
| `System.Predicate<Int32>` | `func<Int32, Boolean>`, `pure func<Int32, Boolean>` |
| `UnknownReadonlySemantics.MyList<unknown>` | `UnknownReadonlySemantics.MyList<Int32>`, `UnknownReadonlySemantics.MyList<String>` |
| `UnknownType.MyList<unknown>` | `UnknownType.MyList<Int32>` |
| `func<Int32, Boolean>` | `System.Predicate<Int32>` |
| `func<Int32, Int32>` | `pure func<Int32, Int32>` |
| `unknown` | `((Array<Int32, 3>, String), Int32)`, `((Array<Int32, 5>, String), Int32)`, `(Array<Int32, 3>, String)`, `(Array<Int32, 5>, String)`, `(Array<Int32, length@949>, String)`, `(Int32, Int32)`, `(Int32, String)`, `NewtypeClones.Age`, `NewtypeClones.Position`, `RuntimeDependentValues.Cell<5>`, `RuntimeDependentValues.GridCell<15>`, `RuntimeDependentValues.GridCell<unknown>`, `Standard.String \| Standard.Void`, `{ X: Standard.Int32, Y: Standard.Int32 }` |

</details>

Two limits visible in the source also remain. `WidensNumerically` includes
`char` to integral and floating types, while the staged number routes
exclude `char`. A same-element array retype ignores the length after the
gate, so that retype alone cannot prove that two fixed lengths agree.

### Stopping results

1. **Did a fact depend on which copies were made? No.** Hand-built inputs
   select different fillers on two constructions of the same declaration,
   find the first writer across a replacement, and distinguish a captured
   value from a literal before interning. The three analysis files contain
   no backend names, copy keys, layout types or temporary variables.
2. **Did moving a fact change a rule? No.** The analysis diff consists of
   three added files. Only the staged facts interface calls the new answers
   in production. The comparisons above leave the existing judgments in
   force. The standard baseline and full regression suite check that path.
3. **Did the emitter have to decide the same thing again? No.** The
   provisional dispatch, value and conversion providers are gone. The
   door projects declarations, parameter lists, carriers and route kinds.
   The representation checks can refuse an unsupported layout without
   choosing a different route. No staged file outside `Facts/` imports
   analysis.

### Before and after

* With `--pipeline staged`, the 51 projects under `programs/`, the three
  call probes and HelloMist, GenericOptionals, AsyncDropChaining,
  StructInheritance and AbstractTypes matched on exit, stdout and stderr
  byte for byte. There were 50 successes, eight identical MIST0736 refusals
  and the deliberate ConstructorThatThrows exception after cleanup
  (exit 134). **No emitted C# changed.** The relative file names and all
  152 C# files from the 51 emitting programs matched. The eight refusals
  emitted none.
* CallDiscardedProperty printed `True, getter, True`. CallDiscardedIndex
  printed `True, length, True, length, index, True`. CallSwitchObservation
  printed `guard, getter, 30`. Commas separate lines.
* The standard AllFeaturesV2 run exited 0 with empty stderr and matched
  all 112,314 baseline bytes.
* Both [census](CENSUS.md) runs reached 2,148 bodies and 10,436 statements.
  Both lowered 1,486 bodies and 3,473 statements. The same 662 bodies
  were refused for the same reasons, with no rejections or crashes and
  71 waiting members. The `measure.py` reports were byte-identical.
* The sole TSV change was one additional `__value_N` field row for
  `RuntimeDependentValues.GridCell<unknown>`. The trace identified a
  bare `UnknownType` in the dependent slot. The starting census already
  recorded the field for the typed unknown with the same printed name.
  The new answer reads the domain from the slot even before interning.
  The traced and final TSVs match byte for byte.
* The new tests use 22 hand-built Tier 1 cases, six for inheritance,
  seven for dependent values and nine for conversions. The existing
  writer fixture now supplies the parent's binding. The focused ledger
  `TestResults/ledger/20261227-043529-4-mfDFpV/` passed all 285 cases.
* On macOS with SDK 10.0.113 and background priority, `dotnet build Mist.slnx`
  reported zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes`
  exited 0.
* The full `dotnet test Mist.slnx` ledger at
  `TestResults/ledger/20261227-043641-5-lleawt/` passed all 39,637
  cases without failures or skips, including all 22 new cases and the
  Tier 6 baseline. The run used `DOTNET_USE_POLLING_FILE_WATCHER=1`.

### Documentation observation

* The historical counts in FACTS.md remain outside the assigned rows. The 91 IDs now comprise 17 flow, 35 passed through, 24 provisional and 15 in step-building or checking.
