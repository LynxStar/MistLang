# The staged C# emitter

After the common analysis and diagnostic gate, `StandardPipeline.Emit` selects
one emitter for the program. The default is `standard`. With `--pipeline staged`,
`Driver/StagedEmission.cs` runs the nine stages below. All nine belong to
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
4. Ask the facts interface what the program does. A provisional answer belongs
   under `Facts/Provisional/` and has a row in [FACTS.md](FACTS.md).
5. A stage consumes only inputs available from earlier stages.
6. Emit the whole program or stop. The first unsupported construct raises
   `UnsupportedConstructException`. The driver reports one **MIST0736** naming
   it. No fallback. Keep sources in memory until every file has printed.
7. Keep temporaries explicit in the steps. Decide folding in one place,
   `Cleanup/TemporaryFolding.cs`.

## The facts interface

Stages read the bound nodes, types and selected declarations directly.
For a question another target would have to answer the same way to preserve
output, use `Facts/ProgramFacts.cs` and its per-body `BodyContent`. It supplies per-body `IReleaseDuties`,
temporary queries and whole-program `IWaitFacts` alongside the individual
questions. Only this folder can import `Mist.ProgramAnalysis`. The answers
use model identities and emitter data. No plan, flow graph, analysis enum or
analysis cache is part of a stage input.

Some questions pass through to analysis. Others still need a decision made
by the provisional code. Both kinds have the same interface for callers.
[FACTS.md](FACTS.md) names the producers and records the remaining cases
where the order or structure of building steps itself supplies the answer.
Those are limits of the current implementation of rule 4.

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
derivation, boolean, integer and unit types, owned receiver key, temporary
queries and release duties. The coordinator attaches stage 2's receiver,
writer and program-local `ValueClosings`. The door supplies native overrides
for the class table through `ProgramFacts.Overrides`.

**Step content.** `BodyRequest.Content` is the door to the [flow step
content](facts/CONTENT.md) for this substitution. `CallPlan.Follow` reads
its ordered input actions. The door also projects pattern tests and observation
groups. A reader shares the same graph with other closings. Each closing
has its own answers for bound slots and transport.

**Release duties.** `BodyRequest.Duties` is built once, when the door
prepares the request, and copies of the request share it. It answers which
values the body must release and how: the receiver, each parameter, each
declared local (task locals included), the storage of a release member, held
operands, a discarded result, a replaced value, a loan, and where a hand-off
mark, a re-arm or a swap writes an ownership flag. Each answer is `None`,
`AtExit` or `Guarded` (only while the body still owns the value). The duties
also answer three questions about storage:

* **Which slots a release ends.** `OfStorage` lists the slots of a declared
  release member, and the slots of `MemberBody.Routine` for a type whose
  release is made from its storage (`AtExit`).
* **Which slots a constructor owes until it returns.** For a type that owes
  a release, `OfStorage` lists the slots the constructor fills or finds
  filled (`Guarded`).
* **Whether the target of an assignment was already constructed.**
  `ConstructionBefore` gives empty, constructed or path-dependent.

Stage 3 and the check both read this one object and neither reads the plan
itself. One reading is still doubled: stage 3 asks the temporary-ownership
queries per statement root when it prepares loans, and the duties ask the
same queries over every root. The duties of a constructor chain clause (what
to end when a later argument fails) are not packaged.

The door scopes the analysis graph cache to the model when it obtains the
plan and when it queries temporary owners and storage. It materializes
temporary results before leaving that scope. No emitter context
is installed. The method identity and the original bound nodes keep lifetime
marks attached to the right owner.

## Stage 2. The closed program

`ClosedProgram` holds an entry key, declarations, reached types and supplied
signatures. A `ClosedType` pairs a declaration with its concrete type, its
`MemberTable`, substituted fields and closed members. Each executable member
has a `ClosedSignature` and one body. Supplied calls, abstract slots and
automatic getters have a signature only.

1. Start from the entry and the project's non-generic declarations, including
   uncalled methods, constructors and getters. Generic definitions are reached
   only through concrete uses.
2. A `MethodKey` is the original declaration, the closed owner and the ordered
   method arguments, compared with the model's structural closing comparer.
   The queue, call edges, wait set and signature table all use this key.
3. Mark a key seen before requesting its body. A getter is keyed by its
   property and a standalone, single-parameter indexer getter by its indexer.
   A declared cast has an ordinary method key. An explicit field initializer
   is a separate static body keyed by its field. All end in ordinary return
   steps.
4. Follow closed owners and types in steps, calls, getters and constructor
   delegation, an array's element and a union's constituents, until the queue
   empties. A closed Standard `Result` reaches both constituents.

**Member tables.** A table holds its closed base, fields, method keys,
abstract contracts and slot bindings. Instance fields and methods flow from
base to derived. Constructors and static members stay on their own type. An
inherited key keeps its declaration and takes the derived owner. An abstract
declares slots. The door binds concrete slots from conformance answers,
`with` mappings included, and a default supplies the body of a slot left
unfilled. A type that inherits a body keeps the writer's table for it, even
where its own binding for a slot differs. A class with a supplied base keeps
that base, and a call through a supplied declaration keeps that declaration
as its owner. A slot of an abstract whose parameter is passed by reference,
or lent as its lender's storage, is refused by name: a slot has a signature
and no body, and a signature does not say how a parameter is passed.

**Values known only at run time.** The coordinator gives one `ValueClosings` to
every request of one program. It interns a type for an unknown value of each
domain and holds no program values. A dependent slot closed by a capture, a
refinement argument or `unknown` uses that domain in the closed key. A
literal keeps its lifted identity. Two calls whose lengths are read from
different arrays therefore reach the same member.

* `MemberTable.Fields` ends with one instance field per run-time slot of a
  concrete type, and `ClosedField.Slot` names the slot it stores. Arrays and
  spans already carry their length.
* `ClosedSignature.Parameters` ends with the run-time method parameters in
  declaration order, each with the type of its domain. Stage 3 uses the same
  decision, `ProgramFacts.Parameters`, on the closed method for the body's
  parameter locals and on the selected key for calls.
* A refinement alias needs no emitted declaration. Its values use the base
  type. This applies after the analysis gate has judged the program and does
  not implement a test against a refinement.

Each reached Mist construction and generic method gets a concrete copy. Owned
classes and structs are ordinary declarations. Nested declarations, Mist
class inheritance, top-level statements and ordinary supplied generic methods
remain outside the emitted subset.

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
| Operand | `Constant`, `LocalValue`, `Place` | Already available. A constant is a value, source text, unit or absence. |
| Place | `LocalPlace`, `MemberPlace`, `StaticPlace`, `ElementPlace`, `PayloadPlace`, `ChosenPlace` | Storage. A payload place is the value inside an optional. A chosen place is one of several candidates, picked by an evaluated integer. |
| Operation | `Copy`, `Read`, `StorageDefault`, `UnaryOperation`, `BinaryOperation`, `Convert`, `Test`, `Clone`, `Call`, `GetProperty`, `Construct`, `AllocateArray`, `ArrayLength`, `MakeFunction`, `Start`, `Invoke`, `Attempt` | Computes from operands. No operation nests another. `Call` and `GetProperty` carry the final `MethodKey`. `AllocateArray.OnStack` marks a stack allocation. |
| Sequential step | `Declare`, `Store`, `Evaluate`, `DelegateConstruction` | Bind an operation, write a value, run for effects, call a sibling or base constructor. |
| Control | `LoweredBlock`, `Branch`, `Loop`, `Break`, `Continue`, `Return`, `Unreachable` | Structured control. A loop repeats until a step leaves it. `Return.ByReference` returns a place. |
| Lifetime and suspension | `OnExit`, `Release`, `Suspend` | Run cleanup on every way out, end ownership of a place with the steps that do it, wait for an operation with an optional result local. |
| Nested body | `LoweredFunction` | Parameters, a block, a result type, the captured locals and whether it waits. Not a step. |

What the lowering guarantees about these steps:

* **Order.** A read is final when it happens. `Snapshot` settles an input at
  the moment a sequence of operands reads it. `ProgramFacts.Settle` uses one
  answer per kind, in the table below. The answer in `Facts/Provisional/Reads.cs` comes from the kind of the
  operand, the kind of the local and the local's `Passing`, and from nothing
  else. No input looks at what follows it, at the construct that reads it or
  at a record of writes. A kind that is not in the table stops the lowering
  with an internal error instead of being read as fixed. Short-circuit logic
  branches before the right operand.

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
  Both places of a swap are settled before either is read.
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
  temporary first and the temporary is lent. An optional or a union of an
  owned struct lent this way is refused by name, and so is a method group or
  a function reference to a method with such a parameter.
* **Copies at calls.** A compiler-inserted copy is admitted for one shape:
  an owned class with no base, a derived clone, only primitive instance
  fields and no release duty. Every other copy into an owned parameter is
  refused by name. A copy outside a call is refused as an expression.
* **Run-time values at calls.** The bound capture names the expression that
  supplies an inferred slot. Where that expression is an argument, stage 3
  reserves a temporary and fills it with an `ArrayLength` or a field `Read`
  of that input's settled operand, directly after the input is read and
  before the next input runs. A stated capture is evaluated before the
  ordinary arguments. A forwarded slot reads the enclosing parameter or
  field. The values are appended to the arguments in signature order. No
  capture lookup survives the call step.
* **Dependent construction.** A simple dependent default or construction
  evaluates the slot values, binds the storage, then fills the run-time
  fields with `Store` steps. A constructor that consumes a run-time slot is
  refused.
* **Exits.** A block stops at its first `Return`, `Break`, `Continue` or
  `Unreachable`. Statements after it in the same source block are dropped by
  the lowering, not by a later stage.
* **Optionals and unions.** `Present`, `IsPresent`, `IsAbsent` and `Unwrap`
  for optionals, `Enter`, `Spread`, `Holds` and `Take` for wider unions. A
  pattern opens its subject only under its guard. The one wider union with
  storage is a primitive paired with a nonprimitive class.
* **Observed members.** `BodyContent.SharedPaths` identifies the repeated
  paths at each level of the switch subject. Each shared path has a value slot and a ready flag in the
  steps. The first demand fills the slot and sets the flag. Failed arms and
  guards leave both intact. Each tuple position has independent paths. An
  access outside the pattern reads the member again.
* **Lists.** A bare rest demands nothing. A fixed-length list test checks the
  count first. Each success enables the next demanded positional read.
* **Call targets.** Stage 3 supplies the writer from stage 2 to
  `ProgramFacts.Resolve`. A call on the current receiver uses the writer's
  binding for the slot and the closed receiver for the copy. A call on an
  abstract receiver names the slot's declaring abstract.
* **Base chains.** A constructor builds its selected base once, then stores
  the instance fields in ancestor order before its own statements. A
  conversion to an ancestor is an `Upcast`.
* **Functions.** A capture names a local of the enclosing body by identity
  and shares its storage. Reads of a captured local follow the same snapshot
  rule as other locals. A static method used as a value becomes a function
  whose body calls it. A method group on a reference receiver binds the
  receiver once and becomes a function that captures that temporary and
  passes its arguments at the closed parameter types.
* **Caught calls.** `Attempt` invokes a function value with settled
  arguments and yields a success or the exception. `ResultTag` and
  `ResultValue` are `Convert` kinds that read its tag and payload. `Holds`
  tests the payload and `Take` extracts it under its guard. A caught call
  that waits is refused.
* **Waits.** `Suspend` appears where the source waits for a task it holds.
  A call to a member declared `async` is an ordinary `Call` that yields its
  task. `async` before other work is a `Start` of a nested body.
* **Units, tuples and arrays.** A unit call used as a value runs as an
  `Evaluate` and supplies a unit constant. A tuple literal snapshots each
  element as it reads it and is one `Construct`. An array literal is an
  allocation and one element `Store` per element, in order.
* **References.** A reference-returning call binds a reference local, whose
  place is then available to another call or to a `Return.ByReference`.
* **Releases.** `Release.Action` holds the steps that end the value: a
  presence test for an optional, a wait for a task, a call for a type with a
  release member. A yielded value that owes a release is ended by a nested
  `Release`. If a type can reach itself through what its release yields,
  stage 3 requests one extra member for it, `MemberBody.Routine`, and the
  action is one call of that member.
* **A release made from storage.** A type that owes a release and declares
  no release member gets the same extra member. Its body holds each slot the
  request lists, in declaration order, so the slots end last-declared first
  and a slot that fails to end does not stop the others. Ending a value of
  that type is one call of the member. A reference read from storage is
  bound to a temporary before it is ended.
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
conversions, field initializers, getters, indexer getters and release
members made by stage 3. Each nested function is checked as a body of its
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

`ProgramFacts.Waits` supplies the fixed point from `Facts/Provisional/WaitGraph.cs`.
A node is a `MethodKey`, a `LoweredFunction` or a function type. A member or
function waits if it contains a `Suspend`, is declared `async`, or needs a
node that waits. A body needs each synchronous member it calls, reads through a getter,
constructs with or delegates to. A call through a function value needs the
value's type, and a function type needs every function made as that type.
Making or starting a function does not make the maker wait. Release actions
are walked like any other steps, so cleanup carries waits to its owner.

Stage 4 rewrites the program using that answer. A `Declare` or `Evaluate` of a `Call` to a
waiting member not declared `async`, or of an `Invoke` through a waiting
function type, becomes a `Suspend` of that operation. Each `LoweredFunction`
gets its `Waits` answer. From here on every wait is a `Suspend` step.

## Stage 5. Storage, layout and signatures

* An optional has one `OptionalStorage` per closed type: `Nullable<T>` for a
  struct, the reference itself for a class. Both use `default` for absence.
* A task has one `TaskStorage` per closed result type, giving the type, the
  wait and the start of work. A function type has one `FunctionStorage`. If
  the type waits, every value of it yields a task.
* A declaration has one `TypeLayout`. A struct has flat fields and a
  conversion to each ancestor. An abstract becomes an interface, and each
  slot binding supplies a pair of signatures for explicit forwarding. A
  class whose copies stage 3 admits gets a typed memberwise copy method.
* A signature records owner, name, result, staticness and parameter types,
  and is `Async` if its key waits. Inherited and default copies, operators,
  initializer bodies and release members receive distinct names. A run-time
  value is an ordinary field or parameter of its domain's type.
* A stored unit is `System.ValueTuple`. A plain tuple of two to seven
  elements is a constructed value tuple. A span is stack-only. The result of
  a synchronous caught call with a primitive success is a pair of a tag and
  a boxed payload.
* A supplied signature that mentions a waiting function type is refused.
* `Representation.Holds` answers how a type is held: `ByValue`,
  `ByReference` or `OnStackOnly`. Stage 6 asks nothing else of C#. A newtype
  and an enum have no answer and are refused by name. Stage 3 refuses both
  earlier, so the refusal is a guard: without it either would be answered as
  held by reference, and stage 8 would fold away the copy of a receiver that
  is a struct underneath.

## Stage 6. Wait safety

For each `Suspend`, stage 6 lists the operands alive across it. A local is
alive if it was declared before the wait and is used after it, counting
enclosing cleanup, the rest of an enclosing loop and captures of functions
made later.

| Answer | Applies to | Meaning |
| --- | --- | --- |
| `Kept` | A local held by value or by reference | The local itself outlives the wait. |
| `Respelled` | A member, element, payload or chosen place whose parts are all kept | The place is named again from its parts at each use. No reference to storage exists across the wait. |

It refuses, each with one MIST0736: a local held `OnStackOnly` or a
reference local that is alive across a wait; a member that waits and uses
its own receiver held by value; a member that waits and has a reference
parameter or result; a place lent to a member that waits; a wait in a
constructor, a getter or a field initializer.

## Stages 7–9. Tree, cleanup and printing

* **Tree.** Types are `CsNamed`, `CsConstructed`, `CsArray` or `CsVoid`. A
  file holds a class, struct or interface with fields, methods, getters,
  explicit implementations and conversions. Statements and expressions are
  nodes. No node stores a line of C#.
* **Stage 7** maps one step to one node. `OnExit` becomes `CsTry`. `Release`
  becomes the block of its action. `Suspend` becomes the wait from
  `TaskStorage`. `MakeFunction` becomes a `CsLambda`. A `ChosenPlace` becomes
  nested `CsChoose` nodes. A conversion to an ancestor starts from the
  destination's default and assigns the listed fields, so no constructor
  runs again. A presence test of a value held by reference compares the
  reference, whether or not its type was written as optional. An `Attempt`
  becomes a function with a `CsCatch`, and a payload test a `CsIs`. The tree
  carries reference prefixes, reference returns, stack allocation and the
  casts C# needs after it promotes small integer arithmetic. A reference
  temporary keeps its binding. Each local carries the storage classification
  from stage 5 so a copy of a struct can keep its own mutable receiver. A
  member of a struct whose function value captures the receiver is refused
  by name: the receiver is the caller's storage, and C# has no function
  value that holds it.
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
  A delegation moves to the initializer when it is the first step, or when
  every step before it is a single-use temporary that reads a parameter or a
  literal and is named in the delegation: nothing runs between those reads
  and the delegation, so they are named in it. Any other delegation after
  other steps, and any delegation inside a guarded region, is refused by
  name, because stage 8 has no host for the steps that would run before it.
  A local declared without a value and read in a `finally` starts from the
  default of its type, because C# cannot see that the guard protects the
  read.
* **Stage 9** assigns distinct local names per method and prints `async`,
  `try`, `catch` and `finally`, lambdas, `await`, type tests, a supplied
  base, overrides and conditionals over references in tree order. The tree
  needs no support files.

None of stages 5 to 9 selects the source of a run-time value or decides the
order of two reads.

The driver writes the sources and project file, then hands file origins and
the startup type to `CSharpOutput.Compile`, the path both emitters share.

## Census mode

`MIST_STAGED_CENSUS=<path>` on `mist build --pipeline staged` measures the
composed program through stage 4 and writes a report instead of sources. It
keeps going past a refusal, records every body as lowered, refused, rejected
by the check or crashed, records declaration refusals, and discards the reach
of a body that did not lower. A normal staged build still stops at the first
refusal. `CENSUS.md` holds the measurement and the commands.
