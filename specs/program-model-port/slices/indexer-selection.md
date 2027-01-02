# Indexer and list pattern selection

[Ranges and indices](../../ranges-and-indices/requirements.md) requirements 8 to 10 decide what an element
access reads, and 20 and 21 what a list pattern reads. Both start from the indexers a receiver reaches.
The [port contract](../requirements.md) and [build design](../design.md) govern the two builds.
`Indexability` keeps its signatures. Flag literal retries stay in `IndexBinder`, list pattern binding in `PatternBinder`.

## Mapping

Each row borrows the entities, the interner and the adapter for one synchronous call. Nothing is retained
by the finished model except the selected declaration and its path, and no helper reports a diagnostic.

| Source in Indexability | Mist signature | Identity, failure and lifetime | Evaluation and storage |
|---|---|---|---|
| `Reachable` and its queue, `Bases` iterator | `static List<ReachedIndexer> IndexerWalk.Reach(IMistType receiver, bool projected, IIndexerSite site)` | Parameters and definitions are visited by reference. Another kind of type reaches nothing. The caller owns the list. | Eager before and after. Breadth first: constraints in written order, or the base and then the abstracts. Each constructed edge copies the path once. The base list streams without a list. |
| The `(Indexer, Path)` tuples | `readonly struct ReachedIndexer` with `Indexer` and `Path` | Not compared. The path may escape into the answer. | Stored inline in the list. |
| `member.IndexersList`, `ProjectedRangeIndexer` | `IReadOnlyList<IIndexer> IIndexerSite.Declared(IMemberType member)`, `IIndexer? IIndexerSite.Projected(IMemberType member)` | `IMemberType.Indexers` already ends with the projected range, so the walk does not read it. | Projection is asked of the receiver and its constraints, never of a base. |
| `IsFurtherClosing` and its local `closing` | `bool IsFurther(IMemberType member, IReadOnlyList<IConstructedType> path, List<IReadOnlyList<IConstructedType>> earlier)` | Only a generic abstract met once on its own path, under a context no earlier path gave. This ends cycles. | The new construction is closed once and only when there is an earlier path to compare, not once per earlier path. |
| `Signature` comparison on a revisit | `List<ReachedIndexer> Further(IReadOnlyList<IIndexer> declared, IReadOnlyList<IConstructedType> path)` | Two absent signatures are equal. | Compared with what was found before this visit. The new signature is rendered once per indexer. |
| `Available` and `RemoveAll` | `static bool IndexerWalk.Available(IConditionalRead? read)` | An absent condition is available. | Runs after the walk, so a refused read still counts as found. The facts are lazy and asked in the old order. `ConformanceAnalyzer` uses the same decision. |
| `Distinct` in `Indexers`, `TryAdd` in `Paths` | `static List<IIndexer> Distinct(List<ReachedIndexer> reached)`, `static List<ReachedIndexer> Constructed(List<ReachedIndexer> reached)` | By reference, first occurrence. `Constructed` drops empty paths before it picks the first. | One set and one list. C# projects the typed list and dictionary. |
| `SeveralClosings` | `static List<ReachedIndexer> Several(IReadOnlyList<IIndexer> indexers, List<ReachedIndexer> reached)` | Only indexers the caller passed. Groups in order of first occurrence. | No grouping when nothing repeats. |
| `Select`, `SelectAmong` | `IndexerDecision IndexerSelection.Decide(List<ReachedIndexer> closings)` over `IIndexerOverloads` | Returns the declaration and path of the winning copy. An absent or ambiguous choice comes back unchanged. | The overload service runs for the written argument, then at most once more: for the projected ranges, or for a position in place of an Index. |
| The record copies of `CallForm` and `ArgumentMatch` | `IndexerDecision.Declaration` names the parameters. The copy stays in C#. | `OriginalSlot` and the conversion targets are kept. | Copied only for a collection form of a closed copy. |
| `SelectPosition` | `static ReachedIndexer? IndexerSelection.Position(List<ReachedIndexer> reached, IPositionSite site)` | Absent when no readable instance indexer takes one Index or int. | Stops at the first Index, else the first int. The winner's closing is built once more for the answer. |
| `Count`, `CountNames` | `static PropertyResult? IndexerSelection.Count(ICountSite site)` | The lookup result object itself. | `Count` is looked up only when `Length` is refused. |
| `Written` iterator, `SoleParameterType` | `static IMistType? IndexerSelection.SoleParameter(List<ReachedIndexer> reached, func<ReachedIndexer, IMistType> written)` | Types by reference. Absent for none or for two that differ. | Still closes one parameter at a time and stops at the second type. |
| `Unwrapped` | `static IMistType IndexerWalk.Unwrapped(IMistType written)` | Returns the alias target or refinement base itself. | A loop in place of recursion. |

There are no source out parameters on this path. The dictionary lookup is CLR interop.

Array elements, slice result types, conversion tests (`Takes`) and closure recording answer after the choice
and stay C#. `MemberAccess.Admits`, `OverloadResolution`, `TypeSubstitution`, `ContextKeys` and `OverloadSignature`
are the existing services behind the adapters.
