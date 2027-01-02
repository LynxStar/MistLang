# As conversions and is tests

The [port requirements](../requirements.md) and [design](../design.md) apply to
the path from `ComparisonBinding.Relational` through `OperatorBinder.BindIs` and
`BindAs` to the bound `IsPatternExpression` and `AsExpression`. The behavior is
fixed by [the as operator](../../as-operator/requirements.md) requirements 2 to 5,
7 and 8, [pattern matching](../../pattern-matching/requirements.md) requirement 6
and [runtime-dependent values](../../runtime-dependent-values/requirements.md).
Explicit casts, the pattern binder, the conversion relation and the proof rules are
services this path asks.

There are no source out parameters, iterators or record copies. The two tuples and
the two LINQ queries on the path are restated below.

## Mapping

All entries are static. Syntax, types, patterns and bound expressions are borrowed
for one call and keep their identity. No helper stores one or uses it as a key.

| Source responsibility | Mist contract, order and failure |
| --- | --- |
| BindIs | `AsIsBinding.BindIs(IsExpressionRelationalNode node, IAsIsSteps steps): IFailureValue`. Bind the left operand under an absent target, which is restored before anything else is asked. Adjust a Result scrutinee, then bind the pattern with the scrutinee's failure. An absent pattern is unresolved. A pattern narrowed to the error type is an error only when the pattern or the scrutinee already failed, in that order. Every other pattern is a test typed Boolean, looked up last. |
| BindAs | `AsIsBinding.BindAs(AsExpressionRelationalNode node, IAsIsSteps steps, IAsConversionFacts facts): IFailureValue`. Bind the operand as above, then resolve the target even when the operand failed, so that both report. An error on either side gives an error with no further report. An unrelated pair reports MIST0403 once on the `as` node. Identity and widening answer the bare target. The other kinds lift it to an optional first, and only an extraction then binds the target's refinement again. |
| Classify, a tuple | `AsConversions.Classify(IMistType source, IMistType target, IAsConversionFacts facts): AsClassification`, a readonly value of an optional `AsConversionKind` and an optional constituent. Identity, widening, extraction from a union that is no optional, then narrowing. Narrowing asks for erased qualification first, then `unknown`, reverse containment and a refinement closing. Each question is asked only when the stronger ones declined. Absent means no relationship. |
| HoldingConstituent, a LINQ query | `HoldingConstituent(IUnionType, IMistType, IAsConversionFacts): IMistType?`. Keep the matched constituent unless the target only widens into it. Then take the first in union order that holds the target as itself, or none, which leaves the pair to narrowing. |
| TestsRefinementClosing, a LINQ query | `TestsClosing(IMistType, IMistType, IAsConversionFacts): bool`. The same member definition by reference, the same enclosing closing by reference or identity, a refinement among the held arguments, and equal argument and parameter counts. Then every slot in declaration order, stopping at the first that cannot match. |
| DisjointSlots | `SlotMayMatch` and `Disjoint`. A dependent slot that is no pack may match unless its values are disjoint, and always may under an abstract. Two lifted values compare by value equality. Otherwise the intervals of both refinements must meet, and the tested one is read only when the held one is known. Every other slot needs reference or conversion identity. |

`AsConversionKind` moves to Mist with the values and order it had. Its seed twin has
a byte underneath, as Mist gives the enum.

`OperatorBinder.AsFinding` and `OperatorBinder.Classify` keep their signatures. The
refusal no longer classifies the pair a second time to find its descriptor.

## Bridges

* Remove `AsIsBinding.ProgramModelSeed.cs`, `AsConversions.ProgramModelSeed.cs` and
  `AsConversionKind.ProgramModelSeed.cs` when the default compiler bootstraps from
  Mist.
* Remove the entry points in `OperatorBinder.Conversions.cs` when the comparison
  steps and the tests call the Mist helpers directly.
* Remove `AsIsSteps` when Mist can push a target frame with guaranteed restoration,
  call the operand, Result and pattern binders, the type resolver and the diagnostic
  bag, and construct the bound nodes. It holds the slot captures of the one target it
  resolved and hands them to the one node it makes.
* Remove `AsConversionFacts` and `SlotAdmission` when the conversion relation, the
  refinement facts and the lifted, refined and unknown types are Mist's.

## Allocation and proof

A Debug build on macOS arm64 with .NET 10 bound pre-parsed syntax through
`ExpressionBinder.BindExpression`, 2,000 warm-up calls and then 10,000 calls measured
with `GC.GetAllocatedBytesForCurrentThread`. Bytes per call include the operand and
every bound node. The base is `50897df8e`. `choice` is `int | string`, `held` is
`Small | string`, `box` is `unknown` and `Small` is `int < 10`.

| Input | C# base | Seed twin | Mist-backed base | Mist helper |
| --- | ---: | ---: | ---: | ---: |
| `integer as int` | 664 | 704 | 664 | 704 |
| `dog as Animal` | 1,934 | 1,974 | 1,934 | 1,974 |
| `choice as int` | 2,064 | 2,080 | 2,112 | 2,128 |
| `held as Small` | 5,214 | 5,230 | 5,950 | 5,966 |
| `box as int` | 864 | 904 | 912 | 952 |
| `animal as Dog` | 2,630 | 2,670 | 2,678 | 2,718 |
| `integer as string` | 6,693 | 5,733 | 7,885 | 6,925 |
| `choice is int` | 1,336 | 1,376 | 1,336 | 1,376 |
| `integer is string` | 1,144 | 1,184 | 1,144 | 1,184 |
| `choice is Small` | 7,364 | 7,404 | 9,964 | 10,004 |

An accepted input costs 16 to 40 bytes more, for the steps object. A refused
conversion costs about 900 bytes less, since it is classified once. The bound shape,
the constituent and the diagnostics of each input were the same on all four builds.

`AsIsBindingTests` carries a tier on each test. At Tier 1 it checks the selected
assembly, the order of every step and every relation, and the closings that differ in
enclosing type, definition, argument count or literal, or whose dependent slot is a
pack. At Tier 2 it checks the restored target, the exact refusal and the refinement of
an extraction through the real binder. A bare `new()` operand under a pushed class
proves there that the operand never sees the enclosing target.
`AsConversionClassificationTests` checks the real relations. Its union of `long` and an
abstract that `int` declares matches `long` first, so it reaches the constituent that
holds the target. `ClosingAsDecisionTests` checks overlapping and disjoint intervals
and the abstract exception. `NewtypeConversionBindingTests`, `SlotReadBindingTests` and
`PatternFailureRecoveryTests` cover clones, captures and failed patterns. All of them
run on both builds.
