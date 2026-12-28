# MIST-4664  Value destinations

## What is shared

At `b07769329`, five positions appeared in both the 20 cases of
`ValueTargets.Of` and the eight cases of the first switch in `ClosingSites.Of`.
Those switches now have 15 and three cases respectively. Both read the same
five positions from [ValueDestination](../../../Source/Mist/ProgramAnalysis/Content/ValueDestination.cs).
The two copies of `ResultTarget` became one. It reads the bound function
result, unwraps one task result for an async lambda when available and
omits void.

Two walks paired field and property initializers and property and indexer
expression getters with their types. One member selector now supplies all
four positions, including the property getter used by extension blocks.
A default value carries the field site and the type after substitution.

## Reading a destination

For a containing node, enumerate `ValueDestination.Of(node)`. Each row
pairs `Value` with its unadjusted `Type`, `Kind` and optional
`DeclarationSite`. Match the value by reference. A switch yields its arms
in order, a coalescing expression only its right operand, and an array
literal its elements. A lambda yields its expression result. A with-block
yields its value only when its key type differs by reference.

Use `ValueDestination.DeclaredBy(member)` for all of a member's values or
`ValueDestination.ForRoot(root)` for a particular source body. The latter
matches the exact expression, excludes setters and uses `SourceRoot.StoredType`
for default overrides. For proof work that needs the effective obligation
after inference and tuple handling, use `ClosingSites.TargetOf(value)` on
the analysis's existing sites.

| Reader | What it keeps |
| --- | --- |
| `ValueTargets.Of`, `Declared`, `Getters` | Conversion checks use the value node for diagnostics. Only array entries go through `BorrowedElements.EntryTarget`. Extension blocks select getters only. |
| `AssignabilityAnalyzer`, `TupleRefinementSites`, `RefStructMembers` | Continue to read the conversion view through `ValueTargets`. |
| `ClosingSites.Of` | Keeps the declared element type. Switch arms use `PlainEntry.Arm`, default overrides use `Conversion` and other refinement positions use `Factory`. With-blocks get a slot meeting without an extra refinement check. |
| `ClosingSites.FindTupleMeetings` | Uses `ValueDestination.Ambient` even for an identical key type, since tuple elements can still have obligations. |
| `IndexTarget.HoldsAPartToMore` | This caller of the former proof helper checks the same three positions as before. Only switches, target-typed arrays and expression lambdas participate. It tests implicit conversion to the unadjusted type. |

## Limits

There are no language corrections in this change. Slot captures,
creator and receiver associations, and tuple matching remain with proofs.
`MetByBinding` still removes operands that would otherwise have to prove
the open parameter again. Conversion-only sites such as argument pairing
and constructor chains stay in `ValueTargets`. A default binding with no
value still has a conversion check. Union member selection is separate
from describing the destination.

No fields or settable properties were added that are assigned outside
construction. The new record is a readonly value. No thread-static,
thread-local or async-local compiler field was found. The emitter names
`AsyncLocal` when constructing a type for generated user code.

## Verification

Two Tier 1 cases check property root identity and with-block key selection.
Two Tier 2 cases check the borrowed element type and exclusion of a
coalescing operand after inference. No tests were removed or moved.

The focused ledger run passed all 168 tests, including all 30
`RefusalIsAtTheValueForEveryKindOfSlot` cases and all nine
`ClosingSiteValuePositionTests`. The full suite before rebasing passed
29,375 tests with no skips. The solution built with zero warnings and
errors under .NET SDK 10.0.113 and the format check passed.

The built CLI ran each executable and built each library at background
priority with the same working and output paths cleared between runs.
All 461 exit statuses, stdout streams and stderr streams matched byte for
byte. The first three rows compare the change against `b07769329`.
The last row compares the same change against `ec95c039d`, where the
four new architecture programs were available.

| Projects | Count | Exit 0 | Exit 1 | Other exits |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Backend programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Backend facts programs | 39 | 14 | 25 | |
| Architecture programs | 4 | 1 | 3 | |

`AllFeaturesV2` had empty stderr and matched all 112,314 bytes of the
unchanged baseline. The four standalone samples without an entry point
kept MIST0108. Separately, `mist test` passed all five `Testing` cases on
each build. Its external runner printed different restore and test times
(144 and 15 ms before, 146 and 11 ms after). Those were the only changes
in that additional command's output.

## For the owner

No open questions.
