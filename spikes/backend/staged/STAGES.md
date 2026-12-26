# Contracts of the staged emitter

`--pipeline staged` selects one translation for the whole program. The default is
`standard`. Both use the same loader, parser, model, analysis and diagnostic gate.
The choice is made in `StandardPipeline.Emit`. The stage numbers below belong to
`Driver/StagedEmission.cs` and start **after** the driver's analysis stage.

A stage can refuse a construct by throwing `UnsupportedConstructException`.
The driver translates the first refusal to **MIST0736**, including the construct's
name. Sources stay in memory until every file has printed successfully. There
is no partial emission or retry through the standard emitter.

## The nine hand-offs

Stages 1–4 live in `Source/Mist/Lowering`. Stages 5–9 live in
`Source/Mist/Backends/CSharpTranspiler/Staged`.

| Stage | Input | Output | Decision |
| --- | --- | --- | --- |
| 1. Analysis hand-off | Analyzed model and slot refinements | `AnalysisHandoff`, yielding a `BodyRequest` per reached method | Packages existing answers. No new language judgment. |
| 2. Close declarations | Project assembly, entry selection, hand-off | `ClosedProgram` | Which types, fields and methods exist, which need bodies and which are supplied. Requests stage 3 once per closed body. |
| 3. Lower one body | `BodyRequest` | `LoweredBody` with `BodyReferences` | Read order, places, temporaries, conversions, control flow and lifetime steps. Checks for open types and returns the edges for stage 2. |
| 4. Find waits | `ClosedProgram` | `AnalyzedProgram` | Marks direct suspensions and propagates to closed callers, functions and function types until the set stops growing. Then turns each call that waits into a `Suspend`. |
| 5. Choose storage | `AnalyzedProgram` | `Representation` | Chooses a C# type for each reached type and a signature for each method. All supported locals use the representation of their type. |
| 6. Check wait safety | `Representation` | `WaitSafeProgram` | For each `Suspend`, which operands are alive across it and whether each is kept or spelled again. Refuses what can do neither. |
| 7. Build the tree | `WaitSafeProgram` | `CsProgram` | Maps steps to C# nodes and preserves their order. |
| 8. Legalize and simplify | `CsProgram` | Rewritten `CsProgram` | Hosts constructor delegation, checks expression statements, joins repeated guards, folds safe temporaries and simplifies loop tests. |
| 9. Name and print | Rewritten `CsProgram` | `Sources` | Chooses identifiers, imports and file names, then prints in tree order. Current nodes require no support files. |

## What one body receives

`AnalysisHandoff.Request` takes a method and a `TypeSubstitution`. Its read-only
record contains the method, bound block, substitution, lifetime plan, clone
derivation, the model's boolean and integer types, slot refinements and the
owned receiver key if present. Temporary ownership queries cover fresh and lent
values, initialization and initializer receivers. The optional drop-capability
query is unset for this subset.

Analysis owns the objects referenced by the record. Lowering reads them. The
adapter scopes the existing analysis graph cache to the model while obtaining
the plan and while answering each temporary query. Results are materialized
before leaving that scope. No emitter context is installed. The method identity
and the original bound nodes keep lifetime marks attached to the right owner.

## The closed program and its work queue

`ClosedProgram` holds an entry key, declarations, reached types and supplied
signatures. Each `ClosedType` pairs a declaration with its concrete type,
substituted fields and closed members. Each executable member has a `ClosedSignature`
and one body. Supplied calls, abstract slots and automatic getters need
signatures. The additions for inherited bodies are detailed below.

1. Start from the entry and the project's non-generic declarations, including
   uncalled non-generic methods, constructors and getters. The queue reaches generic
   definitions only through concrete uses. An unused synthesized clone
   conformance stays outside the roots.
2. Use the model's structural closing comparer for types, including enclosing
   constructions. A `MethodKey` adds the original declaration and ordered
   method arguments. The queue, call edges, wait set and signature table all
   use this key. Rebuilding an equivalent construction yields the same key.
3. Mark each key seen before requesting a body. Apply the owner substitution
   to fields and extend it with method arguments for parameters, result and
   the body request. A getter uses its property as identity. An explicit
   field initializer has a separate static body keyed by its field. Both
   use ordinary return steps, preserving the original expressions.
4. Follow closed owners and types in steps, calls, getters and constructor
   delegation. Reach an array's element and a union's constituents. Stop
   when the queue empties. The frontend still analyzes all of Standard.

Each reached Mist construction and generic method gets a concrete copy.
Nested declarations, class inheritance, top-level statements and supplied
generic methods remain outside the emitted subset.

## The step vocabulary

A body carries parameters, an optional receiver, an ordered block and its
references. A local's identity is the object. Its name is a hint. Local kinds
are receiver, parameter, declared local, counter, temporary and ownership flag.
A counter can change each iteration. A temporary gets one value per path
through its declaration.

| Layer | Kinds | Meaning |
| --- | --- | --- |
| Operand | `Constant`, `LocalValue`, `Place` | Already available. Constants carry a value, source text, unit or absence. |
| Place | `LocalPlace`, `MemberPlace`, `StaticPlace`, `ElementPlace`, `PayloadPlace` | Storage. An element carries both evaluated array and index. A struct field can retain a place as its holder. |
| Operation | `Copy`, `Read`, `StorageDefault`, `UnaryOperation`, `BinaryOperation`, `Convert`, `Test`, `Clone`, `Call`, `GetProperty`, `Construct`, `AllocateArray`, `ArrayLength` | Computes from operands. Calls carry the resolved method, receiver or holder, type arguments, argument slots and passing modes. No nested operations. |
| Sequential step | `Declare`, `Store`, `Evaluate`, `DelegateConstruction` | Bind an operation, write a value, run for effects or call a sibling constructor. |
| Control | `LoweredBlock`, `Branch`, `Loop`, `Break`, `Continue`, `Return`, `Unreachable` | Structured control. A loop repeats until a step leaves it. |
| Lifetime and suspension | `OnExit`, `Release`, `Suspend` | Run cleanup on every exit, end ownership of a place, or wait for work with an optional result local. |

For example, lowering an indexed store first evaluates its array and index.
If evaluating the incoming value overwrites either local, `Settle` inserts
the corresponding snapshot at the earlier evaluation point. Both can need
snapshots. The resulting `Store` has no expression left to run. Likewise,
short-circuit logic branches before the right operand. Array iteration
captures the array once, reads its length, tests a counter, reads the element,
runs the body and increments. A break leaves before the increment.

An optional uses `ConstantKind.Absent`, `Present`, `IsPresent`, `IsAbsent`
and `Unwrap`. A pattern opens its subject only under the guard. Coalescing
captures the left operand once and assigns a result temporary on both paths.
Only the absent arm evaluates the fallback. Interpolation follows the same
structure and writes `Void` on absence. Wider unions have steps for `Enter`,
`Spread`, `Holds` and `Take`. The C# subset excludes storage for wider unions
and writable optional payloads through `PayloadPlace`.

The vocabulary includes prototype steps beyond the supported program.
In particular, general patterns are unfinished. Functions, suspension and
cleanup reach C# as described under the next heading.
The final walk checks closed types and gathers dependencies. It does not yet
prove definite assignment or exactly-once release on every path.

## Functions, waits and cleanup (MIST-4583)

This section holds every contract added for function values, waits and
releases. The table rows for stages 4 and 6 above were updated with it.

### Steps added in stage 3

| Layer | Kinds | Meaning |
| --- | --- | --- |
| Nested body | `LoweredFunction` | Parameters, a block, a result type, the captured locals and whether it waits. It is not a step. |
| Place | `ChosenPlace` | One of several candidate places, picked by an evaluated integer. |
| Operation | `MakeFunction`, `Start`, `Invoke` | Make a function value from a nested body, start a nested body as work that yields a task, call through a function value. |
| Suspension | `Suspend` | Now holds the **operation** it waits for and an optional result local. |
| Lifetime | `Release` | Still ends ownership of one place. Now also carries the resolved steps that do it. |

* **Captures.** A capture names a local of an enclosing body by identity.
  Both bodies read and write that one local. No capture is copied. A local
  that any function captures is *shared*. A read of a shared local taken
  before a call, a getter, a construction or a wait is settled into a
  temporary there, exactly as if the local had been written.
* **Waits.** Stage 3 emits `Suspend` where the source waits for a task it
  holds. The work is then a `Copy` of the task. A call to a member declared
  `async` yields its task and is an ordinary `Call`. Keeping the task
  (`async` before a call) lowers to that call alone. `async` before other
  work lowers to `Start` with the work as a nested body.
* **Releases.** `Release.Action` holds the steps that end the value. For an
  optional it tests presence first. For a task it waits. For a type with a
  release member it calls that member. A yielded value that itself owes a
  release is ended by a nested `Release`, with no limit on depth. If a type
  can reach itself through the values its release yields, the steps cannot
  be written out. Stage 3 then requests one extra member for that type,
  `MemberBody.Routine`, whose body ends the receiver and calls the same
  member on what comes back. The action is then one call of that member.
  The member is keyed, queued and emitted like any other. Its result is
  the model's unit type, which `BodyRequest` now carries as `Unit`.
* **Task locals.** A local holding a task is released at scope exit by
  waiting for it. A task that is read, watched or handed on elsewhere is
  refused.
* **Chosen places.** A `switch` whose arms all name places lowers to a
  `ChosenPlace`. Each arm evaluates the parts of its place into slots and
  stores its index. Slots of arms not taken hold the storage default. The
  place can then be named any number of times without evaluating anything.
* **Walking.** `StepWalk` enumerates the statements, blocks, operands and
  locals of one body. It does not enter nested functions. `Functions`
  lists them so a caller walks each as a body of its own.

### What stage 4 decides

A node is a `MethodKey`, a `LoweredFunction` or a function type. A member
or function waits if it contains a `Suspend`, if the member is declared
`async`, or if it needs a node that waits. A body needs each member it
calls, reads through a getter, constructs with or delegates to. A call
through a function value needs the value's type. A function type needs
every function made as that type. Making or starting a function does not
make the maker wait. Release actions are walked like any other steps, so
cleanup carries waits to its owner.

After the set stops growing, stage 4 rewrites the program. A `Declare` or
`Evaluate` whose operation is a `Call` to a waiting member that is not
declared `async`, or an `Invoke` through a waiting function type, becomes a
`Suspend` of that operation. Each `LoweredFunction` gets its `Waits` answer.
`AnalyzedProgram` holds the rewritten program, the waiting keys and the
waiting function types. From here on every wait is a `Suspend` step.

### What stage 5 chooses

* A task has one `TaskStorage` per closed result type. It gives the type,
  the wait and the start of work.
* A function type has one `FunctionStorage` per closed type. It gives the
  type and the call. If the type is in the waiting set, every value of it
  yields a task and every function made as it is emitted as waiting.
* A signature is `Async` if its key waits. A waiting member that was not
  declared `async` gets a task of its declared result.
* A supplied signature that mentions a waiting function type is refused.
  Supplied code expects the shape the type has when nothing waits.
* `Representation.Holds` answers how a type is held: `ByValue`,
  `ByReference` or `OnStackOnly`. Stage 6 asks nothing else of C#.

### What stage 6 decides

Stage 6 reads steps, `Holds` and each signature's `Async` answer.
For each `Suspend` it lists the operands alive across it. A local is
alive if it was declared before the wait and is used after it. Uses after
it include enclosing cleanup, the rest of an enclosing loop and its next
iteration, and captures of functions made later. Each survivor has one of
two answers.

| Answer | Applies to | Meaning |
| --- | --- | --- |
| `Kept` | A local held by value or by reference | The local itself outlives the wait. |
| `Respelled` | A member, element, payload or chosen place whose parts are all kept | The place is named again from its parts at each use. No reference to storage exists across the wait. |

It refuses, each with one `MIST0736`:

* a local held `OnStackOnly` that is alive across a wait;
* a member that waits and uses its own receiver, when the receiver is held
  by value (provisional, see the notes);
* an argument passed other than by value to a member that waits;
* a wait in a constructor, a getter or a field initializer.

`WaitSafeProgram.Waits` maps each `Suspend` to its survivors. Stage 7 needs
no extra node for either answer. Steps name places by their parts already,
and the tree never binds a reference to storage.

### Tree, cleanup and printing

* **Nodes.** `CsTry` (body and finally), `CsAwait`, `CsLambda` (parameters,
  block, waiting or not) and `CsChoose` (condition and two places). A
  signature carries `Async`.
* **Stage 7** maps one step to one node. `OnExit` becomes `CsTry`. `Release`
  becomes the block of its action. `Suspend` becomes an evaluation or a
  declaration of the wait from `TaskStorage`. `MakeFunction` becomes a
  `CsLambda`, `Start` and `Invoke` come from their storage. A `ChosenPlace`
  becomes nested `CsChoose` nodes over its candidates.
* **Stage 8** also folds inside `CsTry` and lambda bodies, keeps a discarded
  wait, splices a nested block that declares nothing and folds a temporary
  into the wait or the receiver that immediately consumes it. A receiver
  fold needs a call or construction as the value and plain arguments.
* **Stage 9** prints `async`, `try` and `finally`, a lambda with its block,
  `await` and a `CsChoose` as a conditional over references.

## Storage and the C# tree

Stage 5 chooses one `OptionalStorage` per closed optional. For a struct,
`Nullable<T>` uses construction, `HasValue` and `Value`. For a class, the
reference passes through unchanged and `is not null` tests presence. Both
use `default` of their selected storage type for absence. Stage 7 requests
these operations from the chosen storage for every use. The printer only
sees the resulting nodes.

* **Types** are `CsNamed` (namespace and identifier), `CsConstructed`
  (definition and arguments), `CsArray` (element type) or `CsVoid`. A signature
  records owner, name, result, staticness and parameter types. A constructor
  has no result. Known array lengths share the same vector representation.
* **Declarations** form a `CsProgram` with a main type and files. A file holds
  its declaration origin and a class, struct or interface with fields,
  methods and getters. A field can call its initializer body.
  Methods hold signatures, parameter identities, optional constructor
  initializers and blocks.
* **Statements** are blocks, declarations, assignments, evaluations, branches,
  while loops, breaks, returns and delegation. **Expressions** are literals,
  receiver, variable, type name, member, element, new array, construction, call,
  typed default, null test, cast, unary and binary nodes. Operators are enum
  values. Text conversion builds an invariant-culture call. No node stores
  a line of C#.
* **Cleanup** counts uses by local identity through nested blocks. Only an
  initialized, single-use temporary immediately before its consumer can fold.
  Substitution accepts a direct read or the sole argument of a static call
  with no receiver evaluation. It never moves work into a repeated test.
  Two adjacent branches testing the same single-assignment temporary can
  share a guard if the first has no else. This keeps a pattern assignment
  and its use on one path. A leading exit test inside a loop can become
  the loop condition. Delegation moves to the initializer only when it is first.
* **Printing** walks static type references for framework aliases and assigns
  distinct local names per method. Other names can be fully qualified. The
  supported tree uses only framework and project declarations. Future support
  dependencies must be discoverable from the finished tree.

The driver writes the sources and project file, then hands file origins and
the startup type to `CSharpOutput.Compile`. Both emitters use that path for
Roslyn, facades, runtime assets and deployment.

## MIST-4584 — Struct inheritance and abstract members

### Stages 1–3. Receiver, writer and call target

Stage 2 augments the analysis request with the closed receiver and the
writer's `MemberTable`. The original method and bound nodes still identify
the lifetime plan. A table contains its closed base, fields, method keys,
abstract contracts and slot bindings. Instance fields and methods flow from
base to derived. Constructors and static members stay on their own type.
An inherited key keeps its original declaration and takes the derived owner.
The writer supplies the type substitution, including the arguments of a
constructed base. The receiver supplies the type of `this`.

Abstracts declare slots. A concrete type binds them using the conformance
answers, including mappings from `with` blocks. A default supplies the
body of a slot left unfilled. A type inheriting that body retains the
writer's table even if its own binding for the slot changes. A signature
without a body represents an abstract slot or a get-only automatic
property. The latter can have a separate initializer body.

Stage 3 reads stage 2's decision through `MemberTable.Resolve`. Both
spellings of a call on the current receiver use the writer's binding
for the selected slot and the closed receiver for the copy. An abstract
receiver uses the slot's declaring abstract, including through a child
abstract. A concrete declaration selected by binding keeps its identity.
`Call` and `GetProperty` carry the final key. Stage 4 follows the same
edges as before.

A base chain constructs its selected base once, then reads and stores
the instance fields in ancestor order before the derived statements.
A conversion to an ancestor is an `Upcast` step. A declared binary
operator is a static call with arguments converted to their bound types.

### Stages 5, 7 and 9. Layout and signatures

Stage 5 chooses a `TypeLayout` per declaration. A struct has flat fields
and a conversion to each ancestor. An abstract becomes an interface.
Each slot binding supplies a pair of signatures for explicit forwarding.
Inherited and default copies, operators and initializer helpers receive
distinct names. The signatures already identify both ends of every call.

Stage 7 builds interface declarations, automatic getters, explicit
implementations and implicit conversions. A conversion starts with the
destination's storage default and assigns the listed fields, so copying
does not rerun a constructor. The printer spells these nodes in tree order.
Stages 6 and 8 retain their wait policy and exclusive responsibility for
temporary folding, respectively.
