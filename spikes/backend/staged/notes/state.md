# State in the staged emitter

Stage 3 gives each statement and nested function its own binding scope.
A statement can open a protected region that takes the rest of its block.
Its bindings and its output destination therefore have different lifetimes.

## What changed

| Previous field | How the value travels | Why |
| --- | --- | --- |
| `BodyLowering.current` | One `StatementWriter` per body. `Scope` records the stack depth, runs the callback and unwinds to that depth in `finally`. `Protect` directs subsequent output to the `During` block of an `OnExit`. | Almost every operation emits. The callback can open several nested cleanups before it returns or throws. |
| `BodyLowering.bound` | `WithBindings` passes a copy of the `StepScope` argument with a fresh list. It inserts declarations at the original block and offset after the work succeeds. | Expressions share bindings within the statement. A nested statement or function gets its own declarations even if output moves into a protected region. |
| `BodyLowering.delivered` | `StepScope.Result` starts at the closed method result. Functions supply their own result. `CopyStorage` takes the result directly. | Both explicit returns and failure returns inside expressions need the enclosing function's result. |
| `BodyLowering.varying` | The subject supplies `StepScope.Varying` to an `is` test or switch arm. Nested pattern parts inherit it. | A test inside a guard can have a different subject. |
| `BodyLowering.closedTests` | `StepScope.Evaluate` passes a callback that marks a local Boolean and also notifies enclosing tests. It returns the operand and the Boolean together. | Each caller needs to know whether any type test closed during this evaluation. No body-wide counter or subtraction is needed. |
| `BodyLowering.self` | Readonly `receiverLocal` and `implicitReceiver` identify the declared receiver and the possible parameter. `Self` resolves the latter through the existing local map. | The receiver in the body header must stay distinct from the parameter used as a receiver in a conversion. |
| `BodyLowering.flags`, `gated`, `filled` | `Releases` owns the collections and the emitted changes. Callers request `Acquired`, `ApplyGatedMarks`, `SwapFlags`, `Assign` or `Deliver`. | A conditional handoff happens only on the present path. A swap snapshots both flags before either store. |
| `BodyPaths.loops` | `Repeat` passes a fresh read set to the index walk and unions it into the enclosing set on return. | A nested loop contributes reads to its parent without a stack to restore. |
| `BodyPaths.tracked` | `SlotOf` adds tracked Boolean temporaries to a readonly list when it first assigns their slots. | This is a subset of the slot index, available in the same order without a second scan. |
| `BodyContent.scopes` | `Scopes(body)` owns a lazy cache keyed by block identity. | Both reference queries need the same analysis reading for a particular body. |
| `SourcePrinter.source`, `depth` | Constructor arguments choose a buffer and indentation. `Braced` gives its callback a nested printer. A lambda uses a separate buffer at the same depth. | Nested printing cannot redirect later lines in the enclosing file. |
| `SourcePrinter.names`, `used`, `imports` | Methods get fresh local name tables. Nested printers share those tables and all printers for a file share its imports. | A nested function must see names already assigned to captured locals. |

## Mutable fields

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
| BodyLowering | `locals` | base | base, Captures, Closed, Expressions, LocalFunctions, Releases, Values | base, Alternatives, Arrays, Captures, Contexts, Deferred, Iteration, LocalFunctions, Packs, Values |
| BodyLowering | `contexts` | Contexts | base | Contexts |
| BodyLowering | `loans` | Temporaries | Temporaries, Releases | Temporaries |
| BodyLowering | `flags` | Releases | Releases | Releases |
| BodyLowering | `gated` | Releases | Releases | Releases |
| BodyLowering | `filled` | Releases | Releases | Releases |
| BodyLowering | `types`, `calls`, `fields` | Closed | base, Closed | Closed |
| BodyLowering | `visited` | Census | Census | Census |
| BodyLowering | `refusals` | Census | Census, Expressions, Patterns, Statements | Census via BodyRefusals |
| AccessTarget | `Keys` | Accessors | Accessors | Build in Accessors |
| Observations | `Members`, `Parts` | Observations | Observations | Build in Observations |

The only reassignable field in `BodyLowering` is the name counter. The
`flags` in enum iteration and `filled` in coalescing are local variables.
`StepScope` carries inputs and a binding destination. The callback's
Boolean lives for one evaluation.

### Check

| Class | Field | Owner | Readers | Writers |
| --- | --- | --- | --- | --- |
| BodyPaths | `slots` | Index | Index, base, Steps, Exits | Index |
| BodyPaths | `order`, `lastRead` | Index | Index, base | Index |
| BodyPaths | `declaredAt` | Index | Index | Index |
| BodyPaths | `declared` | Index | base | Index |
| BodyPaths | `tracked` | base | base | Index |
| BodyPaths | `releases`, `flagStores`, `declarations` | Index | Index | Index |
| BodyPaths | `flags` | Index | Index, Exits | Index |
| BodyPaths | `presence` | Index | Index, base, Steps | Index |
| BodyPaths | `copies`, `sources`, `yielded` | Index | Index | Index |
| BodyPaths | `held` | Index | Index, base, Steps | Index |
| BodyPaths | `own` | Index | Steps, Exits | Index |
| BodyPaths | `functions` | Index | base | Index |
| BodyPaths | `cleanup` | Exits | Steps, Exits | Index |
| BodyPaths.Flow | `exits` | base | base, Steps, Exits | base, Steps, Exits |

The check indexes the finished steps independently. Its flag map associates
a declaration with a duty. It has no access to the builder's flag map.

### Remaining classes

| Class | Field | Owner | Readers | Writers |
| --- | --- | --- | --- | --- |
| BodyContent | `scopes` | Facts/BodyContent | base | base |
| WaitFacts | `readings` | Facts/WaitFacts | base | Build in base |
| ValueClosings | `types`, `implicitConstructors` | Data/ValueClosings | base | base |
| ValueClosings | `Carriers` | Data/ValueClosings | StagedProgram, BodyLowering.Deferred, BodyLowering.Extensions | Data/ExtensionCarriers |
| ExtensionCarriers | `carriers`, `projected` | Data/ExtensionCarriers | base | base |
| StagedCensus | `rows` | Data/StagedCensus | base via Rows, then Driver/StagedCensusReport | base |
| CensusRow | `Details` | Data/StagedCensus | Driver/StagedCensusReport | Build in Data/StagedCensus |
| BodyRefusals | `reasons` | Data/StagedCensus | Data/StagedCensus | Data/StagedCensus |
| LoweredBlock | `Statements` | Data/Statements | BodyLowering, BodyLowering.Statements, BodyLowering.Chosen, BodyLowering.Closed, BodyPaths, BodyPaths.Index, BodyShape, StepWalk, WaitAnalysis, WaitSafety, TreeBuilder | BodyLowering, BodyLowering.Statements, BodyLowering.Chosen, WaitAnalysis on copies |
| CloseDeclarations | `types`, `methods`, `pending`, `supplied`, `members` | Declarations/CloseDeclarations | base | base |
| CloseDeclarations | `declarations` | base | base, Views | base |
| CloseDeclarations | `signatures` | base | base | base, Views |
| CloseDeclarations | `values` | base | base | Data/ValueClosings |
| CloseDeclarations | `census` | base | base | Data/StagedCensus |
| BodyRequest | `Values` | Requests/AnalysisHandoff | BodyLowering and its Accessors, Alternatives, Arrays, Attempts, Calls, Deferred, Expressions, Extensions, Iteration, Packs, Patterns and Values parts | Initialized in AnalysisHandoff or StagedProgram, contents in Data/ValueClosings |
| WaitSafety | `waits` | Safety/WaitSafety | base | base |
| TreeBuilder | `locals` | Tree/TreeBuilder | base | base |
| TreeBuilder | `cloneCalls`, `copiedFields`, `copiedProperties` | base | base | Build in base |
| TreeBuilder | `contexts` | Contexts | Contexts, base | Contexts |
| TreeBuilder | `stores` | StaticStorage | base | base |
| TreeCleanup | `uses` | Cleanup/TreeCleanup | base, TemporaryFolding | Build in base, then TemporaryFolding |
| TreeCleanup | `parameters` | base | base, TemporaryFolding | Build in base |
| TemporaryFolding | `uses` | Cleanup/TemporaryFolding | base | base, shared with TreeCleanup |
| TemporaryFolding | `parameters` | base | base | Build in TreeCleanup |
| TemporaryFolding | `output` | Cleanup/TemporaryFolding | TreeCleanup, TemporaryFolding | TreeCleanup, TemporaryFolding |
| SourcePrinter | `source`, `names`, `used`, `imports` | Printing/SourcePrinter | base | base |

`BodyRequest.Values` points at the program's `ValueClosings`. The door
wraps analysis services, including `FlowContent`, `BodyLifetimes` and
`MemberWaits`. The mutable tables inside those services are outside
`Staged/`. Requests, wait rewriting, storage selection and the coordinator
have no additional mutable fields. Wait rewriting fills new blocks, and
the coordinator passes the same closings to declarations and requests.

## Concepts with two homes

All paths below are relative to `Staged/`. In Steps the file suffixes
refer to `BodyLowering` partials.

| Concept | Places examined | Disposition |
| --- | --- | --- |
| Sequence length | base `TypeOf`, Expressions `LowerOperation` | Fixed. Both ask `IsSequenceLength`. Conditional access still goes to its own handler. The door answers pack length separately. |
| Destination for a protected suffix | base `Scope`, Releases `HoldUntilExit` | Fixed. Only `StatementWriter` controls nesting. |
| Placement of pattern declarations | Statements `LowerStatement`, Deferred `Function` | Fixed. Both use `WithBindings`. |
| Closed type tests that allow pruning | Statements `LowerIf`, Patterns `LowerArms` and `All` | Fixed. `StepScope.Evaluate` isolates the decision window. |
| Method result after awaiting | base `Lower`, LocalFunctions `DeclareFunction` | Fixed. Both use `Delivered`. An async lambda still refuses a missing task result. |
| Release state transitions | Calls `LowerInvocation`, Exchange `SwapFlags`, Statements `LowerDeclaration`, Contexts `Install`, Releases `AfterEvaluation` and `Assign` | Fixed. Releases owns the transitions and both replacement paths use the same installation action. |
| Returned reference temporary | Places `Acquire` for accessors and invocations | Fixed. One case chooses the read and sets the passing mode. |
| Loop callbacks | Statements `LowerLoop`, Iteration `LowerEach` and `Enumerate`, Enums `LowerFlags` | Fixed. `FollowRound` binds the common callbacks once. |
| Projected element conversion | Packs `Deconstruct`, Iteration `BindElement` | Fixed. Both use `BindElement` with the corresponding flow write. |
| Construction captures | Calls `LowerNew`, Values `InitializeSlots`, Arrays `FilledArray` | Fixed. `ReadConstructionCaptures` follows the schedule and passes each saved value to the chosen destination. |
| Ref-local analysis | Facts/BodyContent `Scoped` and `Escapes` | Fixed. Both read `Scopes(body)`. |
| Direct operation inputs | Check/BodyPaths.Index `Operands`, Data/StepWalk `Operands` | Fixed. `DirectOperands` gives the ordered inputs. The checker retains its error for a missing row. |
| Primitive tree types | Tree/TreeBuilder.Enums, Tree/TreeBuilder and Tree/TreeBuilder.Attempts | Fixed. Use the existing Boolean and Int32 nodes throughout TreeBuilder. |
| Printed parameters with passing modes | Printing/SourcePrinter `Method` and local function case in `Statements` | Fixed. Both call `Parameters`. |
| Conversion of an expression and of an available operand | Expressions `Entering` and `Converted` | Listed. Both handle storage widening, delegate adaptation, intrinsic backing and conversion routes. Unifying the full chains needs a decision about where to materialize the last operation. Literal conversions and nullable origins also differ. |
| Recursive place traversal | Data/StepWalk `Parts`, Check/BodyPaths.Index `Mention`, Steps/BodyLowering.Closed `CheckClosed` | Listed. One enumerates parts, another records the presence proofs that extend liveness, and the third records referenced fields and types. Combining them needs a traversal with those distinct visits and refusal behavior. |
| Traversal of structured steps | Data/StepWalk `Statements` and `Blocks`, Check/BodyPaths.Index `Index`, Waits/WaitAnalysis `Step` | Listed. Flattening, indexing with guards and rewriting with function boundaries require different state at entry and exit. |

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
  hand-built request. No tests or assertions changed.

## Output comparison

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
files. In `Storage/TypeLayout.cs`, `ForwardersFor` and `ViewForwarders`
enumerate the signature dictionary. `TreeBuilder.FileOf` emits the
forwarders in that order. The first repeat of each revision reproduced
the other revision's original files exactly. Further runs produced the
same set of byte-identical output trees on both revisions.

| Sample and varying file | Join runs | Changed runs | Distinct orders on each |
| --- | ---: | ---: | ---: |
| StructuredContext, `StructuredContext.OpenKeyReader.g.cs` | 15 | 15 | 2 permutations of two forwarders |
| UnknownType, `UnknownType.MyList__1.g.cs` | 20 | 35 | 6 permutations of three forwarders |

No comparison sorted the generated text. Choosing a fixed order would
change the emitter's output policy and is outside this scope change.
