# Synthetic Drop

[Port requirements](../requirements.md) and [build design](../design.md) apply from
`ProgramModelBuilder` through `DropSynthesis` to the field queries used by flow, purity and emission.
Drop semantics 10 and ownership v3 point 23 require answers about storage without binding a method.
Disposable interop 5 and 7 distinguish inherited disposal from a release owed by a holder.
The port preserves the existing direct projected disposal test and leaves projection and cleanup policy alone.

## Contracts

All entities are borrowed by reference. Each query owns its traversal state for the duration of the call.
There are no source out parameters, record results or record copies. The storage record stays with its provider.
Absence is optional or false. No query produces a diagnostic, changes an anchor or catches provider failures.

| Original path | Mist contract | Order, lifetime and cost |
|---|---|---|
| Run, WithNested iterator | DropHierarchy.Run(Standard.IEnumerable<IMistType> roots) | Consume once in preorder. Collect concrete declarations by identity before mutation. The list is bounded by reachable declarations. |
| MarkSubclassDrops, Depth | DropHierarchy.MarkSubclassDrops(IReadOnlyList<IConcreteType> types) | Index direct children by reference and bucket eligible bases by increasing depth, stable within each depth. Repeat while a flag changes. Only this construction pass writes flags. |
| Descendants iterator, CLR TryPop(out subclass) | bool DescendantReleases(IConcreteType type) | Fuse the consumer with a LIFO walk. Pop only while nonempty, skip completed identities and stop before expanding a match. One stack and seen set per search. |
| Synthesizes, SynthesizesInChain, Inherits | bool queries on IConcreteType in DropDecisions | Independent completed sets for base walks. Share only the active field recursion path, removing on return. An exception abandons the query. Structs inherit a declaration only. |
| ReleasesFields, InstanceStorage.Layout and Of iterators | bool ReleasesFields(IConcreteType type), lazy IDropFacts.Storage | Borrow slot types oldest first, stopping at the first release. Avoid materializing later fields or settling later properties. |
| HoldsDrops, Declares | bool queries on IConcreteType | Inspect modifiers and parameterless methods in place. Ask ownership only after discipline. |
| Droppable, Releases, InheritsDisposal, IsDisciplinedParameter | bool queries on IMistType | Array element first, then Result payloads in order, optional release or union alternatives, then concrete definition. Parameter and await checks follow a failed release. No copied model or cached answer. |

## Bridges and measurement

* Remove Construction/DropDecisions.ProgramModelSeed.cs and DropHierarchy.ProgramModelSeed.cs when the default build bootstraps from Mist.
* Remove Construction/DropSynthesis.cs and the IDropFacts boundary when callers, construction flags and the clone, ownership, storage, union and task providers are available directly in Mist.

On macOS arm64, Release probe over Debug net10.0 binaries, 2,000 warmups and 10,000 calls measured with
GC.GetAllocatedBytesForCurrentThread. Baseline 4f3d795c2 allocated 2,552 B per Run on a base with a nested
derived class declaring Drop (flag reset each call), and 712 B per Synthesizes on a linear class holding that derived type.
The seed twins allocate 1,632 B and 672 B respectively on those inputs. These figures cover two small graphs,
not a whole compilation. The hierarchy stores depth buckets once and searches descendants only on demand.

`DropSynthesisTests` covers disposal flags directly at Tier 1 and the release and propagation chains at Tier 2.
The selected assembly supplies both DropDecisions and DropHierarchy. The ordinary adapter has no alternate
implementation. FlowGraphs reads SynthesizesInChain and emission and purity use the same Droppable query.
