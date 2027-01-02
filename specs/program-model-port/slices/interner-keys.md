# Structural interner keys (MIST-4884)

## Boundary and mapping

This slice owns equality and cached hash formation for the four structural keys used by
`Construction/Resolution/TypeInterner.cs`. The C# interner keeps its pools, entity allocation,
`ClassType.Project`, and union normalization. `TypeIdentity` and `TypePairs` remain separate:
semantic equivalence must not replace reference identity in a pool key.

All four keys keep thin C# readonly struct representations, rather than records. Their
comparison and hash decisions are the public static Mist class `InternerKeyRules`. There are no record copies,
source `out` helpers, or iterator methods in these key algorithms. The surrounding pool's CLR
`Dictionary.TryGetValue(out ...)` calls remain interop. Function shape materialization already
returns parameters followed by result; this slice does not introduce an eager iterator conversion.

| Existing key | Mist signature | Ownership and lifetime | Equality and failures | Evaluation and allocation |
|---|---|---|---|---|
| `ConstructedTypeKey` | `ConstructedHash(definition, arguments, enclosing, rank): int`; `SameConstructed(definition, arguments, enclosing, rank, otherDefinition, otherArguments, otherEnclosing, otherRank): bool` | Owns an argument snapshot; borrows definition, arguments and enclosing entities for the pool lifetime | Definition and enclosing by reference, rank by nullable value, arguments by reference in order; length matters | Eager O(n) snapshot and hash; one array, no key object |
| `TypeListKey` | `TypesHash(IReadOnlyList<IMistType> types): int`; `SameTypes(IReadOnlyList<IMistType> types, IReadOnlyList<IMistType> other): bool` | Owns a snapshot, borrows entities | Reference identity in order, with multiplicity and length | Eager O(n) snapshot and hash; one array |
| `UnionTypeKey` | `TypesHash(types): int`; `SameTypes(types, other): bool` | Borrows the private normalized list and entities; caller never mutates it | Positional reference identity; normalization alone flattens, deduplicates and orders constituents | Eager O(n) hash; no new list or array |
| `AnonymousTypeKey` | `AnonymousHash(IReadOnlyList<string> names, IReadOnlyList<IMistType> types): int`; `SameAnonymous(names, types, otherNames, otherTypes): bool` | Owns snapshots of names and type references | Ordered ordinal names and ordered reference type identity; counts independently matter | Eager O(names + types); two arrays |

The representation exposes `bool Equals(Key other)`, `override bool Equals(object? obj)` and
cached `override int GetHashCode()`. Hash constructors and typed equality delegate directly to
Mist. Mist receives borrowed `IReadOnlyList` projections without allocating another graph.
Constructed scalar parameters are `IMistType definition`, `IMistType? enclosing`, and `int? rank`
on each side. There are no optional-result helpers or new failure states. Different hashes are only a lookup shortcut; every equal-hash
candidate receives full equality. Hashes use `RuntimeHelpers.GetHashCode` for entities and
`StringComparer.Ordinal` for names, never entity virtual equality or name-based type identity.
Default-initialized keys are not pool inputs, as with the original structs. Inputs are non-null
lists with valid entity references; this boundary adds no diagnostic or failure mode. An absent
enclosing type and rank are valid. No source anchor is replaced or reconstructed.

Tuple and function pools remain separate even where their ordered type lists compare equal.
Function purity and CLR delegate identity stay in the existing outer tuple key. Associated-type
arguments also use the ordered list key. Union keys do not sort, flatten, or remove duplicates:
the existing normalizer owns permutation behavior, including its existing equal-name ordering.

## Temporary boundaries

| File | Role | Removal condition |
|---|---|---|
| `Source/Mist/ProgramModel/Construction/Resolution/InternerKeyRules.ProgramModelSeed.cs` | Default-build twin of the comparison and hash rules | Default compiler bootstraps the Mist slice |
| `Source/Mist/ProgramModel/Construction/Resolution/InternerKeys.cs` | Snapshot storage, cached hash, `IEquatable` and CLR object dispatch only | Mist can preserve the required CLR value-type override dispatch |
| `Source/Mist/ProgramModel/Construction/Resolution/TypeInterner.cs` | Pools and concrete entity allocation, calls the selected keys | Allocation and the rest of this path move to Mist |

The rules class is public so the separately compiled Mist assembly can supply it to `Mist.Core`.
Its signatures use contracts only; an internal enclosing entity projects to `IMistType` without
copying. Keys remain internal to Core. A probe of an all-Mist struct emitted `Equals(Object?)`
and `GetHashCode` without CLR `override`; relying on those for boxed dispatch or generic hashing
would lose the key contract. The C# representation isolates that boundary instead of changing the
language. It makes no identity, ordering, name, rank or hash-combination decision. Remove it once
the Mist representation can supply those CLR slots with equivalent allocation cost.

No shared contracts, project selectors, fixtures, or sibling APIs need changes. Rules use indexed
iteration over the existing snapshots. No iterator is materialized; union hashing also avoids the
old interface enumerator allocation. Anonymous hashing combines `TypesHash(types)` as an integer,
equivalent to the original nested list key's cached `GetHashCode`.

## Verification and cost

Dedicated direct key tests prove identity, order, counts, names, snapshots, cached hashes and
negative comparisons. Dedicated interner tests prove object reuse and distinction, rank,
function pool separation, permutation and duplicate behavior. The existing collision and
interning tests remain unchanged. Assembly metadata and the real pool key types prove selection;
the full suite on both builds covers valid output and invalid diagnostics without baseline edits.

No iteration becomes materialized in this slice. Snapshot and hash costs will be measured on
both selected implementations and recorded here before handoff.
