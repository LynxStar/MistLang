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
| Preparation once | `void AbstractDeclaration.Prepare(IAbstractType type, TypeDeclarationNode? declaration, IAbstractDeclarationSite site)` | One helper per builder owns an identity set for that builder's lifetime. An absent body does not enter the set. Insert before resolving bases so recursive completion returns. Failure leaves the type marked, as before. Entities and nodes are borrowed. |
| Preparation order | Same call | Bases, modifier computation, attributes, modifier assignment, whole-type packed region, grouped regions in source order, type constraints, then associated slots in source order. No member signature binds before all slots are published. |
| Member routing | `void AbstractDeclaration.Build(IAbstractType type, TypeDeclarationNode? declaration, IAbstractDeclarationSite site)` | Prepare first, then methods, properties and indexers in source order. Slots, nested declarations, packed groups and skips are ignored. Fields, constructors, cast operators, operators and defaults are refused at the member wrapper. Unknown kinds retain the invariant exception. Build still requires a body. |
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

## Cost and proof

Allocation measurements and executed verification are recorded after implementation. The cost
probe excludes syntax parsing and compares identical direct construction inputs on the base,
default and Mist-backed compilers. Direct tests exercise decisions at Tier 1 and internal
construction chains at Tier 2. Both full suites retain the existing aggregate sample test.
