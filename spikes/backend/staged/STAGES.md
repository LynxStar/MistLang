# The staged C# emitter

After the analysis and diagnostic gate, `StandardPipeline.Emit` calls
`Driver/StagedEmission.cs`. The only pipeline, `standard`, runs the nine
stages below. All nine belong to
`Source/Mist/Backends/CSharpTranspiler/Staged/`. Their numbers are local to
this emitter. Compiler Stage 5 is language analysis in `ProgramAnalysis`.

C# cannot express every Mist operation directly. Lowering into steps, making
closed copies for generics, choosing storage and folding temporary variables
are C# emission choices. Which operation runs first, what it reads or writes,
what it releases, which body it calls and when it waits are language facts.

## Seven rules

1. Import nothing from `Mist.Backends.CSharpTranspiler.Emitter` or
   `Mist.Backends.CSharpTranspiler.Lowering`.
2. Declare no thread-static fields and keep no mutable static state.
3. Never decide by where an expression sits.
4. Only `Facts/` asks analysis a question, builds a body reading or chooses
   the type arguments for that reading. A stage may read the plain answers
   in `Mist.ProgramAnalysis.Content`. It never derives a language fact.
   Check this boundary with the search below. A provisional answer belongs
   under `Facts/Provisional/` and has a row in [FACTS.md](FACTS.md).
5. A stage consumes only inputs available from earlier stages.
6. Emit the whole program or stop. The first unsupported construct raises
   `UnsupportedConstructException`. The driver reports one **MIST0736** naming
   it. Stage 2 selects one growth refusal after checking independent paths.
   The staged entry check can also report MIST0657 for an escaping
   reference rebind identified by `RefLocalScopes` before building bodies.
   Storage refusals with a specific diagnostic stop at stage 5 and report
   that diagnostic once. No fallback. Keep sources in memory until every file has printed.
7. Keep temporaries explicit in the steps. Decide folding in one place,
   `Cleanup/TemporaryFolding.cs`.

Emit declared members in declaration order and generated closings in first-reach order.
Hash-table enumeration must never decide output, names or numbers.

## State in a stage

Pass scope in arguments. Keep mutable output, indexes and caches with their
owner, and route updates through that owner. If nearly every operation
writes to the same destination, one method may enter a nested destination,
run the supplied work and restore the outer destination in `finally`.
See the [state inventory](notes/state.md) for the lifetimes and writers.

## The facts interface

Stages read bound nodes, types and selected declarations directly.
`ProgramFacts.Read` receives the program graph and gives `BodyContent` and
`ReleaseDuties` the same reading for the requested closing. The door
keeps the graph, analysis services and mutable plans private. It also
translates between analysis answers and closed keys, lowered operands,
local variables and operations that exist only in the emitter.

The records and enums in `ProgramAnalysis/Content/` describe answers.
A helper that walks those records in order lives beside them. A helper
that builds steps from them lives in the emitter. For example,
`MemberRun.Follow` visits the input actions and `BodyLowering.Inputs`
chooses where to save each operand. Keep queries and builders out of the
data namespace.

From the repository root, the first search must print only
`using Mist.ProgramAnalysis.Content;`. It checks qualified references as
well as imports. The second must print nothing.

```sh
staged=Source/Mist/Backends/CSharpTranspiler/Staged
rg --no-filename -g '*.cs' -g '!**/Facts/**' 'ProgramAnalysis' "$staged" | sort -u
rg 'CSharpTranspiler\.(Emitter|Lowering)\b|\bThreadStatic(Attribute)?\b' "$staged"
```

`Facts/Provisional/StepEffects.cs` supplies captures and throw tests over
lowered steps. The constructor handover still comes from where lowering
clears its flags and where the check permits the clears. [FACTS.md](FACTS.md)
names the producer for each question.

## The hand-offs

`Data/` supplies the shared vocabulary for declarations, steps, findings and
census rows. `StagedProgram.Build` wires stages 1–3 and the check together.
Stage 2 dequeues a signature and supplies its closed context. The coordinator
requests one body, runs stage 3 and checks the result before the next queue
iteration sees the returned references. Stage 2 has no dependency on the
implementation of stage 3 or the check. The queue reaches a fixed point
before stage 4 starts.

| Stage and folder | Input | Output and responsibility |
| --- | --- | --- |
| 1 `Requests` | Model, member and closing | `BodyRequest` with typed facts and bound identity |
| 2 `Declarations` | Roots, member answers and checked body callback | `ClosedProgram` with one copy per reached closing |
| 3 `Steps` | One enriched `BodyRequest` | `LoweredBody` with explicit control, storage, lifetime and `BodyReferences` |
| `Check` | Request and lowered body | Accept it unchanged or report an internal error |
| 4 `Waits` | Closed program and wait answers | `AnalyzedProgram` with explicit suspensions |
| 5 `Storage` | Analyzed program | `Representation` with layouts, signatures and C# types, plus the C# tree vocabulary |
| 6 `Safety` | Representation | `WaitSafeProgram` with storage decisions across waits |
| 7 `Tree` | Wait-safe program | `CsProgram` in step order |
| 8 `Cleanup` | C# tree | Legalized and simplified tree |
| 9 `Printing` | Cleaned tree | Named and printed `Sources` |

## Stage 1. What one body receives

`AnalysisHandoff.Request` takes a method and a `TypeSubstitution`. The request
holds the method and its original bound block, substitution, model clone
derivation, boolean, integer and unit types, owned receiver key, flow
content and release duties. The coordinator attaches stage 2's receiver,
writer and program-local `ValueClosings`. The door supplies native overrides
for methods and properties, including slots on constructed CLR bases,
through `ProgramFacts.Overrides` and reads the slot refinements already
proved before the diagnostic gate. `StagedEmission` passes those
refinements to `ProgramFacts`.

**Step content.** `BodyRequest.Content` is the door to the [flow step
content](facts/CONTENT.md) for this substitution. `BodyContent.Of` returns
the original `StepContent`, including ordered inputs, writes and pattern
tests. The door supplies the observation groups for a switch. Readings
share the graph across closings. Each closing has its own answers for
bound slots and transport.

**Release duties.** `BodyRequest.Duties` is built once, when the door
prepares the request, and copies of the request share it. It answers which
values the body must release and how: the receiver, each parameter, each
declared local (task locals included), the storage of a release member, held
operands, a discarded result, a replaced value and loans. Entry, local
and storage releases use `None`, `AtExit` or `Guarded` (only while the
body still owns the value). The same object supplies ownership changes
for handoffs, re-arms and swaps so lowering can update its flags. It also
answers three questions about storage:

* **Which slots a release ends.** `ReleaseDuties.Storage` lists the slots of a declared
  release member, and the slots of `MemberBody.Routine` for a type whose
  release is made from its storage (`AtExit`).
* **Which slots a constructor owes until it returns.** For a type that owes
  a release, `ReleaseDuties.Storage` lists the slots the constructor fills or finds
  filled (`Guarded`).
* **Whether the target of an assignment was already constructed.**
  `ReplacementDuty` describes an old value to end and whether its
  construction depends on the path.

Stage 3 and the check share this object. `BodyLoans` classifies each
loan as lasting through scope or through evaluation, and indexes lent
occurrences for the whole body. `LifetimeExits` supplies ownership state
at scope exits and at exceptional edges. `ExitSchedule` pairs the holdings
with the failure answer for the lowered operation. Constructor chain arguments use
the call order but lack a packaged cleanup schedule for a failed later
argument.

The door passes the program's `FlowGraphs` explicitly to lifetime planning,
loan sources and wait analysis. `BodyContent` receives its compound expansions
and proven refinements. Declaration queries that require no inferred ownership
have their own graph in `ProgramFacts`. The coordinator also passes the
program's forwarded contracts into `ValueClosings`.

## Stage 2. The closed program

`ClosedProgram` holds an entry key, declarations, reached types and supplied
signatures. A `ClosedType` pairs a declaration with its concrete type, its
`MemberTable`, substituted fields and closed members. Each executable member
has a `ClosedSignature` and one body. Supplied calls, abstract slots and
automatic accessors have a signature only. Stage 7 generates the automatic
reads and writes against backing fields.

1. Start from the entry and the project's non-generic declarations, including
   uncalled methods, constructors and accessors. Generic definitions are reached
   only through concrete uses.
2. A `MethodKey` is the original declaration, the closed owner and the ordered
   method arguments, the closed contract for an abstract default and
   `Retained`, the ordered formal indices whose caller keeps the release.
   Calls with the same duties share a body.
   The queue, call edges, wait set and signature table compare closings
   structurally and declarations by identity. `ClosingComparison.Copy`
   compares and hashes type arguments through aliases and refinements.
   A signature keeps its other refinements for wait analysis.
3. Mark a key seen before requesting its body. A getter is keyed by its
   property or indexer and a setter by its accessor. A declared operator
   or conversion has a method key. A field or computed enum initializer
   gets a separate static body keyed by its field or enum member.
4. Follow closed owners and types in steps, calls, accessors and constructor
   delegation, each array or span element type and a union's constituents,
   until the queue empties. A closed Standard `Result` reaches both constituents.

`ClosingPath` cuts off expanding uses before discovery follows them.
Independent paths continue in queue order. If several grow, stage 2
reports the last growth refusal and stops before stage 4.

**Member tables.** A table holds its closed base, fields, method keys,
abstract contracts and slot bindings. A class keeps its closed base and
uses the declaring class for inherited members. A struct flattens instance
fields and copies inherited methods onto the derived owner. Constructors
and static members stay on their own type. Each closed abstract has its own
slots. A generic method slot reaches implementations on existing and future
conformers as each method closing enters the queue. The door binds concrete
slots from conformance answers, including `with` mappings. A default supplies
the body of a slot left unfilled. When `NativeDefaults.Answer` finds a CLR
default, the interface supplies the body. The call targets that closed
interface, including for a direct call on a concrete receiver.
A type that inherits a body keeps the
writer’s table for it, even where its own binding for a slot differs. A class with a supplied base keeps
that base, and a call through a supplied declaration keeps that declaration
as its owner. A qualified implementation keeps the contract
closing in its key. The signature preserves the selected passing modes for
forwarding, including expanded loans and closed packs.

**Values known only at run time.** The coordinator gives one `ValueClosings` to
every request of one program. It interns a type for an unknown value of each
domain and holds no program values. A dependent slot closed by a capture, a
refinement argument or `unknown` uses that domain in the closed key. A
literal normally keeps its lifted identity. Mist classes, owners with static
storage and contracts identified for forwarding share keys across dependent
non-pack arguments. The key uses the receiving parameter's domain even
when an incoming argument has a narrower domain. Eligible structs can also share a key.
A unique fitting fixed contract keeps its literal closing. Two union
alternatives can share storage. A callable retains its selected entry,
and slot tests check literal and refined values on the saved payload.

* `MemberTable.Fields` ends with one instance field per run-time slot of a
  concrete type, and `ClosedField.Slot` names the slot it stores. Arrays and
  spans already carry their length. A fixed slot inherited through a clone
  can supply a constant. An extension parameter without a declaring
  instance travels with the call.
* `ClosedSignature.Parameters` ends with the run-time method parameters in
  declaration order, each with the type of its domain. Stage 3 uses the same
  decision, `ProgramFacts.Parameters`, on the closed method for the body's
  parameter locals and on the selected key for calls.
* A refinement alias needs no emitted declaration. Its values use the base
  type. This applies after the analysis gate has judged the program and does
  not implement a test against a refinement.

A Mist type closes on demand, including a nested type or enum in a
generic owner. Construction through a type parameter uses the constructor
selected for the closed signature. A constraint call uses its implementation
and a constrained accessor uses the closed conformance. A generic class
view with `unknown` arguments is an interface. A compatible concrete
closing supplies field getters and forwards the reached slots. Stage 5
chooses which getters expose writable storage by reference. When an
open body constructs the view,
`ReachViewSlot` schedules its constructor, field initializers and reached
implementations, including slots encountered before construction.
`ClosedType.Bodyless` excludes those implementations from signature-only
emission. A concrete class implements the same interface as the widened
closings. Inheritance, reference slots and unsupported argument adaptations
on the view are refused.

When the queue reaches a non-generic class in a referenced Mist project,
it also visits the methods a separately compiled caller can invoke. Declared type attributes bring their classes into reach.

Supplied generic types and methods retain their CLR identities. Their
arguments, enclosing types and supplied bases enter the queue without
a Mist body. A reached Mist body on a primitive enters the ordinary queue
under its original owner. A companion holds the emitted method and takes
the instance explicitly when needed. Unsupported supplied contract members
stop with a named refusal. A supplied extension has separate projections
for query and enumerable calls. A Mist extension block has one carrier per program,
with separate block and method substitutions. A selected top-level unit
supplies the body and arguments for a synthetic entry. It returns
zero on a bare return or fallthrough.

## Stage 3. The step vocabulary

A body carries parameters, an optional receiver, an ordered block and its
references. A local's identity is the object and its name is a hint. Local
kinds are receiver, parameter, value parameter, declared, counter, temporary
and ownership flag. A value parameter carries a run-time value that stands
for a type argument. A temporary gets one value per path through its
declaration. `LoweredLocal.Passing` says whether a local is a value or a
reference to storage. The receiver of a class is a value. The receiver of
anything else is a reference to the storage the member was called on. A
parameter that borrows an owned struct, or a tuple or array that holds one,
is a reference to the lender's storage.

| Layer | Kinds | Meaning |
| --- | --- | --- |
| Operand | `Constant`, `LocalValue`, `Place` | Already available. A constant can also denote a type object or a local function. |
| Place | `LocalPlace`, `MemberPlace`, `StaticPlace`, `ElementPlace`, `PayloadPlace`, `ChosenPlace` | Storage. A payload place is the value inside an optional. A chosen place is one of several candidates, picked by an evaluated integer. |
| Operation | `Copy`, `Read`, `StorageDefault`, `UnaryOperation`, `BinaryOperation`, `Convert`, `Test`, `Clone`, `Call`, `GetProperty`, `Construct`, `AllocateArray`, `ArrayLength`, `RangeOffset`, `MakeFunction`, `Start`, `Invoke`, `Attempt` | Computes from operands. No operation nests another. `Call` and `GetProperty` carry the final `MethodKey`. `AllocateArray.OnStack` marks a stack allocation. |
| Sequential step | `Declare`, `Store`, `Evaluate`, `DelegateConstruction` | Bind an operation, write a value, run for effects, call a sibling or base constructor. |
| Control | `LoweredBlock`, `Branch`, `Loop`, `Break`, `Continue`, `Return`, `Unreachable` | Structured control. A loop repeats until a step leaves it. `Return.ByReference` returns a place. |
| Lifetime and suspension | `OnExit`, `Release`, `Suspend` | Run cleanup on every way out, end ownership of a place with the steps that do it, wait for an operation with an optional result local. |
| Nested body | `LoweredFunction` | Parameters, a block, a result type, the captured locals and whether it waits. Not a step. |

What the lowering guarantees about these steps:

* **Order.** A read is final when it happens. `Snapshot` settles an input at
  the moment an ordered input action reads it. `BodyContent.Settle` uses
  the stability of bound places from `FlowPlace`. `Facts/LoweredReads.cs`
  handles introduced locals and places using the operand, local kind and
  passing mode, as summarized below. An unknown operand kind raises an
  internal error. Guarded flow choices branch before the skipped work.

  | Read | Answer | Why |
  | --- | --- | --- |
  | `Constant` | Fixed | It names no storage. |
  | `LocalValue` of the receiver of a class | Fixed | The local holds the reference. Mist refuses an assignment to `this` in a class (MIST0210), and the check finds any step that stores to it. |
  | `LocalValue` of the receiver of a struct, or of any receiver that is not a class | Copied | The local is the caller's storage. A later input can call a member that changes it, or assign `this`. A constructor reads the fields as they stand at the copy. |
  | `LocalValue` of a parameter | Copied | A later input can assign it, pass it by reference or change it through a function value. A parameter that is a reference to storage changes with its lender as well. |
  | `LocalValue` of a value parameter | Fixed | It stands for a type argument. Mist has no assignment to it, and the check finds any step that stores to it. |
  | `LocalValue` of a declared local | Copied | As a parameter. A pattern-bound local and a captured local are declared locals. |
  | `LocalValue` of a counter | Copied | The loop stores to it on every round. |
  | `LocalValue` of an ownership flag | Copied | A move or a swap in a later input stores to it. |
  | `LocalValue` of a temporary held by value | Fixed | Only the steps that make it store to it, and they are complete before the operand exists. No source expression names it. |
  | `LocalValue` of a temporary that is a reference | Copied | It is another name for storage a later input can change. |
  | `LocalPlace`, `StaticPlace` | Place | It names storage, not a value. Nothing in it can be read too late. The value is read by the step that uses the place. |
  | `ChosenPlace` | Place | Its candidates are locals, and the choice is a value position the check requires to be settled. |
  | `MemberPlace` | Place, holder settled | A class holder is a reference and is settled by this table, so a later change of the holder cannot move the place. A struct holder is itself a place, settled the same way. `Storage` is kept. |
  | `PayloadPlace` | Place, optional settled | As a member's holder. |
  | `ElementPlace` | Place, array then index settled | Both are values, read in that order. |

  A place keeps its identity because the construct that asked for it writes
  to it or lends it. Where a construct wants the value in a place, it binds a
  `Read` of the settled place to a temporary, and that temporary is fixed.
  Both places of a swap are settled before either is read. Taking the
  receiver of a field can still supply its storage path. Explicit Result
  factories and implicit formation use the same wrap action. A pattern
  borrowing a temporary Result payload keeps the temporary in scope.
* **Calls.** A call reads the receiver, then each written input with its
  conversion, in source order. It then transfers the inputs to the parameter
  slots in order and calls. A `CallInput` keeps the settled operand and any
  compiler-inserted copy together, and the `Clone` runs at the transfer, on
  the reference saved at the read. A method call, a constructor call, a
  constructor chain, a declared operator, a declared conversion, a call
  through a function value and a caught call all read their inputs this way.
  An argument passed by reference is a place: its parts are snapshotted and
  it is handed on as a place. An argument lent to a parameter that is a
  reference to storage is a place too, when the argument names storage of
  the parameter's type. A lent value that names no storage is bound to a
  temporary first and the temporary is lent. An optional or union can carry
  ordered loans into its mutable alternatives. A match binds an alias to
  the active one. Inactive references are never opened.
  A spread evaluates once. Its projections supply the scheduled reads.
  An empty spread still runs for effects. The transfer skips omitted
  native defaults and collects a closed Mist pack as an array or tuple.
  Open slots and spreads into reference parameters are refused.
* **Copies at calls.** A flat owned class with a derived clone, primitive
  fields, no base and no release duty can use a memberwise copy. A selected
  clone body can also supply a copy, including a standalone clone expression.
  A reached derived clone has a body for nested transfers. Dispatch
  that cannot preserve the concrete copy is refused. Storage changes use
  the field correspondence and sharing decision from `CloneConversions`.
* **Conversions.** `Entering` and `Converted` run the same route. `ValueConversions`
  orders numeric and enum steps, clone and storage changes, delegate adaptation,
  tuple projection, optional mapping and union entry or spread. Projection
  uses a saved input. A lifted conversion runs inside the presence guard.
  Packed numeric routes use `PackNumber` and `UnpackNumber`. Decoding
  yields absence on an invalid component or excess high bits. Checked
  arithmetic on a clone wraps the success and preserves the error.
  A coalescing assignment converts the incoming value only under the
  absence guard and yields unit. Missing routes stop lowering.
* **Run-time values at calls.** The bound capture names the expression that
  supplies an inferred slot. Where that expression is an argument, stage 3
  reserves a temporary and fills it with an `ArrayLength` or a field `Read`
  of that input's settled operand, directly after the input is read and
  before the next input runs. A stated capture is evaluated before the
  ordinary arguments. A forwarded slot reads the enclosing parameter or
  field. The values are appended to the arguments in signature order. No
  capture lookup survives the call step.
* **Construction.** Default plans supply closed fields, nested defaults and
  literal entries. A storage constructor can install readonly fields without
  invoking the user's constructor. Ordered defaults can compute values and
  fill tuples and array elements. Replacement after take uses the same plan.
  A run-time closing evaluates captures and passes slot arguments to the
  selected or implicit constructor. Construction phases distinguish sibling
  delegation from installation and forward values to the selected base.
  Member assignments and collection `Add` calls share the saved instance.
* **Contexts.** A context clause reads the current binding on entry. A
  `with` evaluates its captures, acquires the value, saves the previous
  binding and installs the new one. An inner `OnExit` restores the previous
  value before the outer cleanup releases an owned installation. A borrowed
  installation only restores the binding.
* **Exits.** A block stops at its first `Return`, `Break`, `Continue` or
  `Unreachable`. Statements after it in the same source block are dropped by
  the lowering, not by a later stage.
* **Optionals and unions.** `Present`, `IsPresent`, `IsAbsent` and `Unwrap`
  for optionals, `Enter`, `Spread`, `Holds` and `Take` for wider unions. A
  pattern opens its subject only under its guard. A test can inspect the
  entry tag, the held type, presence, length or a captured slot interval.
  A refinement tests the opened value before binding it. An `unknown`
  view carries the held value, including absence. A moving match carries its release
  duty into the successful binding. Slot tests project along the path in
  the analysis answer and compare literals or proven intervals. A boxed
  tuple checks its shape and length before indexing. A whole inline tuple
  can be rebuilt from the same saved inputs as a positional match.
* **Results.** `Success` and `Failure` record the selected case independently
  of payload type. Propagation saves a single result, branches on its tag
  and either enters the bound failure return or extracts the success.
  Release selects only the active case or union alternative.
* **Observed members.** `BodyContent.SharedPaths` identifies the repeated
  paths at each level of the switch subject. Each shared path has a value slot and a ready flag in the
  steps. The first demand fills the slot and sets the flag. Failed arms and
  guards leave both intact. Each tuple position has independent paths. An
  access outside the pattern reads the member again.
* **Lists.** A bare rest demands nothing. A fixed-length list test checks the
  count first. Each success enables the next demanded positional read.
  A suffix reuses the observed count. Range offsets, an array slice or
  the selected slice call use the saved receiver and ordered inputs.
* **Regex literals.** A full match uses the binder's anchors. Stage 7 groups
  equal patterns in first-reach order.
* **Call targets.** Stage 3 supplies the writer from stage 2 to
  `ProgramFacts.Resolve`. A call on the current receiver uses the writer's
  binding for the slot and the closed receiver for the copy. A call on an
  abstract receiver names the slot's declaring abstract.
* **Base chains.** A class constructor delegates to its selected closed
  base or a sibling. A struct stores inherited fields in ancestor order.
  A conversion to an ancestor is an `Upcast`.
* **Accessors.** A write obtains the holder and index once. A compound
  write reads the old value before the incoming value and runs the selected
  operator before the store. A returned reference supplies a place. A setter
  uses a call. Initializer entries reuse the constructed holder in order.
* **Extensions.** An instance operation passes its receiver first. A method
  group holds it from formation. Static operations omit it. A supplied
  length-preserving `AsSpan()` uses a view conversion.
* **Enums.** Member reads use static places. Equality, lookup order, masks
  and flag iteration follow the [enum answers](FACTS.md#enum-answers).
  Flag iteration saves the original set before the first test.
* **Functions.** A capture names a local of the enclosing body by identity
  and shares its storage. Reads of a captured local follow the same snapshot
  rule as other locals. A method group captures its reference receiver
  once and passes arguments at the closed parameter types. A named local
  function has one identity across forward calls, its declaration and
  recursive calls. `LowerReference` gives both static and local function
  values a forwarder. Its inner call uses the declaration's convention
  and the forwarder uses the delegate's convention. Async lambdas
  use their task's result type. Async blocks capture at formation and run
  the body as nested work. A pack forwarder projects its fixed arguments
  and collects the remainder, including on a Mist extension.
* **Caught calls.** `Attempt` invokes a function value with settled
  arguments and yields a success or the exception. `ResultTag` and
  `ResultValue` are `Convert` kinds that read its tag and payload. `Holds`
  tests the payload and `Take` extracts it under its guard. Callable and
  arguments are saved before protection. A caught wait completes inside
  the protected call. An association keeps the exception on the key.
* **Waits.** `Suspend` appears where the source waits for a task it holds.
  A call to a member declared `async` is an ordinary `Call` that yields its
  task. `async` before other work is a `Start` of a nested body.
* **Units, tuples and arrays.** A unit call used as a value runs as an
  `Evaluate` and supplies a unit constant. A tuple literal snapshots each
  element as it reads it and is one `Construct`. An array literal is an
  allocation and one element `Store` per element, in order. A sized
  allocation evaluates its size once. A dependent stamp or a designated
  enum default fills each slot, using a writable span before a readonly
  view. An initializer function runs once per index in ascending order.
  Slices copy arrays and alias spans. Counted loops cover sequences and
  strings. Member iteration follows the selected enumerator operations
  and cleanup. A binding conversion consumes one saved current read.
* **References.** A reference-returning call binds a reference local, whose
  place is then available to another call or to a `Return.ByReference`.
  A rebind stores a new address only when the referent survives. Output
  arguments preserve their places.
* **Releases.** `Release.Action` holds the steps that end the value: a
  presence test for an optional, a wait for a task, a call for a type with a
  release member. A yielded value that owes a release is ended by a nested
  `Release`. If a type can reach itself through what its release yields,
  stage 3 requests one extra member for it, `MemberBody.Routine`, and the
  action is one call of that member.
* **A release made from storage.** A type that owes a release and declares
  no release member gets the same extra member. `BodyLifetimes.Storage`
  supplies the slots in release order. Lowering nests the holds so the
  slots end in that order and a failing release still runs the remaining
  ones. Ending a value of that type calls the member once. A reference
  read from storage is bound to a temporary before it is ended.
  Arrays and supplied lists use the same ordered element loop. A projected
  parameter handed on does not acquire another exit release on closing.
  List mutations use `ElementChange` for displaced values, removal,
  clear and failed insertion. Fresh callback inputs receive a hold.
  A repeated index can keep its loan to the end of the statement.
  Reading, watching or forwarding a task prevents a second implicit wait.
* **Holding.** A value that owes a release is held by an `OnExit` from the
  step that fills it. A local whose initializer lends a temporary that owes
  its own release is declared empty and held first, then filled inside, so
  the temporary's release cannot run between the fill and the hold.
* **Construction state.** For each assignment the request says whether the
  target was empty, constructed, or one or the other depending on the path.
  Empty is one `Store`. Constructed reads the old value and ends it inside
  an `OnExit` whose cleanup stores the new value. Where it depends on the
  path, the same steps sit under a `Branch` on the ownership flag of the
  place, and the flag is tested before the old value is read. The state is
  an ownership flag, a local of the body. Where no local can follow the
  place (a static field, an array element), stage 3 refuses by name.
* **Constructors.** Parameters and the receiver are held, then the
  delegation runs, then storage is held. A constructor holds each slot the
  request lists for it under a flag. The flag starts false, or true where an
  initializer or a sibling constructor has filled the slot. The store that
  fills the slot raises it. Before every `Return` and at the end of the body
  the flags are stored false: the hand-over. A constructor that fails
  therefore ends what it stored, and one that returns ends nothing. A chain
  that hands a parameter on beside a computed argument is refused by name.
* **Chosen places.** A `switch` whose arms all name places stores the index
  of the arm taken and evaluates each arm's parts into slots. The place can
  then be named any number of times without evaluating anything.

`StepWalk` enumerates the statements, blocks, operands and locals of one
body without entering nested functions. `Functions` lists those.

## The check

`StagedProgram.Build` obtains every body through `BodyCheck.Lower`, which
lowers and then checks. That one call covers methods, constructors, operators,
conversions, field and enum initializers, explicit property and indexer
accessors, extension members and release members made by stage 3. Each nested function is checked as a body of its
own, with its captures defined on entry. A finding is a defect of the
lowering, never of the program: `BodyCheckException` reaches the host as
internal error MIST0423 with the body and every finding. It is never a
MIST0736.

| Rule | Holds when |
| --- | --- |
| 1. Defined before use | On every path a local is declared and has a value before a step reads it. Making or starting a function reads its captures. A `Suspend` reads its work and defines its result. A `PayloadPlace` is named only on a path where a presence test of that optional, or of a copy read from it, was true. |
| 2. Settled operands | Every position holds what it may. A *value* position takes a constant or a local. A *place* position takes a place. A *holder* position takes a local, or a place only when the holder is a struct. An element's array and index, a wait's operands, a chosen place's choice, an invoked function value, the function and arguments of an `Attempt`, an allocation's size and a measured array are value positions. An optional under a payload place and a chosen place's candidates are holders. An argument passed by reference and the operand of a `Return.ByReference` are places. Every other return takes a value. No `Store` and no argument passed by reference or as an output names a local, other than a temporary, whose reads the table of stage 3 takes as fixed. |
| 3. Released exactly once | Every `Release` matches a duty through its origin and sits under the ownership flag exactly when the duty is `Guarded`. A value is released once on every way out of its scope: the end of the block, `Return`, `Break`, `Continue` and every step that can throw. A value a release action yields is ended inside that action. A value acquired before its flag is declared counts as owed. A slot a constructor fills is owed from the store that fills it, must be released where a step fails, and must not be released on any path that returns. |
| 4. No open type | No local, operand, operation, key owner, key argument, argument slot or function signature mentions a type parameter or a generic definition without arguments. A key is the one `ProgramFacts.Resolve` returns for it, through the writer's table when the receiver is `this`. |
| 5. Structured exits | No `Break` or `Continue` outside a loop, and no step after an exit in its block. A cleanup block and a release action cannot leave by `Return`, `Break` or `Continue`. A function starts its own loop depth. |

Contracts the rules rely on:

* **Scope.** A local's scope is the block that holds its `Declare`. A value
  owed there must be released by the time that block is left.
* **Which steps can throw.** All except: a `Declare` with no value, a
  `StorageDefault`, a `Copy`, a `Test` or a negation of a constant or a
  local, and a `Store` of a constant or a local into a local. A `Release`
  throws only where the steps of its action can, and its target counts as
  released before they run. A `Suspend` can throw. Both forms of
  `AllocateArray` can throw. An `Attempt` counts as throwing, because
  building its result can fail.
* **Origins.** A `Release` carries the declaration, parameter, receiver key,
  member, assignment or expression the duty names. An ownership flag carries
  its owner. A store to a flag carries the expression a mark, a fill, a
  replacement or a swap names. In a constructor two more are allowed for a
  slot it owes: the assignment that fills the slot, and the `Return` or the
  body that hands it over. No other store to a flag is allowed.
* **Yielded values.** A local declared inside a release action is ended
  there when its type owes a release, or when the request says storage ends
  that type.
* **Paths.** The walk follows the known value of each temporary boolean and
  ownership flag, so a guarded release and a guarded fill stay on one path.
  A branch on a declared local walks both arms.

An operand, operation or step with no row stops the check with an error, so a
new kind must be given its positions and its throw answer. `CHECK.md` lists
what the check cannot see. The largest gap is a hand-off whose flag store is
missing or sits after a step that can throw. Where the duties themselves are
wrong, the lowering and the check agree, and only a comparison of output
shows it.

## Stage 4. What waits

`ProgramFacts.Waits` asks `MemberWaits` for the fixed point over the
reached members and their bound bodies, including nested work and release
obligations. Every emitted function is a root, including local functions
with no callers. The door supplies the bound member, closing and writer's slot
bindings, then maps the waiting answers back to member keys and function
types. `CanWait` measures body effects. Indirect and caught calls follow
the sources found by `FunctionValueUses`, including assignments, arguments,
returns and contexts. An opaque source depends on the shared signature.
Starting work or forming a function leaves the wait with the nested body.
A declared `async` member still yields a task even if its body never waits.

Stage 4 rewrites a `Declare` or `Evaluate` as a `Suspend` when the door
says the operation waits at that site. Each `LoweredFunction` receives its
wait answer using the enclosing member and function origin. The rewritten
program carries these suspensions and both waiting sets into storage.

## Stage 5. Storage, layout and signatures

* An optional uses the reference itself, a nullable value, or a presence
  flag and writable payload for a nonprimitive Mist struct. Each choice
  uses `default` for absence. Wider unions use a value type with a tag and
  boxed payload. A Result uses a sealed class with an additional success
  flag. Stack-only payloads are refused. `unknown` uses object storage.
* A task has one `TaskStorage` per closed result type, giving the type, the
  wait and the start of work. A function type has one `FunctionStorage`. If
  the type waits, its values yield tasks. A synchronous CLR delegate keeps
  its nominal type, even when its Mist signature matches a structural function.
  For a built-in `Func` or `Action` shape, `FunctionStorage` reports MIST0028
  above 16 inputs.
* `ViewFieldLayout` gives a view field a ref getter when the field has
  compatible writable storage across the view's implementations. A
  field reached through that getter retains its location at every depth.
* A declaration has one `TypeLayout`. A struct has flat fields and a
  conversion to each ancestor. An abstract becomes an interface, and each
  slot binding supplies a pair of signatures for explicit forwarding. A
  class whose copies stage 3 admits gets a typed memberwise copy method.
* A signature records owner, name, result, staticness, parameter types
  and the external, asynchronous or blocking convention. Implicit waits in
  constructors, getters and struct members can complete synchronously. Inherited and
  default copies, operators, initializer bodies and release members get
  distinct names. Runtime slots use fields or parameters of their domain.
* Stored unit and the empty tuple use `System.ValueTuple`. Tuples through
  seven elements use constructed value tuples. `TupleStorage` nests the
  rest for wider tuples including static keys. A span is stack-only.
  Supplied signatures retain explicit generic arguments.
* An empty top-level class with no base, contracts, views or attributes
  can share a CLR generic definition when its arguments have named class
  or non-ref struct layouts. Each closed use keeps its type arguments.
  Reflection then sees the generic name and arguments. Other Mist generic
  classes use distinct generated names.
* Public instance auto-properties of classes keep property storage across
  projects. A public setter stays public. Otherwise an internal setter
  permits generated transfers. Extra accessors are internal. Class, struct, method and supported
  property attributes carry positional and named arguments, including
  type objects, enum flags and arrays.
* A callback bridge can complete waiting work synchronously. Storage rejects
  unsupported waiting results from supplied calls. `SameParameters` checks
  closed C# parameter shapes recursively. Distinct Mist methods whose
  emitted signatures collide receive distinct names.
* Supplied nested types retain the closed outer owner. An array cursor
  uses a stack-only read-only span enumerator. Projected collection
  parameters use the target list value slot. Actual CLR references retain
  their passing mode. `SuppliedTypes` selects an exchange bridge for
  nullable values, non-native enums and boxed comparison.
* Packed regions carry byte offsets, component paths and validity ranges.
  Reading and writing use the same bit segments. Equality and hashing
  observe the component values. `FlagLayout` reports MIST0733 above 65,535
  bytes for a packed enum whose values are stored in an array.
* `Representation.Holds` answers how a type is held: `ByValue`,
  `ByReference` or `OnStackOnly`. Stage 6 asks nothing else of C#. Spans and
  ref structs are stack-only. An unresolved newtype has no storage answer.
  Supported clone conversions copy the selected fields or wrap a primitive.
* Enums travel by value. Where all numbers are known and analysis permits
  native storage, stage 5 selects a C# enum. Other layouts use a value
  type with member positions and stored payloads or a packed flag layout
  with explicit size and byte offsets. Optionals keep absence distinct
  from a zero member.

## Stage 6. Wait safety

For each `Suspend`, stage 6 lists the operands alive across it. A local is
alive if it was declared before the wait and is used after it, counting
enclosing cleanup, the rest of an enclosing loop and captures of functions
made later.

| Answer | Applies to | Meaning |
| --- | --- | --- |
| `Kept` | A local held by value or by reference | The local itself outlives the wait. |
| `Respelled` | A member, element, payload or chosen place whose parts are all kept | The place is named again from its parts at each use. No reference to storage exists across the wait. |

Stage 6 refuses live stack-only and reference locals across a suspension,
a waiting member using its own by-value receiver or a reference signature,
a place lent across suspension, and asynchronous suspension in constructors
or field and enum initializers. Blocking bodies complete synchronously and have no
suspension boundary. Nested functions receive independent surveys.
Blocking can deadlock if completion requires the blocked thread.

## Stages 7–9. Tree, cleanup and printing

* **Tree.** Types are `CsNamed`, `CsConstructed`, `CsNested`, `CsArray` or `CsVoid`. A
  file holds a class, struct, ref struct, enum or interface with fields, methods, getters,
  explicit implementations and conversions. Statements and expressions are
  nodes. No node stores a line of C#.
* **Stage 7** maps one step to one node. `OnExit` becomes `CsTry`. `Release`
  becomes the block of its action. `Suspend` becomes the wait from
  `TaskStorage`. `MakeFunction` becomes a `CsLambda`. A `ChosenPlace` becomes
  nested `CsChoose` nodes. A struct conversion to an ancestor starts from the
  destination's default and assigns the listed fields, so no constructor
  runs again. A presence test of a value held by reference compares the
  reference, whether or not its type was written as optional. An `Attempt`
  becomes a function with a `CsCatch`, and a payload test a `CsIs`. The tree
  maps Standard’s universal `GetHashCode` to the CLR receiver and `Type.Of`
  to `GetType`. Text conversion, casing, regex and Standard sorting use
  invariant culture. A helper saves and restores the caller's culture in
  a `finally` for formatting and sorting that can reach nested values.
  The tree carries reference prefixes, reference
  returns, stack allocation and the casts C# needs after it promotes small integer arithmetic. Integer
  addition, subtraction and multiplication use `unchecked` for wrapping
  constant expressions. Wide stack sizes use a checked conversion to
  `int`. A reference temporary keeps its binding. Each local carries the
  storage classification from stage 5 so a copy of a struct can keep its own mutable receiver. A
  captured struct receiver uses a shared local copied back on exit, including
  failure. A closure that outlives the call retains that local. Expanded
  loans use the caller's storage, optional payload address or unboxed part.
  Calls, caught calls, callback adapters and delegate retyping use the
  function storage selected by stage 5. A synchronous invocation through
  a task-returning delegate completes the task. A marked suspension uses
  the wait path once. Intrinsic clone members use the backing receiver.
  Per-closing static initialization runs the checked constructor body
  against the store being initialized.
* **Stage 8** decides folding in `TemporaryFolding`. In one block an
  initialized single-use value temporary can become an eager input if its
  initializer can cross every intervening step and every earlier input of
  the consumer. Count uses inside functions and guarded regions too. Fixed
  inputs admit ordered work. Plain reads admit other reads. Calls, member
  and element reads, waits and other computations block movement past them.
  A plain local read can cross a simple store to a different by-value local.
  Reference bindings, stack-only storage and receivers needing a value
  copy retain their storage. Unknown cases retain the declaration.
  A copy of `this` moves like a plain read of a local: past other reads,
  never past a call, a store to a field of `this` or a wait.
  Two arms consisting only of stores to the same boolean, integer
  (`Int32`) or string temporary can supply a single conditional value.
  Only the chosen arm runs. Adjacent branches on the same single-assignment
  temporary can share a guard. A leading exit test can become the loop condition.
  An initial delegation moves to the initializer. Simple single-use
  reads can move into it. A self-contained prelude can run inside the first
  value argument. A guard spanning delegation, a required receiver or a
  temporary needed later can prevent this and cause a named refusal.
  A local declared without a value and read in a `finally` starts from the
  default of its type, because C# cannot see that the guard protects the
  read. The query bit survives wait rewriting. After folding, a quoted
  lambda must have a supported expression body or cleanup refuses it.
* **Stage 9** assigns distinct local names per method and prints `async`,
  `try`, `catch` and `finally`, lambdas, `await`, type tests, a supplied
  base, overrides, named local functions, reference rebindings and
  conditionals over references in tree order. Generated files enable
  nullable annotations so CLR consumers can read reference metadata.
  A lambda inherits visible names and reserves new names in its own scope.
  Stage 7 supplies additional trees for union and Result carriers, typed `AsyncLocal` context cells
  and lazy static storage keyed by a tuple of run-time arguments.

None of stages 5 to 9 selects the source of a run-time value or decides the
order of two reads.

`StagedEmission.Compile` hands file origins and the startup type to `CSharpOutput.Compile`.

## Census mode

`MIST_STAGED_CENSUS=<path>` on `mist build` measures the
composed program through stage 4 and writes a report instead of sources. It
keeps going past a refusal, records every body as lowered, refused, rejected
by the check or crashed, records declaration refusals, and discards the reach
of a body that did not lower. Unbounded specialization stops discovery
in either mode. There is no wait graph or census report for such a program.
[CENSUS.md](CENSUS.md) gives the commands. The [tail report](notes/tail.md) compares execution through stage 9.
