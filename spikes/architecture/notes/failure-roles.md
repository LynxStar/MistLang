# MIST-4697  Failure roles on bound operations

At `911735199`, three switches selected expressions by kind. Counting
the default in each, `PriorFailure.Of` had 25 arms,
`FailureDependency.Inputs` had 33 and `NeedsAnalysis` had seven. The
first two shared 20 expression kinds. One switch, in
[BoundFailureView](../../../Source/Mist/ProgramModel/Construction/Binding/BoundFailureView.cs),
now reads all 36 distinct kinds and a default. `OperationFailure`, in
[FailureProvenance](../../../Source/Mist.ProgramModel/Construction/Binding/FailureProvenance.mist),
describes each operation from that reading. None of the three readers
selects by expression kind.

The description records two independent facts about the operation
itself, `Reported` and `Pending`, and an ordered list of inputs.
A failed initializer target belongs to the construction. An error
expression with a deferred diagnostic or an unresolved closing still
needs a decision. Local reads take their reported status from the
local and retain the initializer for analysis.

| Input role | Can explain a prior failure | Visited for analysis | Example |
| --- | --- | --- | --- |
| `PriorAndAnalysis` | Yes | Yes | A binary operand |
| `PriorOnly` | Yes | No | The slot of a replace or the source of a repeated spread read |
| `AnalysisOnly` | No | Yes | The right operand of coalescing |
| `ThroughResultSlot` | Only if the result contains an error slot | Yes | The left operand of coalescing |
| `Independent` | No | No | The replacement stored after reading the old value |

## Readers

- `PriorFailure.Of` accepts a reported operation or a prior failure on
  an eligible input. It uses the existing recursive type-slot check for
  `ThroughResultSlot`. Rejected newtypes and failed storage declarations
  still supply positive evidence.
- `FailureDependency.NeedsAnalysis` checks the operation's pending
  decision and follows analysis inputs. The operator, member and index
  binders still use this answer to decide when to defer.
- `FailureDependency.Inputs` supplies the same analysis inputs to
  `ExpressionFailures.Of` and `Resolve`, `AbstractDefaultCallAnalyzer`
  and `AnonymousTypeArgumentAnalyzer`. Empty spreads stay interleaved
  with arguments. Switch guards precede their results in analysis
  order. The prior check only asks whether any of them failed.
- `OverloadFailure.Retain` still checks for a prior report across all
  retained expressions before checking for a pending decision. Otherwise
  it reports immediately.

No language correction or new probe program was needed. Analysis still
owns actual refusals and replay of fallbacks. This preserves the existing
choice of dependencies, including the absence of both replace operands
from the analysis walk.

## Tests and state

Six new Tier 1 cases pair prior and pending decisions on coalescing,
replace and repeated spread reads. Two new Tier 2 cases exercise
overload retention with a pending operator and either a reported or an
unfinished operand. No tests were removed or moved between tiers.

No new field or settable property is assigned after initialization.
The description is computed from the bound expression when read.
No tracked compiler field uses thread-static, thread-local or async-local
state. The match in `TreeBuilder.Contexts.cs` names an emitted type.
No owner document, sample baseline or Storm source changed.

## Verification

All eight new cases passed against the original compiler and again
in a 585-case focused run with the shared description. The first
full ledger run passed 29,164 tests. The solution build had zero
warnings and errors, and the format check was clean.

The built .NET 10 CLI gave identical exit status, stdout and stderr
for all 472 projects on `911735199` with and without the binder change.

| Projects | Count | Exit statuses on both builds |
| --- | ---: | --- |
| Samples | 125 | 118 succeeded, three libraries reported MIST0450 and four projects without an entry point reported MIST0108 |
| Staged programs | 293 | 250 exited 0, 41 exited 1, one exited 7 and one exited 134 |
| Staged facts | 39 | 14 exited 0 and 25 exited 1 |
| Architecture programs | 15 | Five exited 0 and ten exited 1 |

Both `AllFeaturesV2` runs matched the 112,314-byte baseline with
empty stderr. All three libraries also built with no output. Both
`mist test` runs on `Testing` passed five cases. Only restore time
(113 and 95 ms) and test duration (9 and 8 ms) differed.

On base `409b4a060`, all 16 architecture probes matched again
with and without the refactor. Six exited 0 and ten exited 1.
This includes the concurrent context correction, for which
`PureQualifiedSlotContext` now succeeds and the new
`PureQualifiedSlotContextMismatch` fails on both builds.
The two comparisons cover 473 distinct projects.

## For the owner

None.
