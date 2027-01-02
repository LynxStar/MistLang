# Operator selection

MIST-4912 covers declared unary and binary operators from binding and the owner-restricted
equality query from packed analysis. Standard library requirement 6 and method overloading
requirement 3 govern the choice. The [port design](../design.md) governs the two builds.

## Mapping

Each selection borrows the operands, optional constants, interner and optional required
definition for one call. Neither selection nor the adapters mutate the finished model.

| Source form | Contract and lifetime | Equality, failure and cost |
|---|---|---|
| `DeclaredOn`, `OperatorsOf`, `Constrained`, recursive `ConstraintsOf` iterators | C# lookup streams each occurrence to `void OperatorCandidates.Add(IOperatorCandidate candidate)` in operand order, including Result payloads, bases and constraints | Empty lookup adds nothing. No new discovery list. Constraint materialization for the two walks stays in lookup. |
| `ClosedOperator` record | Implements `IOperatorCandidate` on the original object. Exposes declaration, owner, closed parameters, constrained dispatch and nullable owner and declaration signatures | No wrapper or value comparison. The object retains its closing, result type and syntax through the declaration. |
| Filter, DistinctBy and Close | Add checks the optional owner definition by reference, then uses a set of (declaration, fully qualified owner name) before calling `IOperatorCandidate? IOperatorSite.Close(IOperatorCandidate candidate)` | First occurrence per construction. Failed inference or constraint removes that candidate. One set per selection. |
| `Infer(..., out _)` and the record copy in Close | Existing C# generic closing consumes inference, discards the auxiliary output and returns the optional candidate. No source out crosses the boundary | Non-generic returns the input. Generic success copies only closing, parameter types and result through the existing with expression. |
| Applies | `bool Applies(IOperatorCandidate candidate)` asks the site for implicit conversion, ordinary acceptance or integer fit by position | Left to right until refusal. Missing constants never fit. Intrinsics skip narrowing. Only applicable references enter the list. |
| Beats and elimination | `bool Beats(IOperatorCandidate left, IOperatorCandidate right)` uses ConversionOrder and the ordinary MoreSpecificSignature service | Compare all rivals until beaten, stop at a worse operand. Only identical targets permit signature preference. One ordered list of maxima, cleared and reused for an empty tie on success. A lone maximum needs no signature rendering. |
| Select tuple | `OperatorOutcome Decide()` returns a new object with Winner and Tied. C# projects back to the existing tuple. OperatorChoice stays with admissibility, with no copies here | One distinct pair of nullable canonical owner and declared signature strings selects the first. Otherwise return every maximum in order, copied as references into the typed result array. Empty means no match. |

## Transitional files

- `OperatorCandidates.ProgramModelSeed.cs` leaves when the bootstrap uses Mist directly.
- `OperatorSelection.cs` keeps the site adapter until lookup, inference inputs and conversions are available directly in Mist. Rendering stays with its callers' existing API.
- `Model/Members/ClosedOperator.cs` loses its contract projections when closed members and signature rendering move. The existing RankingRelations adapter follows the [ranking slice](overload-ranking.md).

## Measurement

A Release harness over Debug assemblies on Darwin arm64 (.NET 10) warms up 5,000
selections and measures 50,000 with Stopwatch and thread allocation counters. A class
declares one binary plus taking itself twice. Passing it twice discovers the same operator
twice. Passing an unrelated class second refuses the only candidate. Before the port these
cost 4,835 B / 5,844 ns and 7,888 B / 11,552 ns per call respectively. Timing varies with host load.

The initial seed measurement gave 2,816 B / 1,779 ns and 7,128 B / 7,505 ns respectively.
No lookup iterator became a list. The typed tie projection is linear in the number of maxima
on ambiguity and empty for both measured cases.

## Proof

`OperatorCandidateTests` checks selected assembly, owner identity and closing count on success
and failure. `OperatorSelectionDecisionTests` and `ClosedOperatorSelectionTests` cover choice
and closing. `ClosedOperatorBindingTests` checks the ordered unbeaten declarations on the
bound node. `OperatorBindingDecisionTests`, `PackedComparisonTests` and
`ClosedOperatorRefusalTests` cover composition, packed equality and refusal.
