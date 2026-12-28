# MIST-4682 — From a receiver to a pattern read

The survey counted ten functions in four files following a value for three
rules. The rules now read one description in
[PatternReads](../../../Source/Mist/ProgramAnalysis/Content/PatternProjection.cs)
and [ReadonlyReceiverPath](../../../Source/Mist/ProgramAnalysis/Content/ReadonlyReceiverPath.cs).
The two recursive walks in the rules and the separate flow projection use
one traversal, `PatternReads.Project`. The two searches for a readonly
operand, one for the decision and one for the message, became one search.
The returned path retains the selected steps and whether they include a
view or call.

## How to follow a read

Start with `SourceUse.Tests()` for an `is` or a switch. Pass the pattern,
written scrutinee and rule's starting value to `Project`. The selector
receives a step and returns the value to use inside it. Each step retains
its model site. The tuple step distinguishes the declared position at the
matched width, its underlying storage and the written operand of the first
matching tuple literal. Only the narrowing of an operand flows into the
next conjunct. Alternatives and siblings each start from their parent.

A body walk already visits each child in diagnostic order. It can ask
`PatternReads.ReceiverOf` for the original receiver at that edge, then
`PatternAccess.AtSite` for the same member group and diagnostic anchor
that the projection exposes. A switch guard starts outside the pattern.
`PatternCalls` still decides demand, including discards, count and slice
calls.

| Reader | Facts used and decision retained |
| --- | --- |
| `PurityJudge.JudgePattern` | The projection replaces the recursion in `JudgePattern`, `JudgeElements` and `JudgeSubpattern`. Tests carry the input for unboxing. Members carry the holder type and selected field or demanded getter. Purity keeps distinct origins for the value and storage, including a struct in tuple storage, and judges refinements before members. |
| `ReadonlyConstrainedReceivers.ReadsOf` | The selector replaces `Reads`, `TupleReads`, `MemberOf` and `ElementOf`. It uses the matched type, declared part, stored reference and whether the part belongs to its holder. A nested struct field stays protected. A class reference can introduce its own constraint. |
| `ReadonlyLocalReceivers` | `PatternReceiver` moves to the shared child query, also used by `PackedInheritedBodies`. `MutableConstrainedReads` takes the projected access and its original site. `HeldBy` takes the selected receiver path. A direct readonly local or parameter takes precedence and can still protect the referenced object. |
| `FlowContent.Project` | The same steps supply the subjects and owners used for flow and emission. Flow continues to identify projected parts by declaration or position. |

## Decisions and limits

Readonly contexts requirements 12.3 and 14.9 distinguish the value of a
constrained type from everything reached through a readonly parameter.
A failed member supplies no getter and ends the direct receiver handoff.
Its child remains available for independent reads. The constraint rule
can still use a declared member type. Purity and flow visit type-test
refinements. Readonly checks retain their use-site scope.

No correction was requested or made. No reader was left on an independent
pattern traversal. Switch coverage still uses `PatternReading` to decide
what a pattern accepts. There are no changes to owner documents, diagnostic
text, samples or baselines.

## Verification

Four new Tier 2 cases in `PatternProjectionTests` use hand-built patterns
to check tuple storage and selected operands, recovery and source anchors,
and the two refinement policies. Existing Tier 1 receiver tests now query
the shared answers. No cases were removed or added at any other tier.
The focused run passed all 208 cases.

The .NET 10 CLI compared 125 sample projects, 293 staged programs,
39 staged facts programs and 13 architecture probes. The original build
used `6dbcf04bf`. The comparison build used `158886ae6` with the path
changes, before unused import cleanup and subsequent rebases. All 470
exit codes and stderr streams matched. So did 469 stdout streams,
including all 112,314 bytes of the `AllFeaturesV2` baseline. Under
`mist test`, all five `Testing` cases passed both times. Restore time
changed from 131 to 142 ms and test duration from 8 to 17 ms.

The same six standalone sample refusals remained under `mist run`.
Two libraries reported MIST0450 and built successfully with `mist build`.
Four projects with no entry point reported MIST0108.

No added field or settable property is assigned outside its declaration
or constructor. No tracked compiler field is thread-static, thread-local
or async-local. The emitter's `AsyncLocal` string names a generated type.

## For the owner

None.
