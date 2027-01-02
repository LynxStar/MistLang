# Optional union recognition and lifting

MIST-4999 ports `OptionalUnion` and `Construction/Binding/OptionalLifting`. The contract is
optional-types requirements 2–6, the union contract and the existing consumer behavior. Only an
exactly two-member union containing `Standard.Void` is an optional carrier optimization; a wider
union still admits conditional access and projects to every present arm.

## Mapping before implementation

There are no source `out` parameters, iterator methods, records or record copies on this path.
The existing `Where` iterator is immediately materialized by `NonVoidPortion`; no consumer sees
it. `InnerType` stops at the first present member. Membership stops at the first absent member.

| Source signature | Mist signature on `OptionalDecisions` | Ownership, equality, failure and evaluation |
|---|---|---|
| `bool IsVoid(IMistType)` | `bool IsVoid(IMistType)` | Borrowed entity; ordinal qualified-name comparison with `Standard.Void`; no identity substitution |
| `bool ContainsVoid(IMistType)` | `bool ContainsVoid(IMistType, IOptionalTypeFacts)` | Only concrete unions supplied by the adapter; ordered short-circuit scan; bare Void is false |
| `bool IsOptional(IMistType)` | `bool IsOptional(IMistType, IOptionalTypeFacts)` | Exactly two members plus membership; wider, empty and single-member unions are false |
| `bool AdmitsConditionalAccess(IMistType)` | `bool AdmitsConditionalAccess(IMistType, IOptionalTypeFacts)` | Read constructed definition first, then membership, special receiver form, then external declared definition; no source or semantic lookup |
| `IMistType? InnerType(IMistType)` | `IMistType? InnerType(IMistType, IOptionalTypeFacts)` | Borrowed first present entity by identity; null for non-optionals; malformed two-Void input retains the no-matching-element failure |
| `IMistType Lift(IMistType, IMistType, TypeInterner)` | `IReadOnlyList<IMistType>? LiftConstituents(IMistType, IMistType, IOptionalTypeFacts)` | Null means retain the original entity; error, Void and already-containing-Void paths short-circuit; otherwise a new ordered pair, then the adapter calls the existing interner |
| `IMistType NonVoidPortion(IMistType, TypeInterner)` | `IReadOnlyList<IMistType>? NonVoidConstituents(IMistType, IOptionalTypeFacts)` | Null means retain original, including empty remainder; otherwise a new list of all present constituents in original order, then the existing interner normalizes it |

The pair/list lives for one normalization call. Entities are borrowed for the model lifetime;
no source anchor, diagnostic, mutable construction state or finished model is created or changed.
No eager list replaces an observable lazy result. The removal list is private to its caller.
The interner alone owns flattening, canonical order, duplicate removal, single-member collapse
and canonical identity. Mist has no throw statement. `MissingPresent()` transports the existing CLR invariant exception;
Mist decides when it is needed, with no predicate or search in that adapter.
The adapters keep every existing caller signature, including backend
callers. No consumer, interner, comparison, analyzer, emitter or shared fixture changes.

## Bridge

| File | Purpose | Removal condition |
|---|---|---|
| `ProgramModel/OptionalUnion.cs` | Stable internal API forwarding to selected decisions | Consumers can call Mist directly after entity migration |
| `ProgramModel/OptionalTypeFacts.cs` | Ordinary adapter for concrete union membership, special C# entity forms, constructed/declared definition facts and CLR exception transport | Entity contracts expose those same facts after their migration and Mist can throw directly |
| `Construction/Binding/OptionalLifting.cs` | Applies the selected constituent decision through the existing interner | Interner is accessible directly from Mist |
| `ProgramModel/OptionalDecisions.ProgramModelSeed.cs` | Default-build twin, discovered by existing seed glob | Default compiler starts from Mist; never compiled in Mist-backed build |

## Verification and costs

`OptionalUnionDecisionTests` (Tier 1) covers accepted/refused forms, identity fast paths, ordered
removal, short-circuit facts and malformed input. `OptionalLiftingTests` (Tier 2) exercises normalization
through the unchanged interner. The former also checks the build-selected helper assembly.
Existing conditional receiver/call, operator and multi-constituent tests exercise real consumers.
Both builds run the same focused tests and full suite in separate checkouts with external fresh
Storm and ProgramModel output directories. The allocation measurements below compare the original path with both selected implementations.


### Measured allocation

Measured on Apple arm64, .NET 10.0.13 / SDK 10.0.113, using Debug compiler assemblies. An external
scratch harness binds compiled expression delegates to the existing internal APIs, warms each
case 20,000 times, then measures 100,000 calls with `GC.GetAllocatedBytesForCurrentThread`.
Reflection and delegate construction happen before measurement. Figures are rounded bytes per
call; Boolean results include the harness's 24-byte boxing cost. Union inputs are array-backed;
the interner is warm. These are bounded comparison probes, not cold compilation measurements.

| Operation | Original at `4c51e1986` | Seed at `b349842d9` | Mist-backed at `b349842d9` |
|---|---:|---:|---:|
| Contains Void in a wider union | 56 | 56 | 56 |
| Conditional access on an external declaration | 24 | 24 | 72 |
| Conditional access on an optional | 56 | 56 | 56 |
| Inner extraction | 32 | 64 | 64 |
| Lift an existing optional | 32 | 32 | 80 |
| Lift a present type | 136 | 144 | 192 |
| Remove Void from a bare present type | 0 | 0 | 0 |
| Remove Void from a wider union | 224 | 224 | 224 |

The extra inner-extraction enumeration costs 32 bytes on these inputs. The bounded pair list
costs eight bytes more than the original collection expression. Mist emits enum comparison as
`object.Equals`, boxing both operands: the additional 48 bytes appear only on paths that compare
a receiver form. No emitter or comparison changes belong to this slice. All identity fast paths
retain the original entity despite those allocation differences.
