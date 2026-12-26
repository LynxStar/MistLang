# Contracts of the staged emitter

`--pipeline staged` selects one translation for the whole program. The default is
`standard`. Both use the same loader, parser, model, analysis and diagnostic gate.
The choice is made in `StandardPipeline.Emit`. The stage numbers below belong to
`Driver/StagedEmission.cs` and start **after** the driver's analysis stage.

A stage refuses a construct by throwing `UnsupportedConstructException`. The
driver turns the first refusal into one **MIST0736** that names the construct.
Sources stay in memory until every file has printed. There is no partial
emission and no retry through the standard emitter.

## The hand-offs

Stages 1–4 and the check live in `Source/Mist/Lowering`. Stages 5–9 live in
`Source/Mist/Backends/CSharpTranspiler/Staged`.

| Stage | Input | Output | Decision |
| --- | --- | --- | --- |
| 1. Analysis hand-off | Analyzed model and slot refinements | A `BodyRequest` per reached method | Packages existing answers, including the release duties. No new language judgment. |
| 2. Close declarations | Project assembly, entry selection, hand-off | `ClosedProgram` | Which types, fields and methods exist, which slot each call binds to, which members need bodies. Requests stage 3 once per closed body. |
| 3. Lower one body | `BodyRequest` | `LoweredBody` with `BodyReferences` | Read order, places, temporaries, conversions, control flow and lifetime steps. Returns the edges for stage 2. |
| Check | `BodyRequest` and its `LoweredBody` | The same body | None. Stops the compile on a body that breaks one of five rules. |
| 4. Find waits | `ClosedProgram` | `AnalyzedProgram` | Which members, functions and function types wait. Turns each call that waits into a `Suspend`. |
| 5. Choose storage | `AnalyzedProgram` | `Representation` | A C# type for each reached type, a layout for each declaration, a signature for each method. |
| 6. Check wait safety | `Representation` | `WaitSafeProgram` | For each `Suspend`, which operands are alive across it and whether each is kept or spelled again. Refuses what can do neither. |
| 7. Build the tree | `WaitSafeProgram` | `CsProgram` | Maps one step to one C# node and preserves order. |
| 8. Legalize and simplify | `CsProgram` | Rewritten `CsProgram` | Hosts constructor delegation, joins repeated guards, folds safe temporaries, simplifies loop tests, starts a local read in cleanup from a default. |
| 9. Name and print | Rewritten `CsProgram` | `Sources` | Chooses identifiers, imports and file names, then prints in tree order. |

## Stage 1. What one body receives

`AnalysisHandoff.Request` takes a method and a `TypeSubstitution`. The
read-only `BodyRequest` holds the method, its bound block, the substitution,
the lifetime plan, the clone derivation, the model's boolean, integer and unit
types, slot refinements, the owned receiver key, and the temporary-ownership
queries (fresh, lent, initializing, initializer receivers). Stage 2 adds the
closed type of `this` (`Receiver`) and the `MemberTable` of the type that
wrote the body (`Writer`).

**Release duties.** `BodyRequest.Duties` is built once, when the hand-off
builds the request, and copies of the request share it. It answers which
values the body must release and how: the receiver, each parameter, each
declared local (task locals included), the storage of a release member, held
operands, a discarded result, a replaced value, a loan, and where a hand-off
mark, a re-arm or a swap writes an ownership flag. Each answer is `None`,
`AtExit` or `Guarded` (only while the body still owns the value). Stage 3
and the check both read this one object and neither reads the plan itself.
Since MIST-4588 the duties also answer three questions about storage, listed
under "Contract changes in MIST-4588" below: which slots the release of a
type ends when the type declares none, which slots a constructor owes until
it returns, and whether the target of an assignment was already constructed.
One reading is still doubled: stage 3 asks the temporary-ownership queries
per statement root when it prepares loans, and the duties ask the same
queries over every root.

Analysis owns the objects the request references. The adapter scopes the
analysis graph cache to the model while it obtains the plan and answers each
query, and materializes results before leaving that scope. No emitter context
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
   property. An explicit field initializer is a separate static body keyed by
   its field. Both end in ordinary return steps.
4. Follow closed owners and types in steps, calls, getters and constructor
   delegation, an array's element and a union's constituents, until the queue
   empties.

**Member tables.** A table holds its closed base, fields, method keys,
abstract contracts and slot bindings. Instance fields and methods flow from
base to derived. Constructors and static members stay on their own type. An
inherited key keeps its declaration and takes the derived owner. An abstract
declares slots. A concrete type binds them from the conformance answers,
`with` mappings included, and a default supplies the body of a slot left
unfilled. A type that inherits a body keeps the writer's table for it, even
where its own binding for a slot differs.

Each reached Mist construction and generic method gets a concrete copy.
Nested declarations, Mist class inheritance, top-level statements and
ordinary supplied generic methods remain outside the emitted subset.

## Stage 3. The step vocabulary

A body carries parameters, an optional receiver, an ordered block and its
references. A local's identity is the object and its name is a hint. Local
kinds are receiver, parameter, declared, counter, temporary and ownership
flag. A temporary gets one value per path through its declaration.

| Layer | Kinds | Meaning |
| --- | --- | --- |
| Operand | `Constant`, `LocalValue`, `Place` | Already available. A constant is a value, source text, unit or absence. |
| Place | `LocalPlace`, `MemberPlace`, `StaticPlace`, `ElementPlace`, `PayloadPlace`, `ChosenPlace` | Storage. A payload place is the value inside an optional. A chosen place is one of several candidates, picked by an evaluated integer. |
| Operation | `Copy`, `Read`, `StorageDefault`, `UnaryOperation`, `BinaryOperation`, `Convert`, `Test`, `Clone`, `Call`, `GetProperty`, `Construct`, `AllocateArray`, `ArrayLength`, `MakeFunction`, `Start`, `Invoke`, `Attempt` | Computes from operands. No operation nests another. `Call` and `GetProperty` carry the final `MethodKey`. |
| Sequential step | `Declare`, `Store`, `Evaluate`, `DelegateConstruction` | Bind an operation, write a value, run for effects, call a sibling or base constructor. |
| Control | `LoweredBlock`, `Branch`, `Loop`, `Break`, `Continue`, `Return`, `Unreachable` | Structured control. A loop repeats until a step leaves it. |
| Lifetime and suspension | `OnExit`, `Release`, `Suspend` | Run cleanup on every way out, end ownership of a place with the steps that do it, wait for an operation with an optional result local. |
| Nested body | `LoweredFunction` | Parameters, a block, a result type, the captured locals and whether it waits. Not a step. |

What the lowering guarantees about these steps:

* **Order.** A sequence of inputs snapshots mutable locals as it reads
  them. Short-circuit logic branches before the right operand. See the
  MIST-4589 contract below.
* **Exits.** A block stops at its first `Return`, `Break`, `Continue` or
  `Unreachable`. Statements after it in the same source block are dropped by
  the lowering, not by a later stage.
* **Optionals and unions.** `Present`, `IsPresent`, `IsAbsent` and `Unwrap`
  for optionals, `Enter`, `Spread`, `Holds` and `Take` for wider unions. A
  pattern opens its subject only under its guard. The first wider union
  storage covers a primitive paired with a nonprimitive class.
* **Call targets.** Stage 3 reads stage 2's decision through
  `MemberTable.Resolve`. A call on the current receiver uses the writer's
  binding for the slot and the closed receiver for the copy. A call on an
  abstract receiver names the slot's declaring abstract.
* **Base chains.** A constructor builds its selected base once, then stores
  the instance fields in ancestor order before its own statements. A
  conversion to an ancestor is an `Upcast`.
* **Captures.** A capture names a local of the enclosing body by identity.
  The capture shares storage. Reads follow the same snapshot rule as other
  locals.
* **Waits.** `Suspend` appears where the source waits for a task it holds.
  A call to a member declared `async` is an ordinary `Call` that yields its
  task. `async` before other work is a `Start` of a nested body.
* **Releases.** `Release.Action` holds the steps that end the value: a
  presence test for an optional, a wait for a task, a call for a type with a
  release member. A yielded value that owes a release is ended by a nested
  `Release`. If a type can reach itself through what its release yields,
  stage 3 requests one extra member for it, `MemberBody.Routine`, and the
  action is one call of that member.
* **Holding.** A value that owes a release is held by an `OnExit` from the
  step that fills it. A local whose initializer lends a temporary that owes
  its own release is declared empty and held first, then filled inside, so
  the temporary's release cannot run between the fill and the hold.
* **Chosen places.** A `switch` whose arms all name places stores the index
  of the arm taken and evaluates each arm's parts into slots. The place can
  then be named any number of times without evaluating anything.

* **A release made from storage.** A type that owes a release and declares
  no release member gets one from analysis. Stage 3 requests the same extra
  member for it, `MemberBody.Routine`. Its body holds each slot the request
  lists, in declaration order, so the slots end last-declared first and a
  slot that fails to end does not stop the others. Ending a value of that
  type is one call of the member. A reference read from storage is bound to
  a temporary before it is ended.
* **Construction state.** For each assignment the request says whether the
  target was empty, constructed, or one or the other depending on the path.
  Empty is one `Store`. Constructed reads the old value and ends it inside
  an `OnExit` whose cleanup stores the new value. Where it depends on the
  path, the same steps sit under a `Branch` on the ownership flag of the
  place, and the flag is tested before the old value is read. The state is
  an ownership flag, a local of the body. Where no local can follow the
  place (a static field, an array element), stage 3 refuses by name.
* **Constructors.** A constructor holds each slot the request lists for it
  under a flag. The flag starts false, or true where an initializer or a
  sibling constructor has filled the slot. The store that fills the slot
  raises it. Before every `Return` and at the end of the body the flags are
  stored false: the hand-over. A constructor that fails therefore ends what
  it stored, and one that returns ends nothing. Parameters are held before
  the delegation and storage after it.

`StepWalk` enumerates the statements, blocks, operands and locals of one
body without entering nested functions. `Functions` lists those.

## MIST-4589 contract changes for evaluation order

**Stages 1 and 2.** A class with a supplied ambient base keeps that base.
The hand-off identifies the methods that fill its virtual slots. Calls
through a supplied declaration keep that declaration as their owner. Declared
casts and standalone, single-parameter indexer getters have ordinary method
keys. An indexer getter uses the indexer as its identity. A closed Standard
`Result` reaches both constituents and uses dedicated storage.

**Stage 3.** `Snapshot` names each mutable local value as a sequence of
operands consumes it, including the values used to identify a location.
It leaves a location a location. Constants, the receiver and already
named temporaries need no further copy. This removes the write clock and
the need to predict what can disturb a captured variable.

* A call reads the receiver and written inputs in order, then transfers
  the inputs to parameter slots in order. A `CallInput` carries a settled
  operand and any inserted copy that belongs to the transfer. A `Clone`
  reads the saved reference at transfer time. Release duties still govern
  hand-offs and cleanup. Only compiler-derived copies of flat owned classes
  with primitive instance fields and no release duty are admitted here.
* A switch subject carries an observation tree for repeated member paths.
  Each shared path has a value slot and a ready flag in the steps. The
  first demand fills the slot and sets the flag. Failed arms and guards
  leave both intact. Each tuple position has independent paths. An ordinary
  access outside the pattern reads the member independently.
* Fixed-length list tests check the count first. Each successful test
  enables the next positional read. A static method value becomes a
  function whose body calls the selected method.
* `Attempt` invokes a function with settled arguments and returns a
  success or exception. The function and every argument are value positions
  in the check. All must be defined and closed. The operation counts as
  potentially throwing because building the result can fail. `ResultTag`
  and `ResultValue` use the existing single-value `Convert` row. `Holds`
  tests the payload and `Take` extracts it under its guard.

**Stages 5, 7 and 9.** Flat copies use a typed memberwise copy method.
A synchronous caught call with a primitive result uses a tag and boxed
payload in a pair. The tree has a `CsCatch` in a function and a `CsIs`
test. The printer spells the supplied base, method overrides, catch and
type test. A caught function that waits is refused. Stage 8 keeps its
existing folding contract.

## The check

`CloseDeclarations.Build` obtains every body through `BodyCheck.Lower`, which
lowers and then checks. That one call covers methods, constructors, operators,
field initializers, getters and release-chain members. Each nested function is
checked as a body of its own, with its captures defined on entry. A finding is
a defect of the lowering, never of the program: `BodyCheckException` reaches
the host as internal error MIST0423 with the body and every finding. It is
never a MIST0736.

| Rule | Holds when |
| --- | --- |
| 1. Defined before use | On every path a local is declared and has a value before a step reads it. Making or starting a function reads its captures. A `Suspend` reads its work and defines its result. A `PayloadPlace` is named only on a path where a presence test of that optional, or of a copy read from it, was true. |
| 2. Settled operands | Every position holds what it may. A *value* position takes a constant or a local. A *place* position takes a place. A *holder* position takes a local, or a place only when the holder is a struct. An element's array and index, a wait's operands, a chosen place's choice and an invoked function value are value positions. An optional under a payload place and a chosen place's candidates are holders. |
| 3. Released exactly once | Every `Release` matches a duty through its origin and sits under the ownership flag exactly when the duty is `Guarded`. A value is released once on every way out of its scope: the end of the block, `Return`, `Break`, `Continue` and every step that can throw. A value a release action yields is ended inside that action. A value acquired before its flag is declared counts as owed. A slot a constructor fills is owed from the store that fills it and must not be released on any path that returns. |
| 4. No open type | No local, operand, operation, key owner, key argument, argument slot or function signature mentions a type parameter or a generic definition without arguments. A key is the one `MemberTable.Resolve` returns for it, through the writer's table when the receiver is `this`. |
| 5. Structured exits | No `Break` or `Continue` outside a loop, and no step after an exit in its block. A cleanup block and a release action cannot leave by `Return`, `Break` or `Continue`. A function starts its own loop depth. |

Contracts the rules rely on:

* **Scope.** A local's scope is the block that holds its `Declare`. A value
  owed there must be released by the time that block is left.
* **Which steps can throw.** All except: a `Declare` with no value, a
  `StorageDefault`, a `Copy`, a `Test` or a negation of a constant or a
  local, and a `Store` of a constant or a local into a local. A `Release`
  throws only where the steps of its action can, and its target counts as
  released before they run. A `Suspend` can throw.
* **Origins.** A `Release` carries the declaration, parameter, receiver key,
  member, assignment or expression the duty names. An ownership flag carries
  its owner. A store to a flag carries the expression a mark, a fill, a
  replacement or a swap names, and no other store to a flag is allowed. In
  a constructor two more are allowed for a slot it owes: the assignment
  that fills the slot, and the `Return` or the body that hands it over.
* **Yielded values.** A local declared inside a release action is ended
  there when its type owes a release, or when the request says storage ends
  that type.
* **Paths.** The walk follows the known value of each temporary boolean and
  ownership flag, so a guarded release and a guarded fill stay on one path.
  A branch on a declared local walks both arms.

An operand, operation or step with no row stops the check with an error, so a
new kind must be given its positions and its throw answer. `CHECK.md` lists
what the check cannot see. The largest gap is a hand-off whose flag store is
missing or sits after a step that can throw.

## Stage 4. What waits

A node is a `MethodKey`, a `LoweredFunction` or a function type. A member or
function waits if it contains a `Suspend`, is declared `async`, or needs a
node that waits. A body needs each member it calls, reads through a getter,
constructs with or delegates to. A call through a function value needs the
value's type, and a function type needs every function made as that type.
Making or starting a function does not make the maker wait. Release actions
are walked like any other steps, so cleanup carries waits to its owner.

When the set stops growing, a `Declare` or `Evaluate` of a `Call` to a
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
  slot binding supplies a pair of signatures for explicit forwarding.
* A signature records owner, name, result, staticness and parameter types,
  and is `Async` if its key waits. Inherited and default copies, operators,
  initializer bodies and release-chain members receive distinct names.
* A supplied signature that mentions a waiting function type is refused.
* `Representation.Holds` answers how a type is held: `ByValue`,
  `ByReference` or `OnStackOnly`. Stage 6 asks nothing else of C#.

## Stage 6. Wait safety

For each `Suspend`, stage 6 lists the operands alive across it. A local is
alive if it was declared before the wait and is used after it, counting
enclosing cleanup, the rest of an enclosing loop and captures of functions
made later.

| Answer | Applies to | Meaning |
| --- | --- | --- |
| `Kept` | A local held by value or by reference | The local itself outlives the wait. |
| `Respelled` | A member, element, payload or chosen place whose parts are all kept | The place is named again from its parts at each use. No reference to storage exists across the wait. |

It refuses, each with one MIST0736: a local held `OnStackOnly` that is alive
across a wait; a member that waits and uses its own receiver held by value;
an argument passed other than by value to a member that waits; a wait in a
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
  reference, whether or not its type was written as optional.
* **Stage 8** is the only place a temporary is folded. Only an initialized,
  single-use temporary immediately before its consumer can fold, never into a
  repeated test. Adjacent branches on the same single-assignment temporary
  can share a guard. A leading exit test can become the loop condition.
  Delegation moves to the initializer only when it is first. A delegation
  after other steps or inside a guarded region is refused by name, because
  stage 8 has no host for the steps that would run before it. A local declared
  without a value and read in a `finally` starts from the default of its
  type, because C# cannot see that the guard protects the read.
* **Stage 9** assigns distinct local names per method and prints `async`,
  `try` and `finally`, lambdas, `await` and conditionals over references in
  tree order. The tree needs no support files.

The driver writes the sources and project file, then hands file origins and
the startup type to `CSharpOutput.Compile`, the path both emitters share.

## Census mode

`MIST_STAGED_CENSUS=<path>` on `mist build --pipeline staged` measures the
composed program through stage 4 and writes a report instead of sources. It
keeps going past a refusal, records every body as lowered, refused, rejected
by the check or crashed, records declaration refusals, and discards the reach
of a body that did not lower. A normal staged build still stops at the first
refusal. `CENSUS.md` holds the measurement and the commands.

## Contract changes in MIST-4588

MIST-4588 added no step, operand or operation kind, so the check has no new
row. These contracts changed. `NOTES.md` gives the reason for each under
"Why the contracts changed" in the MIST-4588 section.

| Contract | Before | Now |
| --- | --- | --- |
| Stage 1, the request | Carried no answer about storage that a type does not release itself. | `Droppable` says whether storage ends a value of a type. `Synthesizes` says whether analysis makes a release member for a type that declares none. Both come from analysis and are scoped like the other queries. |
| Release duties, storage | `OfStorage` listed slots only for a declared release member. | Also lists the slots of `MemberBody.Routine` for a type whose release is made from its storage (`AtExit`), and the slots a constructor fills or finds filled (`Guarded`), for a type that owes a release. |
| Release duties, assignments | A replaced value was always read and ended under the owner's flag. | `ConstructionBefore` gives empty, constructed or path-dependent, and stage 3 and the check both read it. |
| Stage 3, order in a constructor | Delegation, then every hold. | Parameters and the receiver are held, then the delegation runs, then storage is held. |
| Check, rule 3 | A slot of the receiver was judged only in a release member. | A slot a constructor fills is owed from its store, must be released where a step fails, and must not be released where the constructor returns. |
| Check, flag stores | Only a mark, a fill, a replacement or a swap. | Also the assignment that fills a constructor's slot and the `Return` or body that hands the slots over. |
| Check, yielded values | A local declared in a release action counted when its type owes a release. | Also when the request says storage ends its type. |
| Stage 7, presence | Refused a presence test of a class that was not written as optional. | Compares the reference. |
| Stage 8, delegation | Refused a delegation that was not the first top-level step. | The same, and a delegation inside a guarded region is refused with the same name instead of reaching the printer. |

## MIST-4587 — Values known only at run time

These additions apply to the stages above.

### Stages 1 and 2

Stage 2 supplies the same `ValueClosings` to the requests of one program.
It interns a type for an unknown value of each domain. It holds no program
values. A dependent slot closed by a capture, a refinement argument or
`unknown` uses that domain in the closed key. A literal keeps its lifted
identity. Different calls with lengths read from different arrays can
therefore reach the same member.

* `MemberTable.Fields` includes one instance field per run-time slot of a
  concrete type. `ClosedField.Slot` identifies the corresponding declaration.
  Arrays and spans already carry their length.
* `ClosedSignature.Parameters` ends with the run-time method parameters in
  declaration order. Each has the type of its domain. Stage 3 uses the same
  `ValueClosings.Parameters` decision on the closed method for the body's
  parameter locals and on the selected key for calls.
* Refinement aliases need no emitted declarations. Underlying values use
  their base types. This applies after the analysis gate has judged the
  program and does not implement a test against a refinement.

### Stage 3 and the check

The bound capture identifies the expression that supplies an inferred
slot. Reserve its temporary, evaluate that argument once and declare the
temporary with an `ArrayLength` or field `Read` of the evaluated operand
before continuing to the next argument. A stated capture is evaluated
before the ordinary arguments. A forwarded slot reads the enclosing
parameter or field. Append the operands in signature order. No capture
lookup survives the call step.

A simple dependent default or construction evaluates the slot values,
binds the storage, then fills the fields with `Store` steps. A method
group on a reference receiver binds the receiver once and captures the
local in a `MakeFunction`. A unit call used as a value runs as an
`Evaluate` and supplies a unit constant. Tuple construction uses
`Construct`, array literals use allocation and element stores, and
`AllocateArray.OnStack` distinguishes stack allocation.

The vocabulary of step, operand and operation kinds is unchanged.
`LoweredLocal.Passing` distinguishes a reference binding from a value.
A reference-returning call can bind a reference local whose place is
then available to another call or return. Rule 2 checks a
`Return.ByReference` operand as a location. Ordinary returns still take
values. The existing argument rules check references as locations and
extra value arguments as values. Both allocation forms take a settled
size and can throw.

### Stages 5 to 9

The representation of a stored unit is `System.ValueTuple`. Plain tuples
of two through seven elements use constructed value tuples. A span is
stack-only. Stage 6 refuses a reference local alive across a wait and a
reference signature on a waiting member. Element and field places built
from held operands can still be spelled again. The tree carries reference
prefixes, reference returns, stack allocation and casts for small integer
arithmetic promoted by C#. A reference temporary keeps its binding.
Stage 8 remains the only stage that folds temporaries. None of these
stages selects a source for a dependent value.
