# Wave three

The join starts at `2bfe473bc`. The five source tips remain separate parents
in the history. Each row links a merge to the original report, which describes
the branch in isolation.

| Work | Second parent | Merge | Conflict regions |
| --- | --- | --- | ---: |
| [Conversions](conversions.md) | `60d3fa554` | `9752e8667` | 0 |
| [Patterns](patterns.md) | `e32d355ab` | `82aa46251` | 7 |
| [Closings](closings.md) | `633ce6698` | `583c58739` | 18 |
| [Functions](functions.md) | `87c293d9f` | `c237ef1a0` | 17 |
| [Caches](caches.md) | `b43844eb7` | `c2781b17d` | 1 |

## Merge decisions

Each row below covers one conflict region in file order within each file.
Short names in Steps refer to `BodyLowering` partials.

| Parent | File or region | Resolution |
| --- | --- | --- |
| Patterns | Operators | Keep conversion routing and storage copies in place of the old numeric and copy helpers. Retain regex dispatch. |
| Patterns | Optionals | Share the canonical narrowed payload between reads and places, falling back to conversion for a value. |
| Patterns | Packs | Keep `PackArray` with the projection that accepts a missing origin. |
| Patterns | RuntimeValues 1 | Retain the rules and construction imports needed by interval and closing queries. |
| Patterns | RuntimeValues 2 | Project tests through nested tuples and inherited slots. |
| Patterns | RuntimeValues 3 | Check unequal concrete non-pack literals with `SlotReads.Constant` and a singleton interval. |
| Patterns | FACTS | Retain routes and clones in P23–24 and projected and boxed tests in P25. |
| Closings | ValueClosings | Bind the enclosing construction once and canonicalize it recursively. |
| Closings | Calls | Forward the selected base closing, including supplied bases, in explicit delegation. |
| Closings | Operators 1 | Keep the optional guard and pass observations through the recursive read. |
| Closings | Operators 2 | Remove the second count hold. `Observed` owns the saved count. |
| Closings | Operators 3 | Call the selected slice method through `SliceCall` and `ProjectedCall`. |
| Closings | Operators 4 | Keep the range indexer, array slice and refusal for an unsupported target. |
| Closings | Operators 5 | Use the scheduled relative suffix and `Difference` against the measured count. |
| Closings | Patterns | Keep the tuple literal and use `AggregateInputs` for its evaluated parts. |
| Closings | Values 1 | Rebuild a whole inline tuple from saved parts and share aggregate construction with anonymous values. |
| Closings | Values 2 | Follow construction phases, skip sibling installation and use `ImplicitChains.Of` for the base. |
| Closings | BodyLowering | Keep lifted expression types. Send type packs through the scheduled array operations and retain pack length. |
| Closings | TreeBuilder 1 | Index calls from separate bodies and keep the immutable copied-storage index with its transfer-write bit. |
| Closings | TreeBuilder 2 | Include nested owners and custom and derived clones in the separate body survey. |
| Closings | TreeBuilder 3 | Retain the regex operation and construct wide tuples through `TupleStorage`. |
| Closings | TreeBuilder 4 | Keep boxed tuple and regex operations alongside anonymous property tests. |
| Closings | FlowPatterns | Import binding and type contracts for both readings. |
| Closings | FACTS 1 | Combine T10–11 pattern readings and T12–13 default and construction phases with the selected implicit chain. |
| Closings | FACTS 2 | Retain shared literal keys and the owner and enclosing slot readings in P16–17. |
| Functions | Calls | Use `FlatCopy` to guard the fast path for an explicit derived clone. |
| Functions | Operators | Keep full recursive transfer bodies and regex. Remove the partial inline clone-parts path. |
| Functions | Patterns 1 | Carry both the literal and the loan source on the subject. |
| Functions | Patterns 2 | Bind a lent part as an alias and retain move obligations on the owning path. |
| Functions | Values | Read a captured argument from the current call's saved operands. |
| Functions | Representation 1 | Preserve the supplied generic by-reference limit and allow the waiting callback bridge. |
| Functions | Representation 2 | Generate the copy helper for flat and reached derived copies. |
| Functions | TreeBuilder.Declarations | Forward closed packs, expanded loans, passing modes and synchronous completion together. Reject a pack width change with composite loans. |
| Functions | TreeBuilder 1 | Keep the separate-body predicate. Transfer information comes from the write itself. |
| Functions | TreeBuilder 2 | Expand loan parameters and scope stack-only pattern bindings. |
| Functions | TreeBuilder 3 | Carry the blocking convention through the loop that finishes cleanup after failure. |
| Functions | TreeBuilder 4 | Keep both the boxed tuple interface and the wait helper. |
| Functions | TreeBuilder 5 | Keep regex calls and the supplied callback adapter. |
| Functions | TreeBuilder 6 | Use writable optional addresses and retain the loan part cases. |
| Functions | BodyLifetimes | Keep the closed element duty and the used-task predicate. |
| Functions | FACTS 1 | Keep the caught-call wait answer in P51 and eager operand answers in T01. |
| Functions | FACTS 2 | Describe array and supplied list endings in T15 and nested work and forwarding in T16. |
| Caches | StagedProgram | Pass the program graph and forwarded closings through the facts door. Keep the selected top-level unit and type the unit sequence explicitly. |

## One implementation for each shared decision

* **Copies.** The functions branch could copy selected parts inline. The conversions branch closes a full derived body and follows nested transfers. Both explicit and inserted copies use that path, subject to dispatch safety. The access survey uses the larger set of separate bodies from closings. A transfer write is enough to distinguish fields that need writable storage.
* **Release.** A partial element marker and a printer refusal could see outstanding work but could not run it. The closings branch supplies `ValueEnding.Elements` and an ordered cleanup loop for lists and arrays, including failure. Keep the functions branch's consumed-task answer so cleanup knows when the caller has already waited.
* **Projections.** Both list and property patterns read through `Observed`. A list follows the pattern schedule for demand and offsets, and hands the chosen getter or slice run to the argument reader. The count getter has its own run with no index inputs. The narrower optional type is computed once for reads and addresses.
* **Aggregates and packs.** Reuse the ordered aggregate inputs even when a match needs the whole tuple. A type pack uses the general allocation and element schedule. Closed argument packs use the same collection on extension and ordinary calls. `TupleStorage` alone chooses rest nesting.
* **Construction and closing.** Keep the phase schedule from closings and the existing accessible implicit-chain selection from conversions. A separate implicit-base lookup would choose twice. `StaticReceiver` follows clone sources for both static access and inherited slot arguments. `ValueClosings` owns the receiving domain and forwarded contract keys.
* **Analysis state.** The five branches now use the explicit graph path from caches. Compound operations come from the same program as their proofs. The declaration-only graph stays local to the facts instance. The [state inventory](state.md) lists builders and the [shared decisions](homes.md) distinguish related traversals with different inputs.

## Mixed programs

Each ran from its own manifest on both pipelines, exit 0 and identical raw stdout.
A slash separates lines.

| Program | Output | Observation |
| --- | --- | --- |
| [Joined3Tuple](../programs/Joined3Tuple/Program.mist) | `pair / 7 seven` | The producer runs once. Deconstruction widens an integer to long and erases the string. The first tuple input converts to unknown and the positional pattern opens both values at their actual types. |
| [Joined3Local](../programs/Joined3Local/Program.mist) | `7 5` | A local function widens its captured `Cell<5>` to `Cell<unknown>`. Writing through the result changes the original and the original slot value survives. |
| [Joined3Async](../programs/Joined3Async/Program.mist) | `9 / other` | An async block returns its captured unknown. The test after the wait binds the integer on one invocation and takes the other branch on the next. |

Both frontends also reject a cast as a relational pattern bound (`MIST0198`)
and an explicit long-to-int narrowing cast (`MIST0149`). The tuple probe
uses the supported conversion on the input and narrows through the pattern.

## Differences and repairs

For every probe under `programs` and `facts/programs`, I compared the exit
code and stdout bytes, and checked diagnostics on refusal. The receiver
fixture was built as described in [CALLS](../facts/CALLS.md). The tables
give the differing lines. All other output lines agree. A diagnostic alone
means empty stdout and exit 1. A printed result means exit 0 unless noted.

### Expected from [wave one](wave-1.md)

| Probe | Standard | Staged | Reason |
| --- | --- | --- | --- |
| L00 | `conversion:  read after` | `conversion:  read before` | The tuple input is saved at the read. |
| L01 | Default prints `bump ran / threw: True` | `threw: True` | The earlier initializer throws before the bump. |
| L02 | `property pattern: N 0, matched True` | `property pattern: N 1, matched True` | The copy happens at transfer. |
| L03 | `interpolation: read after / concatenation: read after` | `interpolation: read before / concatenation: read before` | Formatting consumes the saved input. |
| L05 | `tuple over abstract: read after` | `tuple over abstract: read before` | The tuple input precedes the getter. |
| L06 | `list pattern: read after` | `list pattern: read before` | The subject precedes Count. |
| ConstructorThatThrows | Ends at `Handle(60) opened` | Adds `Handle(60).Drop() called` | Both throw `ArgumentOutOfRangeException` and exit 134. Staged unwinds the acquired field. |
| ArgumentIndexerRef | MIST0626 on the ref indexer | `2 / 2` | The staged accessor can lend its index. |

### Already on the functions branch

| Probe | Standard | Staged | Reason |
| --- | --- | --- | --- |
| StructMemberThatWaits | `left=5 right=0 mine=3` | `left=5 right=7 mine=3` | Both first print the calls of Slow with 5, 7 and 3. Synchronous completion preserves the mutation of the receiver under ownership requirement 21.4. |
| CallWaitingExtension | MIST0627 on the extension accessor | `wait / 7` | The getter completes synchronously. |
| CallWaitingPattern | MIST0627 on the property pattern | `wait / 7` | The guarded pattern can call the waiting getter. |
| FunctionsWait | MIST0627 on the struct accessor | `2 3 1 1 / 4` | Waiting implementations, struct self, the accessor and a supplied callback use their selected conventions. |

### Already on the parent

These three probes retain the same staged refusal on all five branches.
The first two also exercise failures in standard. The delivery boundary
leaves standard emission unchanged.

| Probe | Standard | Staged MIST0736 |
| --- | --- | --- |
| AbstractAfterRebind | Empty, exit 134. Runtime binder rejects the argument of `Sink.Inspect<object>`. | construction of a generic view closed with unknown |
| ArgumentRefReturnPack | MIST0003 because `Pick_0` has a narrower escape scope than `result` | reference rebind without a surviving place |
| CallWaitingConstructor | `7` | wait in a constructor (Checkpoint) |

Sixteen shared refusals have identical diagnostics. MIST0649 covers
`AbstractRefBind`, MIST0132 `ArgumentContextPack`, MIST0138
`ArgumentFrozenPackControl`, MIST0657 `ArgumentRefReturnControl`, MIST0139
`CallDiscardedIndexPure` and `CallDiscardedPropertyPure`, MIST0209
`CallTupleSetter` and `CallWaitingPatternControl`, MIST0277
`CallWaitingConstructorControl`, MIST0220 `OutInitializes`, MIST0272
`PackRefTailSingle`, `PlainReceiverAlias`, `ReturnedAfterAssignment` and
`ReturnedPackTailSingle`, MIST0519 `TakeSameIndexLiteral` and MIST0210
`TupleTarget`.

### Fixed during the join

The first sample pass after the merges found 102 matches, 11 refusals,
five C# failures and six other differences. The first census recorded one
crashed body and two declaration crashes. The second column lists the
failure observed during the join. The last column gives the final result.

| Program | Initial symptom | Resolution |
| --- | --- | --- |
| ClosingsBase | Refusal reading N on Five | Follow the fixed argument through the clone source. Both pipelines and the closings branch print `9 7 4 5`. |
| DependentTypes | C# rejected a cast between narrow and wide counters | Canonicalize unknowns with the receiving domain. Output matches standard and the closings branch. |
| SliceableTypes | MIST0423 indexing an empty input list | Pass the selected run to the projection instead of reading the first run at the site. Output matches. |
| RuntimeDependentValues | MIST0423 building a field for a parameter with no declaring type | Skip synthetic instance storage on the extension carrier. Now reaches a missing conversion route. |
| Ownership | Null dereference after take | Install the full default plan. Output matches. |
| QualifiedArrayStorage | Four extra `ticket drop at revision 0` lines | Preserve the open plan for a projected argument handed on by `StoreAt`. Output matches. |
| VariadicSpecialization | C# expected a one-element tuple and received an integer | Include extension methods with no declaring type when collecting closed packs. Output matches. |
| DelegateFuncConversion | C# rejected `Func` in a `Predicate` slot | Preserve synchronous CLR delegate names and route an adaptation even for equal Mist shapes. Output matches. |
| EfCoreMigrations/App | EF reported pending model changes and aborted | Enable nullable annotations in generated files so reference metadata survives. Output matches. |
| DropSemantics | Missing and premature drops, query returned false | Stop at the supplied query requiring an expression tree. The executable needs expression-tree support and further release work. |
| NewtypeClones | Private cloned storage and backing string members produced invalid C# | Refuse the supplied intrinsic newtype member. Access to separate clone storage and full backing-member forwarding remain open. |
| StandardList | Predicate conversion and by-reference input to the CLR collection failed | Delegate adaptation works. Reject unsupported readonly reference transport on target-stored collections before printing. |
| Array carrier fixtures | Two `RuntimeValueTests` threw on a missing declaration argument | Preserve the length slot when the synthetic receiver has no corresponding argument. The same reader still follows the fixed argument in `ClosingsBase`. |

## What runs

The parent and each source tip were built separately with the pinned
Storm checkout. The comparison used the manifests present on each tip,
the same fixture and sample inputs, separate output directories and
the .NET 10.0.113 CLI. The sample column counts successful staged
runs or library builds out of 124. The joined comparison uses
`samples.sh`, including five tests on each pipeline for `Testing`.
Probes exclude samples. The deliberate throw is additional to the
exit-zero count in each row.

| Revision | Probes exiting 0 / present | Samples | Bodies lowered | Statements lowered |
| --- | ---: | ---: | ---: | ---: |
| Parent | 134 / 164 | 80 | 3,047 | 10,456 |
| Conversions | 140 / 169 | 83 | 3,151 | 10,943 |
| Patterns | 144 / 174 | 86 | 3,101 | 11,072 |
| Closings | 145 / 175 | 88 | 3,147 | 10,806 |
| Functions | 154 / 174 | 84 | 3,087 | 10,635 |
| Caches | 134 / 164 | 80 | 3,047 | 10,456 |
| Join | 183 / 203 | 109 | 3,392 | 12,369 |

The 203 probe pairs comprise 172 matching successes, 16 matching
refusals, eight expected differences, four from functions and three
from the parent. Ten parent refusals now run. The remaining 19 retain
their messages. All 164 parent standard exits and stdout streams agree.
Every staged success on any tip retains its status and output. The
library comparisons check build success and `Testing` uses the test
result because the runner prints paths and timings.

The original **77 of 115** standalone matches become **104 of 115**.
Adding the four nested C# and EF projects, `Testing` and four shared
entry-point refusals gives **80 of 124** before and **109 of 124**
after. The tips together ran 101. The eight that succeed only in the join are
`CSharpInteropV2`, `DelegateFuncConversion`, `EfCoreMigrations/App`,
`FirstClassFunctions`, `Ownership`, `QualifiedArrayStorage`,
`VariadicSpecialization` and `VoidType`.

The [census](../CENSUS.md) goes from **3,047 of 3,189 bodies** and
**10,456 of 12,653 statements** to **3,392 of 3,409** and **12,369 of
12,880**. Every lowered body passes `BodyCheck`. There are no declaration
refusals, rejected bodies or crashes. Stage 4 marks 153 waiting members.
The census stops before storage selection. The separate staged
`AllFeaturesV2` run stops at the query expression tree (MIST0736).
Standard exits 0 with 3,863 lines, 112,314 bytes identical to
`samples/__baselines__/AllFeaturesV2.out` and empty stderr.

### All body refusals

The 17 bodies contain 511 statements. One 155-statement body reports
both a missing route and a non-primitive operator, so these rows overlap.

| Construct | Bodies blocked | Statements in those bodies | Only blocker |
| --- | ---: | ---: | ---: |
| conversion: analysis gives no route | 9 | 278 | 8 |
| union alternatives sharing a value closing | 3 | 32 | 3 |
| access: field outside the supported places | 1 | 2 | 1 |
| expression: DefaultExpression | 1 | 27 | 1 |
| operator: built-in operator over a non-primitive | 1 | 155 | 0 |
| query operator requiring a lambda expression tree | 1 | 30 | 1 |
| supplied member ToUpper on an intrinsic newtype | 1 | 141 | 1 |
| value parameter N without storage | 1 | 1 | 1 |

### First refusal of every remaining sample

The first eleven rows are staged MIST0736. Each standard executable
runs, and the [sample table](../SAMPLES.md) records the complete
diagnostic. Each of these already stopped at a wave-three construct
on the parent. The four MIST0108 messages are unchanged on both
pipelines. The orchestrator is measured separately above.

| Family | Project | First stop before | First stop after |
| --- | --- | --- | --- |
| Conversions | PackedTypes | CastExpression | conversion: analysis gives no route |
| Conversions | RuntimeDependentValues | Union, refinement or dependent pattern | conversion: analysis gives no route |
| Conversions | OpenUnions | Newtype conversion with readonly, owned or dependent storage | overloads with identical closed signatures |
| Supplied storage | EnumObjects | Primitive to class conversion | optional value storage by reference to a supplied generic method |
| Supplied storage | NewtypeClones | Static access without a known closing | supplied member ToUpper on an intrinsic newtype |
| Supplied storage | StandardList | Closed class to class conversion | readonly reference parameter on a target-stored collection |
| Supplied storage | StandardSurface | Regex literal | representation of `Standard.Array<Int32, unknown>.Enumerator` |
| Query | DropSemantics | Release of supplied list elements | query operator requiring a lambda expression tree |
| Member reach | ProofArithmetic | Local function call | missing signature for `Int32.op_Multiply` |
| Member reach | ResultFoundation | Local function call | access: field outside the supported places |
| Wait safety | SubstructuralFieldDiscipline | Async block | wait in a constructor (`RelevantTaskHolder<>`) |
| Entry | ClrRefReadonly | MIST0108 | Executable declares no entry point |
| Entry | Tuples | MIST0108 | Executable declares no entry point |
| Entry | TypeAliases | MIST0108 | Executable declares no entry point |
| Entry | TypeUnions | MIST0108 | Executable declares no entry point |

## Verification

All builds, tests and program runs used macOS background priority.
The sample and suite runs set `DOTNET_USE_POLLING_FILE_WATCHER=1`.
The check is on the declaration queue's body callback in `StagedProgram`,
before waiting and layout. `BodyCheck.Lower` requires acceptance before
returning any body to that queue.

* Comparing names and bytes of the complete output trees across five fresh
  builds per sample gave 32 identical files per run for `StructuredContext`
  and four for `UnknownType`.
* The facts boundary search finds only `Mist.ProgramAnalysis.Content` and
  the old emitter import search has no hits. The only local-state spelling
  outside the old folders in tracked Mist source is `AsyncLocal` in a type
  name emitted for context cells. Metadata confirms that the only thread
  statics beyond the two old folders are the nine generated parser fields
  covered by the [owner's Storm exemption](caches.md). The pinned generator
  remains at `b71f60543`. All 2,710 writable static slots across analysis, the model
  and the staged emitter are compiler-generated delegate caches. The
  [caches inventory](caches.md) covers the readonly tables and sentinels.
* The rule and model directories and both old emitter folders compare
  cleanly to the caches tip. Its old emitter edits supply graph-owned
  answers at call sites. The join preserves the extracted anonymous
  comparison predicate and regex anchors. The new route and lifetime
  readings serve emission.
* Tier 1 uses constructed types for extension storage and the receiving
  class domain. Tier 2 uses a hand-built lifetime plan for projected
  transfer and a hand-built request to check a class field take.
  [Ownership requirement 8](../../../../specs/ownership-v3/requirements.md)
  requires installing the type's default. The old assertion expected a
  storage zero for a class. The test now checks both the fresh instance
  stored and the previous value returned. All tests in `ReleaseTests`
  exercise the lowering chain and carry Tier 2.
* The first full ledger `20261227-142656-1-nzXoEH` reported the two
  array carrier failures and the class default assertion. After the
  fixes, `20261227-143127-2-Umzob3` passed all 310 staged and lifetime
  tests selected by the filter. `TestResults/ledger/20261227-143137-3-PnF3yJ`
  passed all 39,796 tests across four assemblies, with no failures,
  missing assemblies or skips. The full ledger ran `dotnet test Mist.slnx`
  using the current binaries. `dotnet build Mist.slnx` reported zero
  warnings and errors. `dotnet format Mist.slnx --verify-no-changes` exited
  0 after the three redundant imports and one explicit local type were removed.
* During one overlapping sample comparison the standard C# bridge reported
  MIST0074 because it could not find `Lib.dll` after its nested build.
  The cause is unconfirmed. In the clean comparison both pipelines
  printed `bridge:widget-1 / list:True:2 / owner:True 3,99,2`.
