# Common type inference

This slice implements array-literals requirement 5, switch-expressions requirement 5 and
first-class-functions requirement 6. The public binder entry points remain
`CommonTypeInference.Infer` and `Disagreement`; their shared adapter calls `CommonTypeDecision`
in the selected assembly. Conversion classification and MIST-4887 inference bounds are unchanged.

## Helper mapping before implementation

| Source helper or form | Concrete Mist signature | Ownership, lifetime and equality | Failure and evaluation | Allocation |
|---|---|---|---|---|
| `Infer(values, wellKnown, interner)` | `IMistType? CommonTypeDecision.Infer(ICommonTypeContext context)` | Context borrows expressions, interner and primitive resolver for one call; all returned types are the original entities | Positive prior failures are filtered before error detection; no sound input or an unfinished error returns the error singleton; no unique minimum returns absence | Sound indices, normalized sources, candidates, FIFO queue and applicable list are call-local |
| Queue `TryDequeue(out candidate)` | `Count > 0` followed by CLR `Dequeue()` | Queue owns references, never model entities | Single-owner FIFO makes the count check and dequeue equivalent; normalize before identity deduplication; expand each distinct candidate once | Queue bounded by sources, declared targets and outgoing edges of distinct candidates |
| `DeclaredOn` iterator | `IReadOnlyList<CommonTypeTarget> ICommonTypeContext.DeclaredOn(IMistType source)` | Adapter owns a call-local ordered snapshot; each readonly target struct borrows the result type | Mist filters `IsImplicit`; declared results seed the queue only for original normalized sources, never for discovered candidates | Eager materialization of the finite declarations returned by the existing conversion fact |
| `Wider` iterator | `void CommonTypeDecision.EnqueueWider(IMistType candidate, Queue<IMistType> pending, ICommonTypeContext context)` | Constraints and refined bases are read through existing contracts; references are enqueued unchanged | Type constraints, refined base, enum underlying type, otherwise nominal bases, in that priority order | No intermediate list for constraints or refined/enum bases |
| `ConversionRelation.Bases` iterator | `IReadOnlyList<IMistType> ICommonTypeContext.Bases(IMistType source)` | Adapter owns an ordered snapshot of borrowed base entities | Substitution and conformance remain existing facts; Mist decides when to request them | Eager list bounded by direct nominal bases/conformances |
| Numeric expansion | `PrimitiveCount`, `WidensNumerically(source, index)`, `Primitive(index)` on the context | Primitive descriptors stay in C#; resolver borrows the existing interner | Mist checks each descriptor and requests the resolved type only for a widening edge | No materialized primitive list |
| `Same`, `Applicable`, `Precedes`, candidate selection | Private methods on `CommonTypeDecision` | Reference fast path precedes structural identity; no type copying | Unique unbeaten candidate under the existing partial order; equivalent, incomparable and cyclic candidates keep their previous outcomes | Applicable list; selection scans it without allocating a best list |
| Tuple literal fallback | `IsTupleLiteral(index)` and `AcceptsTuple(index, target)` on the context | Original expression, source anchor and interner are borrowed | Mist invokes fallback only when ordinary applicability is empty and at least one tuple literal exists; adapter refuses fallback without an interner | No tuple wrappers |
| `Disagreement` tuple | `CommonTypeDisagreement? CommonTypeDecision.Disagreement(ICommonTypeContext context)` | Readonly struct holding the first two distinct sound original types | Filters positive prior failures, skips identity duplicates, preserves input order; absence on invalid direct calls; the adapter unwraps it or throws `InvalidOperationException` | No sound list; no record equality or copies |

There are no source `out` parameters, iterator bodies or record copies in the exported helper.
The CLR queue's `out` is replaced by a count check and dequeue on the call-local queue. Finished model state is never mutated. Only the call-local queue
and lists change. The adapter exposes facts, not an alternate implementation of the decisions.

## Transitional files

| File | Removal condition |
|---|---|
| `Source/Mist/ProgramModel/Construction/Binding/CommonTypeDecision.ProgramModelSeed.cs` | The default compiler bootstraps from Mist; glob discovery already excludes this twin from the Mist build |
| `Source/Mist/ProgramModel/Construction/Binding/CommonTypeInference.cs` | Expressions, interner, conversion facts and primitive descriptors can be consumed directly by Mist |
| Existing `tools/program-model-target/Contracts` bridge | Model contracts are authored in Mist |

The Mist implementation is `Source/Mist.ProgramModel/Construction/Binding/CommonTypeDecision.mist`.
Neither the caller nor the adapter has a C# fallback. Existing typed model contracts remain stable.

## Verification and materialization cost

Direct decision tests use stub facts at Tier 1. Existing common-type decision and constraint tests
cover real conversion facts; Tier 2 binding tests exercise the array, switch and lambda consumers.
The assembly-selection probe and existing integration coverage run with both selected targets.
Measurements on macOS arm64, .NET 10 runtime with SDK 11.0.101, Release harness against Debug
compiler assemblies: 10,000 warm-up calls, then 100,000 calls on the current thread, with
`GC.GetAllocatedBytesForCurrentThread` and `Stopwatch`. Each result is fully enumerated. The
nominal probe has one direct base; the declaration probe has two implicit operators and a base
with none. Both before/after paths use the same existing conversion facts and borrowed entities.

| Operation | Iterator | Adapter snapshot | Increment |
|---|---|---|---|
| One nominal base | 226 ns, 376 B | 394 ns, 504 B | 168 ns, 128 B |
| Two declared conversions | 467 ns, 592 B | 794 ns, 792 B | 327 ns, 200 B |

Timing is illustrative: other isolated compiler work runs on the same host. Allocation counts
are per complete call, including the existing substitution/iterator costs. Materialization adds
one list and backing storage, plus the declaration projection's iterator. The snapshots live
only until their one enumeration finishes. Their lengths are bounded by declarations and direct
bases, not the transitive candidate closure. Constraints, refined bases, enum underlyings and
primitive descriptors do not need snapshots. This does not claim whole-compiler performance.

The generic bounds port, shared fixtures, build discovery, aggregate and baselines stay unchanged.
Full dual-build outcomes and exact checkpoints are supplied in the Carbonek Session report.
