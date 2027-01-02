# Method group conversion and selection

MIST-4934 moves the decisions on `MethodGroupConversion`'s target-typed path to
`MethodGroupSelection` in `Source/Mist.ProgramModel/Construction/Binding/`.
The contract is first-class-functions 6.8 and 7.7–8, variadics 12–15 and exceptions 5.13.
The current standard pipeline is the source inspected; classic implementation is not a reference.

## Mapping before implementation

| Source form | Mist signature and replacement | Ownership, lifetime and equality | Failure and evaluation |
|---|---|---|---|
| `Convert(..., out ambiguous, ..., out selected)` | `MethodGroupChoice Select(IMistType? target, IMethodGroupSelectionFacts facts)` | One outcome owns a bounded list of borrowed closings; winner and methods retain reference identity | Non-function target gives no match. Exactly one winner, ambiguity and no match are distinct. Public C# overloads keep their out parameters as ordinary adapters |
| `Match` private record | `IMethodGroupClosing` with `Method`, `Parameters`, `ReturnType` | One immutable closing per admitted signature attempt; borrows the method, substitution and expanded parameters. No record equality is used; preference compares closing identity | C# implements entity substitution and lazy CLR task adaptation. Reading return type happens only after parameter admission, once per closing |
| `Preferred` local functions and deferred LINQ projections | `IReadOnlyList<IMethodGroupClosing> Preferred(IReadOnlyList<IMistType> parameters, IMistType? result, IMethodGroupSelectionFacts facts)` | Ordered bounded lists for one conversion; entities never copied | Primary exact, primary proof, less-specific exact, less-specific proof, first with deferral then without. Stop closing after the first nonempty admitted pass; hidden/refused/ranking filters run afterward and do not reopen search |
| `Closing`, `ParametersMatch`, `BeatsOnSignature` | `Close`, `ParametersMatch`, `BeatsOnSignature` in Mist | Methods and types are borrowed. Structural identity and proof conversions use published services | Stated arity first; infer only if generic and not stated; expand before ref rejection; refuse ref returns and any ref parameter; adapt return only after parameter match. Parameter proof is target-to-declared, return proof declared-to-target |
| `RefusedByEnum` query (not an iterator method) | `IReadOnlyList<IMethodGroupClosing> RefusedByEnum(...)` | Ordered bounded list, exact pass over both groups then proof pass over both | Preserve eager enumeration even when the caller consumes only the first refusal. Refusal is cached on its ordinary entity adapter and anchored through `MethodGroupFacts.AnchoredRefusal` |
| `RefusedEnum` record copy `with { Node }` | Ordinary `AnchoredRefusal` adapter reconstructs the existing refusal contract | Shares bound entities, new refusal evidence at the group's source anchor | Copy only at reporting/admission, never changes an existing refusal |
| `ResultType`, `Accepts`, enum fallback | `ResultType(...)`, `Accepts(...)`, `Refused(...)` | Pure exploratory decision; borrowed types and optional closing | A unique result wins; enum admission is opt-in. Argument admission refuses ambiguity; result inference may read the first refused result when opted in. No call or width registry is touched |
| Settling and bound expression creation | Ordinary `MethodGroupConversion` consumer of the Mist outcome | Finished reference retains receiver path, declaration identity, captures, closed signature and syntax anchors | Only settling commits stated diagnostics and records constructor closures, variadic widths and generic calls. SlotInference calls stay unchanged. Missing target remains silent |

There are no source iterator methods on this path. All existing enumerable projections are
bounded by candidate count or signature width. Rival projections stay lazy in the ordinary
adapter so published overload services control their traversal. Search creates no wrappers
for candidates: `IMethod` is the existing published entity contract.

## Bridges and removal conditions

| File | Role | Removed when |
|---|---|---|
| `MethodGroupSelection.ProgramModelSeed.cs` | Default C# twin; existing suffix discovery excludes it from the Mist-backed build | The default compiler starts from Mist |
| `MethodGroupFacts.cs` | Ordinary entity/interop adapter: receiver substitution, inference, pack expansion, Catch adaptation, overload and extension services | Those concrete model entities and services become available in Mist |
| `MethodGroupConversion.cs` | Stable binder API, expression materialization, source-anchored reporting and settlement effects | Expression entities, diagnostics and construction context move to Mist |

No central build settings, registries, overload engine or other binders change. The Mist target
must provide concrete public exports; the variant cannot compile this consumer without them.

## Verification and cost

Direct Tier 1 decision tests use stub facts; Tier 2 checks exercise the conversion and settling
chain with hand-built model inputs. Existing variadic, constrained rival and CLR Catch tests
cover real consumers. Assembly probes compare the selected helper assembly with build metadata.
Both compiler builds use the same checkpoint in separate checkouts and fresh external target
folders. Allocation measurements are recorded below.

The before/after allocation probe compiles the inspected standard-pipeline implementation at
`5c766d5d03dde90dea0cb3a0621c900af9599de9` under a different local class name and compares it
with the real consumer in the same process. It does not inspect classic. The harness is session
scratch, not a repository test. Apple arm64, .NET runtime 10.0.13, optimized harness over Debug
compiler assemblies, tiered compilation disabled (`DOTNET_TieredCompilation=0`), 2,000 warm-ups
and 20,000 conversions per case:

| Conversion | Before, seed dependencies | Seed-backed port | Before, Mist dependencies | Mist-backed port |
|---|---:|---:|---:|---:|
| One exact scalar signature | 4,672 B/op | 5,128 B/op | 4,696 B/op | 5,152 B/op |
| Scalar parameter mismatch | 6,144 B/op | 3,728 B/op | 6,168 B/op | 3,752 B/op |
| One inferred flattened pack | 6,264 B/op | 6,720 B/op | 6,288 B/op | 6,744 B/op |

The added 456 B on successful conversions comes with a closing adapter and ordinary adapter
maps for the existing ranking services. Refused passes avoid the former LINQ chains and pass
arrays. These are bounded by candidates and expanded parameter count, not retained in the model.
`Accepts` reads the outcome without allocating an otherwise discarded function-reference node;
conversion materializes the reference, and settlement publishes its calls. Timings under
concurrent worktrees are not a performance gate. Full ledger counts, target provenance hashes
and the Mist-backed comparison belong to the session evidence for the verified checkpoint.