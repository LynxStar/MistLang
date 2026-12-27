# Staged emitter tail

At `9c2250b70`, both pipelines run `samples/AllFeaturesV2` as one
program. Each exits 0 with empty stderr. Each stdout matches all **112,314
bytes in 3,863 lines** of `samples/__baselines__/AllFeaturesV2.out`.
There are no differing lines or baseline exceptions.

## Join

From `3000cae49`, merge `9c7841005` brings in [routes](routes.md)
(`d0368d7c8`), `c3bc191c0` brings in [supplied](supplied.md)
(`7da4265b1`) and `05a4fcc51` brings in [waits](waits.md)
(`e348eb61c`). The first two merged cleanly. All six conflict regions
were in the last merge.

| Conflict | Resolution |
| --- | --- |
| Representation.cs, names | Reserve unique names for allocated view instances and allocate the exchange bridge name on demand. |
| Representation.cs, signatures | Put constructors and static members on the concrete view class, keep the explicit receiver on primitive companions and retain the supplied exchange target. |
| TreeBuilder.cs, files | Flatten `FilesOf` so a view can emit two files and emit the exchange bridge once. |
| TreeBuilder.cs, members | Use `InstanceType` and `Bodyless` for the implementation while keeping static initialization in the per-closing store. |
| GenericStorageTests.cs | Keep both Tier 1 cases for closed signature collisions and waiting constructors. |
| FACTS.md | Keep origin-sensitive waits in P51 and both Result formation and checked intrinsic operations in T01. |

The overlapping implementation was a host for Mist bodies on primitives.
Waits supplied an operator-only host for unambiguous operators. Supplied's
companion handles that case, overloaded families and instance receivers
on the original method key. It now serves both `ResultFoundation` and
`ProofArithmetic`. The separate `OperatorCarriers` pass and extra
signature/host entries are gone. For the intersection of routes and waits,
signature registration, collision detection and printing all use the same
`ClosedType.Bodyless` slots. An implemented view slot must be registered
only once. The [homes audit](homes.md) lists the remaining shared decisions.

## Whole program, in order

1. At the merge, staged reached C# compilation and exited 1 with empty
   stdout. The only stop was `LocalFunctions.Program.g.cs` reporting
   `MIST0003: 'int Twice(int)' has the wrong return type`. The combined
   program shares a task-returning delegate for `func<int, int>`. The
   named local function returns an ordinary integer.
2. **Fixed** in `b83ee0572`. Direct calls retain the declaration's
   convention. A local used as a value goes through the same forwarder
   as a static function, invoking the named declaration inside the
   delegate. `Representation.Function` resolves aliases for ordinary
   and caught invocations, supplied callbacks and retyping. All read
   the stored convention. The whole run now prints `f(21)=42` and
   matches through the last line. The repeat after the helper naming
   correction in `9c2250b70` gave the same output and census TSV.

## Coverage

| Measure | At `3000cae49` | Joined |
| --- | ---: | ---: |
| Bodies lowered | 3,392 / 3,409 | 3,470 / 3,470 |
| Statements lowered | 12,369 / 12,880 | 12,917 / 12,917 |
| Members marked waiting | 153 | 81 |
| Runnable samples matching | 104 / 115 | 115 / 115 |
| All standalone projects matching | 109 / 124 | 120 / 124 |

The [census](../CENSUS.md) has zero refusals, rejected bodies, crashes or
declaration failures. The normal and census paths use the same checked
lowering callback. The [standalone comparison](../SAMPLES.md) excludes
the orchestrator. The additional nine projects include four with no
entry point, four nested projects and the `Testing` library.

The eleven samples now matching come from three groups.

* Routes — `OpenUnions`, `PackedTypes`, `RuntimeDependentValues`.
* Supplied — `DropSemantics`, `EnumObjects`, `NewtypeClones`,
  `ProofArithmetic`, `StandardList`, `StandardSurface`.
* Waits — `ResultFoundation`, `SubstructuralFieldDiscipline`.

## Replaying the source tips

Each compiler was built separately with the pinned Storm checkout. Each
ran its own set of manifests under `programs/` and `facts/programs/`
and the same 124 standalone projects. The external fixture follows
[CALLS](../facts/CALLS.md). Each row includes one deliberate exceptional
probe exit in addition to successes and refusals.

| Staged compiler | Probe projects | Successes | Refusals | Successful standalone projects |
| --- | ---: | ---: | ---: | ---: |
| Parent | 203 | 183 | 19 | 109 |
| Routes | 206 | 186 | 19 | 112 |
| Supplied | 211 | 190 | 20 | 115 |
| Waits | 207 | 189 | 17 | 111 |
| Join | 218 | 199 | 18 | 120 |

All prior successes kept their exit status and stdout bytes. Libraries
compare successful builds. `Testing` passed five tests on each run,
excluding runner paths and timings from comparison. The exceptional
probe kept its stdout, exception and exit 134. Refusals compare the full
diagnostics with scratch roots removed. The only changed refusal among
projects still refused is `ArgumentRefReturnPack`. The parent, routes and
supplied gave `MIST0736: The staged pipeline cannot emit reference rebind
without a surviving place.` Waits provides the source diagnostic below.

A separate replay on standard compared all 203 parent probes with the
joined standard compiler. It preserved 180 successes, 21 refusals and
two exceptional exits. The exceptional cases compare exit, stdout and
exception type and message. Runtime stack frames are excluded.

## Differences between pipelines

All standalone comparisons agree. Of 218 probes, 186
succeed identically and 16 have identical refusals. The following 16
differ. The tables show the differing stdout lines, using a slash between
lines. A diagnostic means empty stdout and exit 1. Printed results exit
0 unless marked otherwise. The full diagnostic text follows the tables.

### Expected from [wave three](wave-3.md)

| Probe | Standard | Staged | Reason |
| --- | --- | --- | --- |
| L00 | `conversion:  read after` | `conversion:  read before` | The tuple read is saved before conversion. |
| L01 | Under default, `bump ran / threw: True` | `threw: True` | The earlier initializer throws first. |
| L02 | `property pattern: N 0, matched True` | `property pattern: N 1, matched True` | The copy is made at transfer. |
| L03 | `interpolation: read after / concatenation: read after` | `interpolation: read before / concatenation: read before` | Formatting uses the saved input. |
| L05 | `tuple over abstract: read after` | `tuple over abstract: read before` | The tuple read precedes the getter. |
| L06 | `list pattern: read after` | `list pattern: read before` | The subject is read before Count. |
| ConstructorThatThrows | Ends with `Handle(60) opened`, exit 134 | Adds `Handle(60).Drop() called`, exit 134 | Both throw `ArgumentOutOfRangeException`. Staged releases the acquired field on failure. |
| ArgumentIndexerRef | MIST0626 | `2 / 2` | The accessor lends its index. |
| StructMemberThatWaits | `left=5 right=0 mine=3` | `left=5 right=7 mine=3` | Synchronous completion preserves the receiver write under ownership 21.4. |
| CallWaitingExtension | MIST0627 | `wait / 7` | The extension accessor completes synchronously. |
| CallWaitingPattern | MIST0627 | `wait / 7` | The guarded pattern can call the waiting getter. |
| FunctionsWait | MIST0627 | `2 3 1 1 / 4` | The struct accessor and callback use their selected conventions. |

### Already on the named branch

| Branch | Probe | Standard | Staged | Reason |
| --- | --- | --- | --- | --- |
| Waits | AbstractAfterRebind | Empty stdout, exit 134, runtime binder rejects the argument to `Sink.Inspect<object>` | `other closing` | The allocated view reads the replacement after rebinding, as required by unknown type 7.4 and 8.1 and ref parameters 5.4–5.5. |
| Waits | ArgumentRefReturnPack | MIST0003 | MIST0657 | Variadics 4.2–4.3 and 7.4 bind the suffix to `inner`. Its lifetime is too short under ref parameters 5.5, 5.8 and 6.1. |
| Waits | WaitsConstructor | MIST0627 | `17 / 17` | Construction waits for completion under structured concurrency 5. |
| Supplied | SuppliedQueryBlock | MIST0003 | MIST0736 | The predicate retains statements after folding. Staged refuses the unsupported expression tree before printing. |

**Fixed.** The previous `CallWaitingConstructor` refusal is gone. Both
pipelines print `7`. The combined local function failure above was the
only additional stop in the whole program. No staged run in this corpus
ended in a generated C# diagnostic or an internal compiler error.

## All remaining refusals

Paths are relative to the repository, the staged spike or the output
directory. The probe name prefixes the one diagnostic without a path.

### Both pipelines, standalone projects

```text
samples/ClrRefReadonly/mist.toml: error MIST0108: Project 'ClrRefReadonly' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
samples/Tuples/mist.toml: error MIST0108: Project 'Tuples' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
samples/TypeAliases/mist.toml: error MIST0108: Project 'TypeAliases' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
samples/TypeUnions/mist.toml: error MIST0108: Project 'TypeUnions' produces an executable but declares no entry point. Add a 'static void Main()' method, or set output type to library.
```

### Both pipelines, probes

```text
facts/programs/AbstractRefBind/Program.mist(41,35): error MIST0649: This argument cannot supply the exact construction 'Box<unknown>' required by the abstract parameter.
facts/programs/ArgumentContextPack/Program.mist(17,21): error MIST0132: Context-bound variable 'label' is not reassignable, so it cannot be passed as a ref argument.
facts/programs/ArgumentFrozenPackControl/Program.mist(17,26): error MIST0138: Cannot read 'box', lent to 'Ignore' as 'box', which reads it as frozen, from pure method 'Check': it is external and can change between reads; a pure scope reads only what it owns, what it holds frozen, and stable fields.
facts/programs/ArgumentRefReturnControl/Program.mist(17,34): error MIST0657: Cannot rebind ref local 'result': the referenced storage ends before the local goes out of scope.
facts/programs/CallDiscardedIndexPure/Program.mist(21,21): error MIST0139: Cannot read 'this[]' from pure method 'Matches': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
facts/programs/CallDiscardedPropertyPure/Program.mist(19,23): error MIST0139: Cannot read 'Reading' from pure method 'Matches': it is unmarked; a pure callee, or a local one on an owned receiver would be needed.
facts/programs/CallTupleSetter/Program.mist(24,9): error MIST0210: Cannot assign to a tuple literal: the left-hand side of an assignment must be a variable, a field, a property, an indexer, an array or span element, or a result returned by ref.
facts/programs/CallTupleSetter/Program.mist(33,22): error MIST0209: Cannot take a reference to a selection in a call that awaits: it is not a storage location, so it cannot be passed as the ref receiver of 'Write'. Only a variable, a field, an array or span element, or a result returned by ref can be.
facts/programs/CallWaitingConstructorControl/Program.mist(28,31): error MIST0277: Argument '0' is not proven to satisfy the refinement constraint '>= 0 and < Count' on parameter 'index' (fails when values.Count <= 0).
facts/programs/CallWaitingPatternControl/Program.mist(22,22): error MIST0209: Cannot take a reference to a selection in a call that awaits: it is not a storage location, so it cannot be passed as the ref receiver of 'Write'. Only a variable, a field, an array or span element, or a result returned by ref can be.
facts/programs/OutInitializes/Program.mist(11,39): error MIST0220: Local variable 'value' is read before being definitely assigned.
facts/programs/PackRefTailSingle/Program.mist(26,18): error MIST0272: Cannot assign 'int' to 'Zero' without proving its refinement '== 0' (fails when value <= -1): narrow the value with a pattern first.
facts/programs/PlainReceiverAlias/Program.mist(20,18): error MIST0272: Cannot assign 'int' to 'Zero' without proving its refinement '== 0' (fails when Value <= -1): narrow the value with a pattern first.
facts/programs/ReturnedAfterAssignment/Program.mist(22,18): error MIST0272: Cannot assign 'int' to 'Zero' without proving its refinement '== 0' (fails when Value <= -1): narrow the value with a pattern first.
facts/programs/ReturnedPackTailSingle/Program.mist(19,18): error MIST0272: Cannot assign 'int' to 'Zero' without proving its refinement '== 0' (fails when Value <= -1): narrow the value with a pattern first.
facts/programs/TakeSameIndexLiteral/Program.mist(8,9): error MIST0519: Cannot take 'values[]' into itself: the two sides of ':=' must be distinct locations.
facts/programs/TupleTarget/Program.mist(9,9): error MIST0210: Cannot assign to a tuple literal: the left-hand side of an assignment must be a variable, a field, a property, an indexer, an array or span element, or a result returned by ref.
```

### Staged side of differing probes

```text
SuppliedQueryBlock — error MIST0736: The staged pipeline cannot emit lambda expression tree requiring statements or unsupported expressions.
facts/programs/ArgumentRefReturnPack/Program.mist(17,34): error MIST0657: Cannot rebind ref local 'result': the referenced storage ends before the local goes out of scope.
```

### Standard side of differing probes

```text
ArgumentRefReturnPack/Program.cs: error MIST0003: Cannot ref-assign 'Pick_0(default(System.ValueTuple), ref inner)' to 'result' because 'Pick_0(default(System.ValueTuple), ref inner)' has a narrower escape scope than 'result'.
SuppliedQueryBlock/Program.cs: error MIST0003: A lambda expression with a statement body cannot be converted to an expression tree
facts/programs/ArgumentIndexerRef/Program.mist(5,21): error MIST0626: The C# backend cannot lend this location to 'this[]' because no index expression can write 'ref' and no C# indexer can take a 'ref' parameter. Use a named method with a 'ref' parameter.
facts/programs/CallWaitingExtension/Program.mist(8,5): error MIST0627: The C# backend cannot carry this asynchronous operation through an extension accessor.
facts/programs/CallWaitingPattern/Program.mist(22,75): error MIST0627: The C# backend cannot carry this asynchronous operation through a property pattern.
programs/FunctionsWait/Program.mist(20,5): error MIST0627: The C# backend cannot carry this asynchronous operation through an expression-bodied accessor on a struct receiver.
programs/WaitsConstructor/Program.mist(7,5): error MIST0627: The C# backend cannot carry this asynchronous operation through a static or parameterless constructor.
```

## Structure and validation

* The [state inventory](state.md) covers mutable instance state and
  [homes](homes.md) records the shared decisions. The only analysis
  import outside `Facts/` is `Mist.ProgramAnalysis.Content`. There are
  no imports from the old emitter. The only source reference to thread
  or async local storage outside the old folders names the generated
  program's context cell type.
* Inspection of `Mist.Core.dll` found nine thread-static fields on the
  exempt generated parser and no other ambient fields outside the two
  old folders. All 2,760 writable static fields under analysis, model
  and staged were compiler-generated delegate caches. The join adds
  no authored mutable static state. See [caches](caches.md) for
  readonly references to shared data.
* The old emitter and lowering directories, existing rule directory,
  Storm checkout at `b71f60543`, samples and baseline are unchanged.
  The extra rebind diagnostic comes from the staged entry check.
* Five independent staged builds each of `StructuredContext` (32 files)
  and `UnknownType` (4 files) gave identical relative paths and bytes
  across all five output trees for each sample.
* The Tier 1 regression checks delegate storage through an alias. The
  Tier 2 regression checks the forwarder and its invocation in a
  hand-built body. The focused ledger `20261227-161632-1-7F1erj`
  passed 358 tests.
* All builds and runs used .NET SDK 10.0.113 at macOS background
  priority. The final solution build had zero warnings and errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 with no
  diagnostics.
* The full `dotnet test Mist.slnx` run used those binaries. Ledger
  `TestResults/ledger/20261227-162502-2-ID2RaH` recorded 39,828 passes
  across four assemblies, zero skips and zero failures in 142 seconds.
  The failure file is empty.
