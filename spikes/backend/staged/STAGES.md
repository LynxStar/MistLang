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
| 2. Close declarations | Project assembly, entry selection, hand-off | `ClosedProgram` | Which types, fields and methods exist, which need bodies and which are supplied. Requests stage 3 once per new body. |
| 3. Lower one body | `BodyRequest` | `LoweredBody` with `BodyReferences` | Read order, places, temporaries, conversions, control flow and lifetime steps. Checks for open types and returns the edges for stage 2. |
| 4. Find waits | `ClosedProgram` | `AnalyzedProgram` | Marks direct suspensions and propagates to callers until the set stops growing. |
| 5. Choose storage | `AnalyzedProgram` | `Representation` | Chooses a C# type for each reached type and a signature for each method. All supported locals use the representation of their type. |
| 6. Check wait safety | `Representation` | `WaitSafeProgram` | Only an empty waiting set passes today. Any wait is refused until values live across it can be checked. |
| 7. Build the tree | `WaitSafeProgram` | `CsProgram` | Maps steps to C# nodes and preserves their order. |
| 8. Legalize and simplify | `CsProgram` | Rewritten `CsProgram` | Hosts constructor delegation, checks expression statements, folds safe temporaries and simplifies loop tests. |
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

`ClosedProgram` holds the selected entry method, an array of `ClosedType`s,
the types used in signatures and steps, and a separate array of supplied
methods. Each closed type carries its declaration, fields and `ClosedMember`s.
Each closed member pairs a declaration with one lowered body. Constructors are
methods. A supplied call has a signature and no emitted body.

1. Enqueue the selected entry, then the fields, constructors and methods
   declared by the project, including uncalled ones. An unused synthesized
   clone conformance is outside those roots.
2. Mark a method seen **before** requesting its body. This terminates recursive
   calls. Follow the body's referenced types, fields and methods, including
   constructor delegation. An intrinsic array reaches its element type.
3. Stop when the queue is empty. Only the reached declarations cross into
   representation selection. The frontend still analyzes Standard.

The current key is declaration identity. Every accepted project declaration
is concrete and non-generic. The substitution is empty, and calls already
carry their bound member. Generic declarations, inherited dispatch and
top-level statements are refused. A generic implementation will need a key
containing the declaration and the closed enclosing and method arguments.
That same key must identify a call edge, its signature and its wait result.

## The step vocabulary

A body carries parameters, an optional receiver, an ordered block and its
references. A local's identity is the object. Its name is a hint. Local kinds
are receiver, parameter, declared local, counter, temporary and ownership flag.
A counter can change each iteration. A temporary gets one value per path
through its declaration.

| Layer | Kinds | Meaning |
| --- | --- | --- |
| Operand | `Constant`, `LocalValue`, `Place` | Already available. Constants carry a value, source text, unit or absence. |
| Place | `LocalPlace`, `MemberPlace`, `StaticPlace`, `ElementPlace` | Storage. An element carries both evaluated array and index. A struct field can retain a place as its holder. |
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

The vocabulary includes prototype steps beyond the supported program.
In particular, ownership can be expressed and tested as steps, while C#
cleanup, general patterns, optional conversions and suspension are unfinished.
The final walk checks closed types and gathers dependencies. It does not yet
prove definite assignment or exactly-once release on every path.

## The C# tree and its boundary

* **Types** are `CsNamed` (namespace and identifier), `CsArray` (element type)
  or `CsVoid`. A signature records owner, name, result, staticness and parameter
  types. A constructor has no result. Known array lengths share the same
  vector representation.
* **Declarations** form a `CsProgram` with a main type and files. A file holds
  its declaration origin and a class or struct with fields and methods.
  Methods hold signatures, parameter identities, optional constructor
  initializers and blocks.
* **Statements** are blocks, declarations, assignments, evaluations, branches,
  while loops, breaks, returns and delegation. **Expressions** are literals,
  receiver, variable, type name, member, element, new array, construction, call,
  cast, unary and binary nodes. Operators are enum values. Text conversion
  builds an invariant-culture call. No node stores a line of C#.
* **Cleanup** counts uses by local identity through nested blocks. Only an
  initialized, single-use temporary immediately before its consumer can fold.
  Substitution accepts a direct read or the sole argument of a static call
  with no receiver evaluation. It never moves work into a repeated test.
  A leading exit test inside a loop can become the loop condition.
  Delegation moves to the initializer only when it is first.
* **Printing** walks static type references for framework aliases and assigns
  distinct local names per method. Other names can be fully qualified. The
  supported tree uses only framework and project declarations. Future support
  dependencies must be discoverable from the finished tree.

The driver writes the sources and project file, then hands file origins and
the startup type to `CSharpOutput.Compile`. Both emitters use that path for
Roslyn, facades, runtime assets and deployment.
