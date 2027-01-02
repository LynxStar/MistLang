# Extension receiver order

[Port contract](../requirements.md) and [build design](../design.md), applied to
[extension lookup](../../extension-methods/requirements.md) requirements 11, 12 and 27.

After visibility, receiver inference and name filtering, rank the declared blocks.
Close the winning members and keep the remaining methods available for argument fallback.
At a use, compare the substituted receivers, then compare the patterns when both
receivers contain each other. Bound checking stays a fact asked only of a possible winner.
Ordinary overload selection consumes the surviving applicants and asks about rivals
among its ties. It retains responsibility for argument conversions and constraint trials.

## Mapping

`ExtensionOrder(IExtensionSite site)` borrows one ordered candidate view for one decision.
Each index denotes an occurrence in that view. The caller projects returned indices back to
the original applicants, blocks or property answers with their anchors and substitutions.
No view is attached to the model. Lists belong to the caller. Block and method identity
is by reference, namespaces and rendered signatures by ordinal value.

| Source | Mist signature on ExtensionOrder | Failure, evaluation and storage |
|---|---|---|
| Lookup MostSpecific, Beats, IsNarrower | `List<int> SpecificBlocks()` | Stable maxima. Missing receivers cannot dominate. Unknown loses to every known receiver. Try unsizing only after direct comparison fails. |
| Ranking Beats, IsInstance | `bool Beats(int candidate, int incumbent)` | Same block or missing pattern gives false. Apply each closing once per comparison. A bare parameter cannot win by strict containment. Failed unification is no instance. No pair list. |
| Ranking MostSpecific | `List<int> MostSpecific()` | Keep non-methods and incomparable entries. Scan until the first defeat per entry. |
| CloseAlike, InDifferentNamespaces, AreRivals, HasRival | `bool CloseAlike(int left, int right)`, `static bool InDifferentNamespaces(IExtensionBlock? left, IExtensionBlock? right)`, `bool AreRivals(int left, int right)`, `bool HasRival()` | Require mutual ordinary containment for a receiver tie. Search all pairs until a cross-namespace rival shares parameters. Unresolved signatures match nothing. |
| Lookup WithoutOutranked and fallback | `List<int> WithoutOutranked(bool fallbackOnly)` | Filter the primary list alone. Filter the combined list for fallback membership, keeping first occurrence priority for enclosing declarations. Compare conditions after parameters. |
| Lookup property tie | `List<int> Properties()` | Empty means miss, one means chosen. Keep all maxima on a conflicting import so the caller can build the depth-zero ambiguity. Otherwise retain the first answer. |

No source out parameters, yield iterators, records or record copies cross this path.
Dictionary TryGetValue calls are CLR interop. The local methodsOf projection still
materializes each group once, including the distinct remainder in source order.
Signature conditions stay a deferred sequence compared in the adapter. The index view
is synchronous and bounded by the input count. Pairwise searches take quadratic
comparisons at most, apart from the cost of individual facts such as first-position lookup.
No comparison emits diagnostics or changes an entity.

## Bridge and removal

Paths below are under `ProgramModel/Construction/Binding` in Source/Mist unless qualified.

* `ExtensionOrder.ProgramModelSeed.cs` mirrors `Source/Mist.ProgramModel/Construction/Binding/ExtensionOrder.mist` until bootstrap starts with Mist. Existing seed discovery excludes it on the selected build.
* `ExtensionSite.cs` adapts the interner, substitutions, signature facts and bound checker until those operations and entities are available directly to Mist.
* `ExtensionRanking.cs` retains generic caller projections and bound checking. Drop the projections when overload applicants and method groups move to Mist, and the constraint bridge when the checker moves.
* `ExtensionLookup.cs` retains discovery, specialization and result construction. Its index projections disappear when lookup and the concrete result types move.

## Materialization probe

Apple arm64, .NET 10 Release harness over Debug assemblies. After 10,000 warmups,
one million MostSpecific calls on two distinct methods of one block, checking count
and second method identity. Thread allocation and elapsed time include projecting
the survivors. Before the port this took 384 B and 129 ns per call.
The indexed seed took 456 B and 277 ns, and the Mist target took 480 B and 295 ns.
Both allocate a site, a comparison delegate and an intermediate index list before
projecting the result. The Mist target also captures the method delegate in a closure.
These are single-run measurements of this small case, not whole-compiler timings.

The direct namespace and admission decisions and the lookup fallback group are exercised
by ExtensionOrderTests (Tiers 1 and 2). ExtensionRankingTests, ExtensionAmbiguityTests,
ExtensionLessSpecificOverloadTests, ExtensionPropertyClosingTests and ExtensionLookupTests
exercise the consumers on both builds.
