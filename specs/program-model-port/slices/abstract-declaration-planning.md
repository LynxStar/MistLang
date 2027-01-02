# Abstract preparation and associated slot declarations

[Port design](../design.md) · [Requirements](../requirements.md)

This slice follows `ProgramModelBuilder`'s abstract completer through `AbstractTypeBuilder.Prepare`
and `Build`, then `TypeSlotBuilder.Resolve`. Associated types requirements 1, 2, 4 and 8,
abstract type unification and packed types define its contract. Conformance and slot lookup stay
outside this slice.

## Contract before code

There are no source `out` parameters, iterator methods, records or record copies on this path.
The old `OfType` and `Any` ranges are consumed immediately. Indexed loops keep their order and
short circuit at the same point without materializing a range. No consumer observes laziness.
`MemberModifiers` crosses the bridge as the same value; it is never copied with changes here.

| Decision | Mist signature | Ownership, lifetime, equality and failure |
|---|---|---|
| Preparation once | `AbstractDeclaration(IEqualityComparer<IAbstractType> identity)`; `void AbstractDeclaration.Prepare(IAbstractType owner, TypeDeclarationNode? declaration, IAbstractDeclarationSite site)` | The adapter supplies the reference comparer. One helper per builder owns an identity set for that builder's lifetime. An absent body does not enter the set. Insert before resolving bases so recursive completion returns. Failure leaves the type marked, as before. Entities and nodes are borrowed. |
| Preparation order | Same call | Bases, modifier computation, attributes, modifier assignment, whole-type packed region, grouped regions in source order, type constraints, then associated slots in source order. No member signature binds before all slots are published. |
| Member routing | `void AbstractDeclaration.Build(IAbstractType owner, BodyTypeTypeDeclarationNode declaration, IAbstractDeclarationSite site)` | Prepare first, then methods, properties and indexers in source order. Slots, nested declarations, packed groups and skips are ignored. Fields, constructors, cast operators, operators and defaults are refused at the member wrapper. Unknown kinds retain the invariant exception. The adapter narrows the body with the existing CLR cast; Build still requires one. |
| Slot admission | `void TypeSlotDeclaration.Resolve(AssociatedTypeSlotDeclarationNode declaration, ITypeSlotDeclarationSite site)` | Report modifiers before testing duplicates. Compare stripped names across all arities. Reject a duplicate before creating its scope. Compute arity from the syntax and use the existing resolver's arity formatter. |
| Slot construction | Same call | Create a slot with its next ordinal and fresh member scope parented by the abstract scope. Populate its parameters, resolve an optional bound, resolve where clauses, then publish. A slot and all its parameters retain their original identity. Publication makes the slot nameable through TypeScope. |

The sites are short-lived ordinary adapters. They expose entity reads and writes, diagnostic
reporting and resolver operations, rather than choosing which operation to run. The slot site
returns the newly created `ITypeSlot`; subsequent operations receive that same object. It owns
no extra construction state. Finished model contracts and existing public interfaces are unchanged.

## Bridge removal

| File | Role | Remove when |
|---|---|---|
| `AbstractDeclaration.ProgramModelSeed.cs`, `TypeSlotDeclaration.ProgramModelSeed.cs` | Default C# twins | The default compiler bootstraps from Mist |
| `AbstractTypeBuilder.cs`, `AbstractTypeBuilder.Site.cs` | Calls the selected helper and adapts entities, diagnostics and builders | Abstract entities and their builders are Mist-authored |
| `TypeSlotBuilder.cs` | Calls the selected helper and adapts scopes, parameters and constraints | Slot entities, scopes and resolvers are Mist-authored |

`MemberTypeBuilder`, concrete/member/type/model builders, packed helpers, slot lookup and
conformance policy are not changed. Existing wildcard discovery selects the new sources and
excludes the seed twins in the Mist-backed build.

## Cost

Measured on Apple arm64, .NET runtime 10.0.13, SDK 11.0.101, Release probe over Debug compiler
assemblies, with tiered compilation disabled. Each row uses 2,000 warm-ups and 10,000 measured
iterations of `GC.GetAllocatedBytesForCurrentThread`. Parsing happens once outside the measurement.
The base is `6cd3bd8721078c995247cf69142ae5c7c501a2b9`; the port's production sources are at
`25c03ff4349a891bd798a551db67178e5998f302`.

Fresh preparation includes a fresh model, diagnostic bag, empty ambient provider, builder context,
abstract entity and builder. Repeated preparation reuses all of them after one successful preparation.
The two-slot row declares `Item` and `Converted<T> : T where T : class`. The duplicate row declares
`Item<T>` then `public type Item`.

| Preparation | Base C# | Seed twin | Mist-backed |
|---|---|---|---|
| Empty abstract | 7,416 B | 7,472 B | 7,472 B |
| Two slots | 11,464 B | 11,344 B | 11,392 B |
| Duplicate with modifiers | 13,440 B | 13,320 B | 14,256 B |
| Already prepared | 0 B | 32 B | 32 B |

The helper adds one 24-byte object per builder and its site adds 32 bytes per preparation call.
Slot sites replace the captured LINQ predicate and enumerator. The Mist-backed totals also include
Storm's Mist syntax and the already ported parameter and diagnostic helpers; their differences in
the two slot rows are not isolated to this slice. No list is materialized for traversal or collision
checking. Arity formatting now precedes allocation of the slot scope; both are pure operations and
neither publishes a model entity or reports a diagnostic.

## Proof

| Claim | Probe |
|---|---|
| Reentry, identity, absent bodies, failure retention and operation order | `AbstractDeclarationDecisionTests`, Tier 1, recording site |
| Every declared member kind routes, skips or refuses its original wrapper | The same class's routing theory, Tier 1 |
| Slot construction precedes publication, with modifiers reported before duplicate refusal | `TypeSlotPlanTests`, Tier 1, recording site |
| Cross-arity collisions and arity-bearing registration | Existing `TypeSlotDeclarationDecisionTests` |
| Later slots resolve in method, property and indexer signatures through the real consumer | `AbstractTypeConstructionTests`, Tier 2; also checks both helpers' selected assembly |
| Per-slot scope, enclosing and local parameter identities, ordinals, unresolved bounds and refusal anchors | The same construction class, Tier 2 |
| Slot lookup, bound substitution and member bodies | Existing `TypeSlotResolutionTests`, `AssociatedTypeConstraintTests` and `MemberBodyConstructionTests` |

The unknown-member branch retains the ordinary adapter's invariant exception. No synthetic AST
subclass is needed: the default syntax's abstract `Children` and Storm's Mist target's nonvirtual
`Children` have different subclass contracts. Both full suites retain the existing aggregate sample
test. Build, format and suite execution evidence belongs in the Carbonek session report.
