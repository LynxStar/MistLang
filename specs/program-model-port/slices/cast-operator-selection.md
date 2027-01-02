# Cast operator selection

[Cast operators](../../cast-operators/requirements.md) requirements 7 and 8 decide which conversion function an
invisible conversion or a written cast calls, and [packed types](../../packed-types/requirements.md) requirement 11
when a declared conversion owns the packed numeric route. The [port contract](../requirements.md) and
[build design](../design.md) govern the two builds. `CastOperatorSelection` keeps its signatures.

## Mapping

Every call borrows the types, the interner, the constant and the tuple literal until it returns. Nothing is retained
or reported here, and no helper changes the model. `ICastSite` answers type facts, and `ICastTuple` those of a tuple
literal. It is absent for any other operand.

| Source in `CastOperatorSelection` | Mist signature | Identity, failure and lifetime | Evaluation and storage |
|---|---|---|---|
| `ConversionFunction` record | `ICastCandidate` with `Declared`, `Parameter` and `Result`, on the original object | No wrapper and no copy. `Closing` stays on the record, so the caller gets the function that lookup made. | None |
| `ConversionRelation.DeclaredOn` iterator | `Standard.IEnumerable<ICastCandidate> ICastSite.DeclaredOn(IMistType owner)` | The walk over a type and its bases stays in lookup, which other rules share. | Still streamed. A search that ends early reads no further base and no second owner. |
| `Reaching`: `Concat`, `DistinctBy`, `Where` | `List<ICastCandidate> Reaching(from, to, site, implicitOnly, intrinsicOnly)` | Source before target. The first of each operator, qualified parameter name and qualified result name. The operator is compared by reference. | A candidate is marked seen before it is judged, as before. One set and one list. |
| `IsLossless` | `static bool IsLossless(IMistType from, IMistType to, ICastSite site)` | A free step, or one intrinsic implicit conversion between free steps | Source, then target. Stops at the first. |
| `Best` | `static List<ICastCandidate> Explicit(IMistType from, IMistType to, ICastSite site, ICastTuple? tuple)` | Empty when the conversion is free or nothing reaches. A lone candidate is not judged, except between a packed type and an integer. | The free test takes the types as written and comes before normalization. |
| `Implicit` | `static List<ICastCandidate> Implicit(IMistType from, IMistType to, bool intrinsicOnly, ICastSite site, ICastTuple? tuple)` | Empty when the conversion is free or the constant fits. Every candidate is judged. | Lossless step, constant, then tuple |
| `ReachesAsArgument` | `static bool ReachesAsArgument(IMistType from, IMistType parameter, ICastSite site)` | The nested implicit conversion never sees the tuple literal. | Implicit type conversion, constant, then declared conversion |
| `Ranked` | `List<ICastCandidate> Ranked(from, to, applicable, site, tuple)` | An exact result first. Several left are a tie, in the order found. | Each candidate meets the others until one beats it. `ConversionOrder` ranks, or the tuple literal with its lambda trials. |
| `HasImplicitTupleParameter` | `static bool HasImplicitParameter(IMistType target, ICastSite site, func<IMistType, bool> admits)` | The arity test stays with the tuple service. | Stops at the first parameter admitted |
| `LosslessTupleTarget` | Stays C#, and asks `IsLossless` for each element | Returns the target or the union constituent itself | The tuple service walks the slots. |

There are no source `out` parameters and no record copies on this path. An absent interner stays inside the site, whose
facts already accept one. A constant is an `Int128`, which the site keeps and only tests for fit.

Classification, constants, packed storage, tuple targets, lambda trials and `RankingRelations` are existing services.
`OperatorBinder.Cast`, `ImplicitConversions`, `LiteralBinder` and the other callers are unchanged.

## Bridge and removal

Paths are under `Source/Mist/ProgramModel`.

* `Construction/Binding/CastCandidates.ProgramModelSeed.cs` leaves when the default build starts from a Mist compiler.
* `CastSite` in `Construction/Binding/CastOperatorSelection.cs` leaves when the classifier, constants and packed storage
  are Mist's, and `CastTuple` when tuple targets and lambda trials are.
* The list projection there leaves when the callers read `ICastCandidate`.
* The contract on `Model/Members/ConversionFunction.cs` leaves when conversion functions are Mist's.

## Cost

Apple arm64, .NET 10, a warmed harness over the Debug assemblies, best of five runs of 50,000 calls on a loaded
machine. Allocation is exact and the times are indicative. The seed twin and the Mist slice allocate the same.

| Call | Before | After | Seed build, before and after | Mist build, before and after |
|---|---|---|---|---|
| Implicit, free | 264 B | 280 B | 1,067 ns, 751 ns | 974 ns, 806 ns |
| Implicit, no operator | 2,152 B | 1,632 B | 1,371 ns, 1,276 ns | 1,607 ns, 1,204 ns |
| Implicit, one operator | 3,056 B | 2,208 B | 1,914 ns, 1,800 ns | 1,997 ns, 2,022 ns |
| Explicit, one operator | 2,352 B | 1,896 B | 1,398 ns, 1,355 ns | 1,580 ns, 1,553 ns |
| Explicit, a constant and three operators | 12,920 B | 11,304 B | 11,801 ns, 11,753 ns | 13,196 ns, 12,697 ns |

A free conversion pays for the site and an empty list.

## Proof

`CastCandidateTests` checks the selected assembly and each decision at Tier 1: order and duplicates, the filters, early
exits, the packed exception, every route to a parameter, the exact result, ties, tuple ranking, lossless steps and an
absent interner. `CastSelectionTests`, `PackedCastSelectionTests`, `TupleConversionOperatorTests`,
`ImplicitConversionSelectionTests` and `ConversionClosingTests` cover the real services and the consumers. All of them
run on both builds.
