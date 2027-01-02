# Structural interner keys (MIST-4884)

## Boundary and mapping

This slice owns equality and cached hash formation for the four structural keys used by
`Construction/Resolution/TypeInterner.cs`. The C# interner keeps its pools, entity allocation
and the projection of a definition, whose choice is the [class projection](class-projection-selection.md) slice. Union normalization is in the [interner lifetime](interner-lifetime.md) slice. `TypeIdentity` and `TypePairs` remain separate:
semantic equivalence must not replace reference identity in a pool key.

All four keys keep thin C# readonly struct representations, rather than records. Their
comparison and hash decisions are the public static Mist class `InternerKeyRules`. There are no record copies,
source `out` helpers, or iterator methods in these key algorithms. The surrounding pool's CLR
`Dictionary.TryGetValue(out ...)` calls remain interop. Function shape materialization already
returns parameters followed by result; this slice does not introduce an eager iterator conversion.

| Existing key | Mist signature on `InternerKeyRules` | Key ownership and lifetime | Equality and failures | Evaluation and allocation |
|---|---|---|---|---|
| `ConstructedTypeKey` | `int ConstructedHash(IMistType definition, IReadOnlyList<IMistType> arguments, IMistType? enclosing, int? rank)`; `bool SameConstructed(IMistType definition, IReadOnlyList<IMistType> arguments, IMistType? enclosing, int? rank, IMistType otherDefinition, IReadOnlyList<IMistType> otherArguments, IMistType? otherEnclosing, int? otherRank)` | Owns an argument snapshot; borrows definition, arguments and enclosing entities for the pool lifetime | Definition and enclosing by reference, rank by nullable value, arguments by reference in order; length matters | Eager O(n) snapshot and hash; one array, no key object |
| `TypeListKey` | `int TypesHash(IReadOnlyList<IMistType> types)`; `bool SameTypes(IReadOnlyList<IMistType> types, IReadOnlyList<IMistType> other)` | Owns a snapshot, borrows entities | Reference identity in order, with multiplicity and length | Eager O(n) snapshot and hash; one array |
| `UnionTypeKey` | `int TypesHash(IReadOnlyList<IMistType> types)`; `bool SameTypes(IReadOnlyList<IMistType> types, IReadOnlyList<IMistType> other)` | Borrows the private normalized list and entities; caller never mutates it | Positional reference identity; normalization alone flattens, deduplicates and orders constituents | Eager O(n) hash; no new list or array |
| `AnonymousTypeKey` | `int AnonymousHash(IReadOnlyList<string> names, IReadOnlyList<IMistType> types)`; `bool SameAnonymous(IReadOnlyList<string> names, IReadOnlyList<IMistType> types, IReadOnlyList<string> otherNames, IReadOnlyList<IMistType> otherTypes)` | Owns snapshots of names and type references | Ordered ordinal names and ordered reference type identity; counts independently matter | Eager O(names + types); two arrays |

The representation exposes `bool Equals(Key other)`, `override bool Equals(object? obj)` and
cached `override int GetHashCode()`. Hash constructors and typed equality delegate directly to
Mist. Mist receives borrowed `IReadOnlyList` projections without allocating another graph.
Constructed parameters are `IMistType definition`, `IReadOnlyList<IMistType> arguments`,
`IMistType? enclosing`, and `int? rank` on each side. Anonymous comparison takes
`IReadOnlyList<string> names`, `IReadOnlyList<IMistType> types`,
`IReadOnlyList<string> otherNames`, and `IReadOnlyList<IMistType> otherTypes`. There are no
optional-result helpers or new failure states. Different hashes are only a lookup shortcut;
every equal-hash candidate receives full equality. Hashes use `RuntimeHelpers.GetHashCode` for entities and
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
| `Source/Mist/ProgramModel/Construction/Resolution/InternerKeys.cs` | Snapshot storage, cached hash, `IEquatable` and CLR object dispatch only | Mist can preserve the required CLR value-type override dispatch (MIST-4902) |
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
interning tests remain unchanged. `InternerKeyContractTests` has 23 Tier 1 cases;
`InternerKeyPoolTests` has 9 Tier 2 cases, all using directly constructed entities. The existing
`ProgramModelTargetTests` provides the Tier 4 binding/analysis/emission seam and invalid-name
diagnostic anchors. Assembly metadata and the real pool key types prove selection;
the full suite on both builds covers valid output and invalid diagnostics without baseline edits.

No iteration becomes materialized in this slice. Measured on Apple arm64 with .NET 10,
a Release scratch harness over the Debug compiler assemblies at `9c2e16306`, 30,000 warm-up
iterations and 1,000,000 measured operations per row. Inputs contain two entity references and,
for anonymous keys, two names. These are indicative single-run timings, not a performance gate;
allocation counts exclude the stopwatch. Both harnesses print the selected rules assembly.

| Operation | Seed ns/op | Mist ns/op | Bytes/op, both |
|---|---:|---:|---:|
| Constructed snapshot and hash | 83.9 | 95.0 | 40 |
| Ordered-list snapshot and hash | 72.8 | 82.8 | 40 |
| Union hash | 33.8 | 35.4 | 0 |
| Anonymous snapshots and hash | 171.2 | 259.7 | 80 |
| Constructed equality, hit | 24.1 | 35.4 | 0 |
| Ordered-list equality, hit | 18.0 | 25.7 | 0 |
| Union equality, hit | 18.2 | 26.7 | 0 |
| Anonymous equality, hit | 59.6 | 52.7 | 0 |

At parent `c510115a1`, the 28 pre-port focused cases passed on the original C# implementation.
After the port, 62 focused cases passed on each target (the 28 existing interning cases,
32 new cases, and 2 existing integration cases). Each full ledger run passed 30,108 cases:
28,685 Mist, 328 CLI, 1,067 Storm generator, and 28 Storm consumer tests. Both solution builds
reported zero warnings. `dotnet format Mist.slnx --verify-no-changes` passed on both
build selections, and `git diff --check` passed. This includes the unchanged `AllFeaturesV2` stdout baseline,
`Testing` under `mist test`, and the existing invalid-name diagnostic/source-anchor checks.
The variant runs in a second checkout with both `StormMistArtifacts` and
`ProgramModelMistArtifacts` exported, using dedicated outputs built from the checkpoint.

The isolated struct probe is recorded as Unverified discovery MIST-4902. It prints
`direct=731, generic=1604986167, boxed=1604986167` for a declared hash of 731;
the inherited hash number is process-dependent. This slice keeps the representation boundary
until that dispatch contract can be met in Mist. No language change is part of this slice.
