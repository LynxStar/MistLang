# Clone self-references

[Port design](../design.md) · [Newtypes requirement 3](../../newtypes/requirements.md)

ScopeResolver.Construct asks CloneRenaming.Rename before constructing a written generic
type. Only the nearest clone scope can replace it. A miss lets the resolver intern the
original construction with its enclosing instance. Neither branch here reports a diagnostic,
stores syntax or changes an entity.

## Contract before translation

There are no source out parameters or yield iterators. The dictionary's two CLR
TryGetValue calls use out locals. Replace them with slots in clone parameter order,
found by reference scan like the existing Contains. Binding is the only record.
No consumer compares it. The LINQ range and projection are both consumed immediately.

| Source | Mist signature | Ownership, evaluation and failure |
|---|---|---|
| Rename | IMistType? Rename(object scope, IMistType definition, IReadOnlyList<IMistType> arguments, object interner) | Borrow handles for one call. Walk parents on demand. Stop even at an incomplete clone or a different source object and return absent. |
| Match and argumentFor | IMistType? Match(IMistType clone, IReadOnlyList<IMistType> pattern, IReadOnlyList<IMistType> arguments, object interner) | Allocate slots only for an eligible pattern of matching length. On success keep the non-generic clone or close it in declaration order. Preserve unbound parameters and single arguments by reference. Only repeated arguments normalize. |
| Binding and with | readonly struct CloneBinding(IMistType? argument, bool repeated), CloneBinding Repeated() | One value per parameter per match. Absent means unbound. Copy the first reference and mark repeated only after agreement. |
| AllMatch and Matches | bool AllMatch(IReadOnlyList<IMistType> pattern, IReadOnlyList<IMistType> arguments, IReadOnlyList<IMistType> parameters, List<CloneBinding> bindings), bool Matches(IMistType expected, IMistType actual, same trailing pair) | Check arity before indexed left-to-right descent. Nested patterns require identical definitions. Stop at first failure and discard local slots. |
| Same and SameUnionConstituents | bool Same(IMistType left, IMistType right) | Non-null elements. TypePairing handles missing owners and orders owner before arguments and inputs before result. Compare unions by coverage both ways, wrapping a scalar only here. Parameters require identity, constructions identical definitions, tuples shape, functions equal purity and packs equivalent domains and ordered elements. Fall back to qualified name. |
| NormalizeBinding and NormalizeUnionBinding | IMistType Normalize(IMistType entity, object interner), IMistType NormalizeUnion(IUnionType union, object interner) | Visit arguments before owner and inputs before return. Normalize children before scanning a union in order. Keep the first equivalent member, dropping names on conflict. Re-intern changed shapes through the caller's pool. Named tuples wrap the new shape with borrowed labels. |
| NormalizeParts | IReadOnlyList<IMistType> NormalizeParts(IReadOnlyList<IMistType> parts, object interner) | Borrow the original until the first changed reference. Copy once then update only the private copy. Result lists handed to the pool are never edited again. |

## Bridge lifetime

* Construction/Types/CloneRenaming.cs holds a stateless facts adapter and a shared matcher.
  Remove it and the ICloneFacts interface in CloneMatcher.mist when Mist can walk scopes,
  distinguish concrete model classes and invoke the interner.
* Construction/Types/CloneMatcher.ProgramModelSeed.cs supplies the default twin until
  bootstrap uses the Mist compiler. The target build excludes it by suffix.

## Allocation probe

Apple arm64, Release .NET 10 harness over Debug assemblies. Measure the current thread
with GC.GetAllocatedBytesForCurrentThread over 100,000 calls after 10,000 warmups per
case. Reuse the argument array, entities, scope and interner. Pair<T,T> closes Repeated<T>.
At 5c766d5d0, bytes per call are 0 outside a clone, 704 for equal Int32 arguments,
424 for Int32 and String, and 1072 for a duplicate Int32 union followed by Int32.
The default twin measures 0, 168, 72 and 328 bytes respectively. Mist measures
0, 168, 72 and 368. For scalar coverage the seed uses a singleton collection
expression and Mist allocates a one-element List. Slots replace the
dictionary and indexed loops avoid a closure and LINQ enumerator. A successful
generic match still needs a closing list. A union scan needs a distinct list and
a scalar compared with a union gets a singleton list.

## Proof

CloneMatcherTests checks direct identity and scope refusals at Tier 1. At Tier 2 it
passes nested patterns through ScopeResolver.Construct and checks the interned
construction on either branch. It also checks the pool and reference identity across
changed pack, owner, signature and named tuple paths. CloneRenamingRepeatedBindingTests
covers union coverage in both directions and tuple label conflicts. NewtypeCloneTests
and NewtypeResolutionTests exercise clone bodies and their diagnostics.
