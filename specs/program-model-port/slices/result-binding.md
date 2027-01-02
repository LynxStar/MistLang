# Slice: Result construction and propagation

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4923.
Requirements 1 and 3 of [exceptions](../../exceptions/requirements.md) are the behavior it keeps.

**Path.** It starts at a type, a member or a bound value that may be a Standard `Result`. It covers recognizing a Result
and its two projections, choosing the case a value constructs, what becomes the payload, what `!` returns on failure,
and the target an explicit projection gives its operand. Classifying a conversion, tuple elements, operator selection,
ownership and Stage 5 are not in it.

## Mapping

There is no `out` parameter, iterator or record copy on the path. "Borrowed" means the helper stores the reference it
was given, never copies or changes it, and keeps it only for the question, or in the bound node it asked for.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `ResultCase` | enum | `enum ResultCase` with the same members | Value | Value | None | Compared as bytes, since `==` on a Mist enum boxes (MIST-4901) |
| `ResultTypes.Of(type)` | record | `readonly struct ResultShape`: `Type`, `Success`, `Error`, by `ResultShape? ResultRecognition.ShapeOf(IMistType? subject, ITypeReading reading)` | The three types are borrowed. `ResultTypes` stays a record around them for its callers | The model's own types | Absent for no type, another definition, or an arity other than two | No allocation in Mist. The adapter makes the one record it made before |
| `IsResult`, `IsTag`, `IsPayload` | patterns | `bool IsResult(IMistType definition, ITypeReading reading)`, `bool IsTag(LookupResult? member, IMistType? declaring, ITypeReading reading)`, and `IsPayload` alike | Pure | A definition by its qualified name, read through a storage projection to its source | False for another name, result or declaring type | The name is compared before the declaring type |
| `Projection(type)`, `IsProjection` | tuple | `readonly struct ResultProjection`: `Case`, `Payload`, by `ResultProjection? ResultRecognition.ProjectionOf(IMistType subject, ITypeReading reading)`; `ResultCase? CaseOf(IMistType definition, ITypeReading reading)` | The payload is borrowed | As above | Absent for an arity other than one | No allocation. The adapter returns the same tuple |
| `Select(from, interner, constant)`, `Select(tuple, interner, trials)` | nullable enum | `ResultCase? ResultSelection.Select(ResultShape result, IMistType from, IResultConversions conversions, ITypeReading reading)`, and `SelectTuple` alike | Borrowed for one question | None | Absent for both cases, neither, or a value that is another Result | Both cases are always asked, success first. A projection asks only its own case and never reads the constant |
| `Fits` | predicate | `bool ResultSelection.Fits(IMistType from, IMistType to, bool readsConstant, IResultConversions conversions, ITypeReading reading)` | Pure | A Result target takes only an identical type | False stops the case | Identity first, then the conversion, then the constant |
| `Construct(value, selected, ...)` | node building | `IFailureValue ResultConstruction.Construct(IFailureValue value, ResultShape result, ResultCase selected, IResultConstructionSteps steps, ITypeReading reading)` | The payload is the bound node itself. A read of an owning projection moves it | By reference | None. A failed conversion leaves the payload as it is | The value's node is used once: unwrapped, read through `Payload`, or whole. Then one conversion and one node |
| `Formed(call, interner)` | node building | `IFailureValue ResultConstruction.Formed(IFailureValue call, IResultConstructionSteps steps)` | The receiver becomes the owned payload of the new node | The same call when nothing is formed | The call stays when the projection is not owning or has no sole constructor | The projected receiver is asked before ownership |
| `ResultPropagationBinder.Bind` | node building | `IFailureValue ResultPropagation.Bind(IFailureValue operand, IMistType? returnType, IResultPropagationSteps steps, ITypeReading reading)` | The operand is held once by the new node, which the error read shares | By reference | A plain operand is kept behind an identity. An absent return type leaves the error unconverted | The error is read, converted, then wrapped only for a Result return |
| `ProjectionTarget(node, ctx)` | pattern | `IMistType? ResultPropagation.ProjectionTarget(PostfixNode node, IMistType? target, ITypeReading reading)` | The syntax node is borrowed | The target's own payload | Absent for every other postfix shape, and without an expected Result | The target is read only after the shape fits. No allocation |

Three contracts are what the slice asks of C# services it cannot name.

| Type | Asks |
|---|---|
| `abstract IResultConversions` | `IsIdentity`, `Converts`, `ConstantFits` and `AcceptsElements`, each for one pair of types |
| `abstract IResultConstructionSteps` | The payload a projection wraps, whether a type is owned, and the nodes: a payload read, a conversion, a construction, an owning projection |
| `abstract IResultPropagationSteps` | The nodes of a propagation at the syntax node of its `!` |

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/Binding/ResultShape.ProgramModelSeed.cs`, `ResultSelection.ProgramModelSeed.cs`, `ResultConstruction.ProgramModelSeed.cs`, `Expressions/ResultPropagation.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Construction/Binding/ResultTypes.cs` | Keeps the interface of the binder, Stage 5 and the backend, and types the answers as the C# entities | Its callers and the entities are Mist's |
| `Construction/Binding/ResultConversions.cs` | Hands a pair of types to the classifier, the constant rule and the tuple rule | Those rules are Mist's |
| `Construction/Binding/ResultConstructionSteps.cs`, `Expressions/ResultPropagationBinder.cs` | Build the bound nodes | The bound expressions are Mist's |

`ResultTransfers` stays C#. It reads bound expressions for ownership, and the slice asks it only for a projected payload.

## Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, best of five runs
of 100,000 after warm-up. The machine was shared, so the times are rough and the byte counts exact. The seed twin
allocates what the Mist slice does. No row materializes a list.

| Operation | Before | This contract, in Mist |
|---|---|---|
| Recognize a Result | 25 ns, 40 B | 52 ns, 40 B |
| Recognize another type | 4 ns, 0 B | 15 ns, 0 B |
| Recognize a projection | 26 ns, 0 B | 48 ns, 0 B |
| Select a unique payload | 3,403 ns, 4,960 B | 3,366 ns, 5,056 B |
| Select, neither case | 6,267 ns, 9,920 B | 6,454 ns, 10,016 B |
| Construct from a value | 3,662 ns, 5,192 B | 3,771 ns, 5,344 B |
| Construct from a stored projection | 555 ns, 536 B | 602 ns, 688 B |
| An ordinary call, nothing formed | 14 ns, 0 B | 34 ns, 56 B |

A selection adds one adapter of 96 B, and a construction or an ordinary call one of 56 B.

## Proof

| Claim | Where |
|---|---|
| Recognition by name, arity and projection source; the order and number of questions; payload, anchor and propagation steps | `ResultDecisionTests`, Tier 1 |
| The Mist path ran | The same class compares the assembly of each type with the one the build selected |
| Real conversions, ownership and tuple elements answer as before | `ResultConstructionTests`, `ResultProjectionTests`, `ResultProjectionTargetTests`, `ResultProjectionTransferSourceTests`, Tier 1, unchanged |
| A lambda returns the failure as its inferred Result | `LambdaResultAndPromiseBindingTests`, unchanged |
| The emitted program is unchanged | `samples/ResultFoundation` through AllFeaturesV2 |
| Everything else is unchanged | The full suite on both builds |
