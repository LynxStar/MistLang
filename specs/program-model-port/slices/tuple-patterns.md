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
