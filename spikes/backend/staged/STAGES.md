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
| 4. Find waits | `ClosedProgram` | `AnalyzedProgram` | Marks direct suspensions and propagates to closed callers until the set stops growing. |
| 5. Choose storage | `AnalyzedProgram` | `Representation` | Chooses a C# type for each reached type and a signature for each method. All supported locals use the representation of their type. |
| 6. Check wait safety | `Representation` | `WaitSafeProgram` | Only an empty waiting set passes today. Any wait is refused until values live across it can be checked. |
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
substituted fields and closed members. Each member has one `ClosedSignature`
and one body. A supplied call has a signature alone.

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
Nested declarations, inherited dispatch, top-level statements and supplied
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
In particular, ownership can be expressed and tested as steps, while C#
cleanup, general patterns and suspension are unfinished.
The final walk checks closed types and gathers dependencies. It does not yet
prove definite assignment or exactly-once release on every path.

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
  its declaration origin and a class or struct with fields, methods and
  getters. A field can call its initializer body.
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
