# Tuple pattern selection

[Port contract](../requirements.md) and [build design](../design.md). The path starts at
`PatternBinder.BindTuplePattern` after optional lifting and dispatch. It ends at construction
of a positional `TuplePattern`. Fixed widths, named type tests and statement deconstruction
stay with their existing callers.

## Mapping

There are no source `out` parameters, iterator methods, record definitions or record copies
in the three helpers. The LINQ chains below already terminate eagerly. The refinement
service's `Requirement` record and its value algebra remain private to that service.

| C# operation | Mist contract | Ownership, identity and failure | Evaluation and cost |
|---|---|---|---|
| BindCorrelatedTuple, OfType/Where/ToList | `TuplePatternPlan? Correlate(IUnionType input, int width, IMistType error, ITuplePatternSteps steps)` | One call owns the candidate list. Borrow matching tuples in input order. Null stops on absent binding. A completed plan holds the sole original constituent or absence and the narrowed type (input on zero or many). No result equality. | Scan once for arity. Compact survivors in place after each bind, consulting MayMatch left to right. One result object on completion. |
| Select/ToList and Select(Unrefined)/Distinct/ToList | `IMistType Flow(List<ITupleType> candidates, int index, IMistType error, ITuplePatternSteps steps)` | Zero gives error, one preserves even a refinement. Multiple equal bases give the first base using default type equality. Otherwise intern all original column types in order. | At most one column list per position, bounded by surviving count. Compare with the first base instead of allocating a distinct set and list. |
| BindOverOpenPack | `IReadOnlyList<IMistType>? OpenPack(int width, Func<int, IMistType> elementAt, ITuplePatternSteps steps)` | Return the ordered list of borrowed indexed pack entities for tuple interning. Null stops immediately without interning. | One list of written width. Fetch each element immediately before its bind, never look ahead or refuse an open width. |
| Recursive call and value domain | `ITuplePatternSteps` with `bool BindElement(int index, IMistType type)`, `bool MayMatch(int index, IMistType type)`, `IMistType Unrefined(IMistType type)`, `IMistType Union(IReadOnlyList<IMistType> types)` | One adapter per pattern borrows syntax, contexts and interner. It keeps the actual bound elements, including failed ones. False from BindElement means no pattern. Unknown admission keeps the candidate. | Bind once per visited node with original permission and scrutinee failure. MayMatch reads that same element. No syntax lookup or entity copies. |

## Bridge lifetime

* `Construction/Binding/TuplePatternPlan.ProgramModelSeed.cs` supplies the default twin until
  bootstrap starts from Mist. The selected build excludes it.
* `Expressions/PatternBinder.Correlation.cs` and `Expressions/PatternBinder.Packs.cs` keep
  recursive binding, interning and final nodes until the binder and model entities move.
  They retain the original syntax, input or pack, and aggregate scrutinee and child failure.
  NarrowedPack serves the separate named type test using PackTypePositions.
* `Construction/Binding/TupleCorrelation.cs` retains the value-domain call until refinements
  are available in Mist. No predicates or domain records cross the boundary.

## Cost and proof

On macOS arm64, a Release .NET 10 harness called the selected Mist assembly 500,000
times per operation after 50,000 warmups. It reused the inputs, delegate and stub steps,
accepted every element and measured elapsed time and current-thread allocations.
These figures cover materialization and traversal only. They exclude recursive binding,
value analysis, interning and final model construction. Timing varies with host load.

| Input | Time per call | Allocated per call |
|---|---:|---:|
| Two pairs retained, common first column and mixed second column | 374.3 ns | 296 B |
| Two open pack positions | 34.1 ns | 72 B |

`TuplePatternPlanTests` checks the selected assembly and immediate stop on missing
elements at Tier 1. Tier 2 exercises successive refinement filters, arity exclusion,
zero and multiple survivors, syntax and constituent identity, and recovery over both
inputs. Existing tuple, pack and failure tests cover the surrounding binder.
`ProgramModelTargetTests` covers the shared target seam. The `TupleShapes` sample
exercises both paths in AllFeaturesV2. In a separate CLI comparison against the
pre-port compiler, both builds emitted identical files and printed identical lines.
Replacing the first switch arm with `(_, var label) => "ambiguous"` retained MIST0481
at the tuple's opening parenthesis.
