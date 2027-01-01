# State in the staged emitter

Stage 3 gives each statement and nested function its own binding scope.
A statement can open a protected region that takes the rest of its block.
Its bindings and its output destination therefore have different lifetimes.

## Scope and output

| Previous field | How the value travels | Why |
| --- | --- | --- |
| `BodyLowering.current` | One `StatementWriter` per body. `Scope` records the stack depth, runs the callback and unwinds to that depth in `finally`. `Protect` directs subsequent output to the `During` block of an `OnExit`. | Almost every operation emits. The callback can open several nested cleanups before it returns or throws. |
| `BodyLowering.bound` | `WithBindings` passes a copy of the `StepScope` argument with a fresh list. It inserts declarations at the original block and offset after the work succeeds. | Expressions share bindings within the statement. A nested statement or function gets its own declarations even if output moves into a protected region. |
| `BodyLowering.delivered` | `StepScope.Result` starts at the closed method result. Functions supply their own result. `CopyStorage` takes the result directly. | Both explicit returns and failure returns inside expressions need the enclosing function's result. |
| `BodyLowering.varying` | The subject supplies `StepScope.Varying` to an `is` test or switch arm. Nested pattern parts inherit it. | A test inside a guard can have a different subject. |
| `BodyLowering.closedTests` | `StepScope.Evaluate` passes a callback that marks a local Boolean and also notifies enclosing tests. It returns the operand and the Boolean together. | Each caller needs to know whether any type test closed during this evaluation. No body-wide counter or subtraction is needed. |
| `BodyLowering.self` | Readonly `receiverLocal` and `implicitReceiver` identify the declared receiver and the possible parameter. `Self` resolves the latter through the existing local map. | The receiver in the body header must stay distinct from the parameter used as a receiver in a conversion. |
| `BodyLowering.flags`, `gated`, `filled` | `Releases` owns the collections and the emitted changes. Callers request `Acquired`, `ApplyGatedMarks`, `SwapFlags`, `Assign` or `Deliver`. | A conditional handoff happens only on the present path. A swap snapshots both flags before either store. |
| `BodyPaths.loops` | `IndexScope` passes a fresh read set to the index walk and unions it into the enclosing set on return. | A nested loop contributes reads to its parent without a stack to restore. |
| `BodyPaths.tracked` | `SlotOf` adds tracked Boolean temporaries to a readonly list when it first assigns their slots. | This is a subset of the slot index, available in the same order without a second scan. |
| `BodyContent.scopes` | `Scopes(body)` owns a lazy cache keyed by block identity. | The scoped-local query reuses the body reading. The staged escape check uses the source graph before lowering. |
| `SourcePrinter.source`, `depth` | Constructor arguments choose a buffer and indentation. `Braced` gives its callback a nested printer. A lambda uses a separate buffer at the same depth. | Nested printing cannot redirect later lines in the enclosing file. |
| `SourcePrinter.names`, `used`, `imports` | Methods get fresh local name tables. Blocks share the tables. A lambda copies them at entry. Printers for a file share its imports. | A nested function must see names already assigned to captured locals. |

## Mutable fields

The [tail audit](tail.md) compares source declarations with the instance
fields of the compiled assembly, including nested types and primary
constructor captures. The three branches add no mutable field under `Staged/`.
The query projection changes the key of one existing dictionary. View
reach and primitive companions use the existing declaration queue.

The tables cover all C# under `Source/Mist/Backends/CSharpTranspiler/Staged/`,
including `Facts/`. They count readonly collections, mutable buffers, primary
constructor captures of collections and mutable collection properties. A
writer changes contents or increments a field. A reader consumes the value
or looks up contents. A write alone does not count as a separate lookup.
`Build` means populated only when constructed. Immutable values, readonly
references to input models and analysis services, and method-local scratch
have no rows. References to other builders point to the rows for those builders.

File names omit `.cs`. For a partial class, **base** means the file named
after the class, and a suffix such as **Index** means `BodyPaths.Index.cs`
in the `BodyPaths` table. A slash identifies a folder.

### Steps

| Class | Field | Owner | Readers | Writers |
| --- | --- | --- | --- | --- |
| BodyLowering | `temporaries` | base | base, Places, Releases | base, Places, Releases |
| BodyLowering | `output` | base | base, Chosen, Statements, Releases | base, Chosen, Statements, Releases via StatementWriter |
| StatementWriter | `blocks` | BodyLowering | BodyLowering | BodyLowering |
| StepScope | `Bindings` | BodyLowering | Patterns, Statements | Patterns, fresh list in BodyLowering and Statements |
| BodyLowering | `locals` (ordered) | base | base, Captures, Closed, Expressions, LocalFunctions, Releases, Values | base, Alternatives, Arrays, Captures, Contexts, Deferred, Iteration, LocalFunctions, Packs, Patterns, Values |
| BodyLowering | `contexts` | Contexts | base | Contexts |
| BodyLowering | `loans` | Temporaries | Temporaries, Releases | Temporaries |
| BodyLowering | `flags` | Releases | Releases | Releases |
| BodyLowering | `gated` | Releases | Releases | Releases |
| BodyLowering | `filled` | Releases | Releases | Releases |
| BodyLowering | `types`, `calls`, `fields` (each a `ReachOrder`) | Closed | base, Closed | Closed |
| BodyLowering | `visited` | Census | Census | Census |
| BodyLowering | `refusals` | Census | Census, Expressions, Patterns, Statements | Census via BodyRefusals |
| AccessTarget | `Keys` | Accessors | Accessors | Build in Accessors |
| Observations | `Members`, `Parts` | Observations | Observations, Operators | Build in Observations |

The only reassignable field in `BodyLowering` is the name counter. The
`flags` in enum iteration is local to the loop builder.
`StepScope` carries inputs and a binding destination. `Quoted` and
`FreshElement` travel by value with that scope. The callback's Boolean
lives for one evaluation.

### Check

| Class | Field | Owner | Readers | Writers |
| --- | --- | --- | --- | --- |
| BodyPaths.IndexScope | `LoopReads`, `Locals` | Index | Index | Index, per loop and per block |
| BodyPaths | `slots` | Index | Index, base, Steps, Exits | Index |
| BodyPaths | `order`, `lastRead` | Index | Index, base | Index |
| BodyPaths | `declaredAt` | Index | Index | Index |
| BodyPaths | `declared` | Index | base | Index |
| BodyPaths | `tracked` | base | base | Index |
| BodyPaths | `releases`, `flagStores`, `declarations` | Index | Index | Index |
| BodyPaths | `flags` | Index | Index, Exits | Index |
| BodyPaths | `presence` (ordered) | Index | Index, base, Steps | Index |
| BodyPaths | `copies`, `sources` | Index | Index | Index |
| BodyPaths | `yielded` (reach order) | Index | Index | Index via Yield, including ReleasedInput acquisitions |
| BodyPaths | `held` (ordered) | Index | Index, base, Steps | Index |
| BodyPaths | `own` | Index | Steps, Exits | Index |
| BodyPaths | `functions` | Index | base | Index |
| BodyPaths | `cleanup` | Exits | Steps, Exits | Index |
| BodyPaths.Flow | `exits` | base | base, Steps, Exits | base, Steps, Exits |

The check indexes the finished steps independently. Its flag map associates
a declaration with a duty. It has no access to the builder's flag map.

### Remaining classes

| Class | Field | Owner | Readers | Writers |
| --- | --- | --- | --- | --- |
| ProgramFacts | `declarations` | Facts/ProgramFacts | base, ReleaseDuties | Build in base, memoization in analysis |
| BodyContent | `scopes` | Facts/BodyContent | base | base |
| WaitFacts | `readings` (ordered) | Facts/WaitFacts | base | Build in base |
| ReachOrder | `seen`, `items` | Data/ClosedProgram | Contains, Add, Items | Add on first reach |
| ValueClosings | `exceptions` | Data/ValueClosings | ExceptionSlot, WithAssociations | ExceptionSlot on first use of a key |
| ValueClosings | `types`, `implicitConstructors` | Data/ValueClosings | base | base |
| ValueClosings | `Carriers` | Data/ValueClosings | StagedProgram, BodyLowering.Deferred, BodyLowering.Extensions | Data/ExtensionCarriers |
| ExtensionCarriers | `carriers` | Data/ExtensionCarriers | Of, Close via Of | Of on first reach of a block |
| ExtensionCarriers | `projected` | Data/ExtensionCarriers | Supplied | Supplied on first reach of a method and query flag |
| StagedCensus | `rows` | Data/StagedCensus | base via Rows, then Driver/StagedCensusReport | base |
| CensusRow | `Details` | Data/StagedCensus | Driver/StagedCensusReport | Build in Data/StagedCensus |
| BodyRefusals | `reasons` | Data/StagedCensus | Data/StagedCensus | Data/StagedCensus |
| LoweredBlock | `Statements` | Data/Statements | BodyLowering, BodyLowering.Statements, BodyLowering.Chosen, BodyLowering.Closed, BodyPaths, BodyPaths.Index, BodyShape, StepWalk, WaitAnalysis, WaitSafety, TreeBuilder | BodyLowering, BodyLowering.Statements, BodyLowering.Chosen, WaitAnalysis on copies |
| CloseDeclarations | `types` (reach order), `methods`, `supplied`, `members` | Declarations/CloseDeclarations | base | base |
| CloseDeclarations | `pending` | base | From | base, Views via ReachViewSlot and ReachViewBody |
| CloseDeclarations | `declarations` (ordered) | base | base, Views | base including primitive companions, Views on first allocation |
| CloseDeclarations | `signatures` | base | base, Views | base, Views |
| CloseDeclarations | `values` | base | base | Data/ValueClosings |
| CloseDeclarations | `census` | base | base | Data/StagedCensus |
| BodyRequest | `Values` | Requests/AnalysisHandoff | BodyLowering and its Accessors, Alternatives, Arrays, Attempts, Calls, Closed, Defaults, Deferred, Expressions, Extensions, Iteration, Optionals, Packs, Patterns, Places, StorageCopies, TuplePatterns and Values parts | Initialized in AnalysisHandoff or StagedProgram, contents in Data/ValueClosings |
| WaitSafety.Scope | `Locals`, `Following`, `After` | Safety/WaitSafety | Enter, Visit | Enter builds the suffix array and copies locals, Visit sets After and adds declarations |
| WaitSafety | `waits` | Safety/WaitSafety | base | base |
| TreeBuilder | `locals` | Tree/TreeBuilder | Local, Reference | Local, MethodOf for the explicit companion receiver, MemberBlock for captured self |
| TreeBuilder | `sharedCalls` | base | base | Build in base |
| TreeBuilder | `patterns` (ordered) | Regex | Regex, base | Regex on first reach |
| TreeBuilder | `contexts` | Contexts | Contexts, base | Contexts |
| TreeBuilder | `stores` | StaticStorage | base | base |
| TreeCleanup | `uses` | Cleanup/TreeCleanup | base, TemporaryFolding | Build in base, then TemporaryFolding |
| TreeCleanup | `parameters` | base | base, TemporaryFolding | Build in base |
| TemporaryFolding | `uses` | Cleanup/TemporaryFolding | base | base, shared with TreeCleanup |
| TemporaryFolding | `parameters` | base | base | Build in TreeCleanup |
| TemporaryFolding | `output` | Cleanup/TemporaryFolding | TreeCleanup, TemporaryFolding | TreeCleanup, TemporaryFolding |
| SourcePrinter | `source` | Printing/SourcePrinter | PrintFile, lambda printing | Line |
| SourcePrinter | `names`, `used` | base | local naming and nested lambda creation | Method reserves imports, local naming reserves identifiers, lambda printer copies both tables |
| SourcePrinter | `imports` | base | Method, type name printing | PrintFile |

`BodyRequest.Values` points at the program's `ValueClosings`. The door
wraps analysis services, including `FlowContent`, `BodyLifetimes` and
`MemberWaits`. The mutable tables inside those services are outside
`Staged/`. Requests, wait rewriting, storage selection and the coordinator
have no additional mutable fields. Wait rewriting fills new blocks, and
the coordinator passes the same closings to declarations and requests.

`TreeBuilder.copied` is an immutable index over fields and properties. The
transfer bit tells field generation which storage receives writes. The
per-body `StepScope` carries the entry flag and the current loan by value.
The program passes a frozen set of forwarded contracts and fixed
contract and argument queries into `ValueClosings`. The per-call retained
indices and function flags are immutable. The companion and instance
name maps in `Representation.Choose` are local to that call. The monitor
in an exchange bridge, context cells and per-closing stores belong to the
emitted program.
`ProgramFacts` uses the bound program's graph for body queries and keeps
a separate graph for declaration queries without inferred ownership.
See [caches](caches.md) for analysis state and [homes](homes.md) for
decisions shared by several stages.

## What can be tested directly

* **Tier 1.** A test with internal access can construct a `StepScope`
  from a type and a binding list, supply a test returning a hand-built
  operand, and observe closure in nested and sibling evaluations.
  `StatementWriter.Scope` can be exercised with a callback that writes,
  opens protected suffixes and throws. The caller can inspect the enclosing
  destination afterward. Neither requires a model or a body.
* **Tier 1 outside the builder.** The shared operation input order is
  accessible through `StepWalk.DirectOperands`. The checks on types and
  operands already exposed by `TypeClasses`, `ConversionFacts` and the
  door can still take hand-built inputs.
* **Inside the builder.** `WithBindings`, `Delivered`, `IsSequenceLength`,
  the pattern and return decisions and the release methods are private.
  A scope argument makes their inputs visible but does not expose a
  callable entry point. They also use a request, closing, local identities,
  facts, duties or output established at body entry. In particular, a
  gated handoff spans evaluation and the eventual call. The existing
  Tier 2 entry points remain `BodyLowering.Lower` and `Inspect` with a
  hand-built request.

## Historical output comparison before the order audit

The reference was the second-wave join at `ff9c0e170`. The comparison used
SDK 10.0.113 and the same working and output paths for each invocation.
For each manifest we compared the set of generated paths, raw file bytes,
exit code, stdout and stderr. Libraries used `build`, executables used
`run`. The staged `Testing` library also passed its five tests separately.

| Inputs | Staged C# files | Result on each revision |
| --- | ---: | --- |
| 125 programs and 39 facts programs | 373 | 134 exited 0, 29 refused, `ConstructorThatThrows` exited 134 |
| 125 sample manifests including AllFeaturesV2 | 649 | 80 succeeded, 45 refused |
| AllFeaturesV2 census | 0 | 3,047 of 3,189 bodies and 10,456 of 12,653 statements lowered, no rejection or crash |

All process results matched, including every refusal. The census TSV was
byte-identical. Standard AllFeaturesV2 matched the 112,314-byte baseline
and wrote nothing to stderr.

The first two full captures differed in the order of forwarders in two
files. In those captures `ForwardersFor` and `ViewForwarders` enumerated
the signature dictionary and `TreeBuilder.FileOf` emitted that order. The first repeat of each revision reproduced
the other revision's original files exactly. Further runs produced the
same set of byte-identical output trees on both revisions.

| Sample and varying file | Join runs | Changed runs | Distinct orders on each |
| --- | ---: | ---: | ---: |
| StructuredContext, `StructuredContext.OpenKeyReader.g.cs` | 15 | 15 | 2 permutations of two forwarders |
| UnknownType, `UnknownType.MyList__1.g.cs` | 20 | 35 | 6 permutations of three forwarders |

No comparison sorted the generated text. The current `Representation`
builds an ordered slot lookup by declaration position, preserving reach
order for ties. Both forwarder paths use it. See [wave three](wave-3.md)
for the five consecutive comparisons of each sample.

## Closing paths and field assignments (MIST-4641)

Entry and declaration roots start with an empty path. Each dequeued body
supplies its path to both type and call discovery. Discovery extends the path
for the current closing and passes it through member, type and view discovery
to the next queue item. The census callback takes its discovery input as an
argument.

I checked field stores in `Mist.Core.dll` against the staged source, including
nested types, primary constructor captures and mutable auto-properties. This
table lists assignments outside a field's declaration and constructor.
The earlier inventory covers changes to collection contents. Init-only
properties are assigned when their objects are created or copied.

| Field | Writers | Purpose |
| --- | --- | --- |
| `BodyLowering.temporaries` | `Temporary` in `Steps/BodyLowering.cs`, `Acquire` in `Steps/BodyLowering.Places.cs`, and `Flag` in `Steps/BodyLowering.Releases.cs` | Issues names from one sequence per lowered body. |
| Backing field of `WaitSafety.Scope.After` | `Scope.set_After`, called by `Visit` in `Safety/WaitSafety.cs` | Keeps the current statement's suffix within one block scope. `StepWalk.Visit` supplies the statement index to the visit callback. The callback that enters a child block reads the suffix from that same scope. Passing the index directly would change the shared traversal callback contract. |

The comparison uses base `4ef65a7ea` and SDK 10.0.113. All 1,343 staged C#
files for `AllFeaturesV2` match by path and raw bytes. Both runs exited 0 with
empty stderr and wrote the 112,314-byte stdout baseline. The 248 standard C#
files and the 10,782-line staged census TSV also match across revisions.

Staged `GrowingUse` exited 1 both times with empty stdout and the same stderr.

```text
error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
```

The standard build of `GrowingUse` exited 0 on both revisions. With the
optional census enabled, both revisions exited 134 with the same stack
overflow in the wait analysis.

The sweep covered all 403 checked-in manifests: 125 samples, 201 staged
programs, 39 facts probes, and 38 older probes. It used the same source,
working, and output paths on each revision. Libraries and `GrowingUse`
used `build`, and the other executables used `run`. Exit status, stdout, and
stderr matched exactly in all 806 comparisons across the two pipelines.

| Pipeline | Exit 0 | Exit 1 | Exit 7 | Exit 134 |
| --- | ---: | ---: | ---: | ---: |
| Staged | 369 | 32 | 1 | 1 |
| Standard | 364 | 36 | 1 | 2 |

Both pipelines also passed all five `samples/Testing` tests on both
revisions. Only the restore and test durations varied in that command's
stdout.

`dotnet build Mist.slnx` reported zero warnings and zero errors.
`dotnet format Mist.slnx --verify-no-changes` exited 0. The full solution test
run passed all 39,941 tests, including all seven unchanged Tier 2
`ClosingPathTests` cases. The ledger is
`TestResults/ledger/20261227-195518-2-q6nIQ8`.
