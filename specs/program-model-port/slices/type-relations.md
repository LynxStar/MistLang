# Structural type relations

The path runs from binding, conversion, storage and emission callers through
`Construction/Binding/TypePairs` and `TypeIdentity`. Their entry points keep
the concrete CLR signatures and defaults. The selected implementation is
`TypePairing` and `StructuralIdentity` in the same namespace.

## Mapping

Below, T means IMistType, L means IReadOnlyList<IMistType>, C means
IConstructedType, P means func<IMistType, IMistType, bool> and M means
func<IConstructedType, bool>. The comparisons borrow the original entities,
lists and callbacks for the call. No result owns an entity. A mismatch returns
false, callback exceptions propagate, and no comparison produces a diagnostic
or changes a source anchor.

| Mist signature | Equality, order and cost |
|---|---|
| `bool InOrder(L, L, P)`, `bool Tuple(ITupleType, ITupleType, P)`, `bool Pack(L, L, P)` | Check lengths first, then corresponding elements left to right until failure. Linear, constant extra space. |
| `bool Construction(C, C, P, M?, bool)` | Compare arguments in order and owners by P, owners first only on request. Two absent owners agree. Exactly one needs M to accept the present owner. A concrete owner callback may need a delegate adapter. |
| `bool Signature(IFunctionType, IFunctionType, P, bool)` | Result first unless inputs first requested. Read both signatures before comparing. Stop at the first failed group as for construction. |
| `bool CoveredBy(L, L, P, bool)`, `bool SameConstituents(IUnionType, IUnionType, P)` | Existential search for each element, with reusable witnesses. Equal sizes and both directions for unions, reversing predicate arguments on the return pass to preserve original operand order. Quadratic worst case, no copied list. |
| `bool Same(T, T)` | Normalize body spelling, check reference, expand aliases, respect ownership and ignore tuple labels. Compare pack projections by pack reference and index, parameters by their service, unknowns alike. Recurse on definitions, arguments, owners, elements, unions, pure flag and signatures, spread operands and lifted domains and values (packs in order, otherwise object equality). Refinements require declaration identity, matching bases and no proven distinction. Reject unmatched structures before conversion identity fallback. |
| `bool DiffersAtMostInTupleNames(T, T)` | Reference or recursive tuple label erasure through matching qualifications, constructions, tuples, unions and functions only. Keep definition and delegate references, array rank and purity. No alias expansion or refinement merging. |
| `T AsItsBodyNamesIt(T)`, `bool IsSelfClosed(C?)` | Return the existing nested definition only for zero local arguments under a self-closed owner. Compare each owner's arguments with its parameters by reference and position through the whole chain. Absence ends the chain successfully. |
| `bool HasQualification(T)`, `bool RequiresErasedQualification(T, T)` | Short-circuit traversal with a call-local reference set for recursive shapes. Check source then target, excluding void targets, conversion as itself and a matching source union arm. |

Recursive comparisons use stack space proportional to depth and the work of
visited pairs, including nested union searches and existing alias substitution.
The shared comparison service holds three delegates for recursion. The
CLR adapter passes pack elements through the interface, boxing an immutable
array view without copying its storage. Non-null array ranks box for object
equality in the tuple-name comparison. Qualification allocates a set
only for a traversable root. No source out parameter, iterator method, record
copy or owned record occurs in either helper. LINQ searches become direct loops.
No iteration is materialized, so there is no new eager iteration to benchmark.

`TypeParts.Sequence` and `TypeParts.Child` are borrowed record struct views,
never compared or copied with changes here. The construction and signature
value tuples supply arguments and enclosing type, inputs and result. Mist reads
those same contract properties directly. Pack elements come from the existing
view. Role tags, traversal, pool keys and conversion policy stay with their
owners. The refinement slot iterator stays inside DistinctDeclarations.

## Transitional files

* `TypePairing.ProgramModelSeed.cs` and `StructuralIdentity.ProgramModelSeed.cs`
  supply the default build until bootstrap uses the Mist library directly.
* `TypePairs.cs` forwards concrete callbacks and pack views until callers can
  pass the Mist contracts directly.
* `TypeIdentity.cs`, `TypeRelationFacts.cs` and `Contracts/Types/ITypeRelationFacts.cs`
  connect the shared service to internal entity projections and existing
  alias, parameter, distinction and conversion services. Remove these adapters
  when those entities and services are accessible in Mist.

The focused comparison tests exercise both builds through the caller APIs.
Assembly metadata identifies the selected implementations. ProgramModelTargetTests
covers successful emission and diagnostic locations across stages.
