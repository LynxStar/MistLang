# MIST-4690 — Proof requests at flow steps

At `911735199`, a 17-arm filter and a 19-arm judgment switch both
identified proof sites. The filter also walked stores, flattened arguments
and nested graphs. There are now zero filter arms. One
[`Requests`](../../../Source/Mist/ProgramAnalysis/Rules/RefinementAnalyzer.Requests.cs)
switch has 16 arms. Declarations and rebindings share the source binding,
and all stores use the direct writes for the step. Closing and tuple
requests can accompany any evaluation.

A request binds the inputs to a check, leaving the state for replay.
`ValueProof` pairs an expression with its destination, blame expression
and slot meeting. `StepProof` orders the checks before and after transfer.
An empty step has neither callback. A nonempty step goes in the body's
plan, keyed by the flow step so that introductions of different variables
at one deconstruction stay separate.

## Readers

| Reader | What it uses |
| --- | --- |
| `Plan` and `Replay` | The same step requests decide whether to solve the graph and what to check on reached paths. Written closings retain their earlier pass so a hoisted call sees a later signature's refusal. |
| `BodyProof.HasRequests` and `NestedEntries` | A lent object's caller consults the nested plans, including deeper uses. Lazy construction lets the nested body reuse that plan with its own entry facts. Written sites still determine which entries also need immutable facts. |
| Bindings, returns, initializer members and casts | The value, destination, meeting and position supplied at the declaration or evaluation. Implicit operators and widening conversions retain their own blame positions. |
| `Element` and `Capture` | The selected introduction or declaration. A failed closing stops the element check. The state after the declaration supplies the capture's kept refinement. |
| `Arguments`, `Signature` and `Operands` | Bound argument closings, signature pairs and ordered operand requests. A call still reads sibling arguments from the full input and uses the receiver at the call. An initialized construction checks arguments at its run step. Constructor chains use the same argument checks with empty facts. |
| `Stores` and `Store` | Direct writes, including the computed operation for a compound store. A failed operand closing prevents the result check. Replacement elements still continue from their evaluations to the write. Index checks retain the location and run in store order. |
| Closing and tuple checks | The effective destination from `ClosingSites` and the owed, contested and stored slots from `TupleRefinementSites`. A closing runs before transfer. Tuple checks and then the result refinement use the state after transfer. A refused value does not draw another finding. |
| `SlotMeeting` | Evaluated operands and tuple snapshots from the solver's after-transfer callback. A later argument writing the source cannot retroactively change the copy. No second transfer is needed for operands or captures. |

## Reachability

A switch arm meeting a positive result gets its own request at the
evaluation of that arm. Only reached steps run checks. Once a request
establishes the need for replay, planning skips the rest of any
unreachable block. The first request can matter even in a dead block.
It makes replay determine which lambdas were launched. Local functions
retain their separate treatment even without a reached declaration.

No language correction was requested or made. Index bounds, the proof
decision, diagnostic wording, sample baselines, owner documents and Storm
are unchanged. No added field or settable property has a writer outside
initialization or a constructor. Tracked compiler source has no thread-static,
thread-local or async-local field. The emitter names `AsyncLocal` when
constructing a type for generated code.

## Verification

Three Tier 2 cases were added and none removed at any tier. A switch in
two nested lambdas reports MIST0271 at column 25 for the negative result
when its guard holds and nothing when the guard is false. A dead branch
containing a proof request and a lambda reports nothing. Existing tuple
tests check the copy taken before a later argument writes its element.

The focused ledger passed all 2,513 cases and the full suite passed all
29,159 before rebasing. SDK 10.0.113 built the solution with zero warnings
and errors. The format check passed.

## CLI comparisons

The CLI ran each executable and built each library on `911735199` and with
the proof change on that base. Exit status, stdout and stderr matched
byte for byte for all 472 projects. `AllFeaturesV2` printed all 112,314
bytes of the baseline with empty stderr. The additional `mist test` runs
on `Testing` passed all five cases on both builds. Only the external
runner's restore and test durations changed, from 148 and 13 ms to
149 and 11 ms.

| Group | Projects | Exit 0 | Exit 1 | Other |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Staged facts | 39 | 14 | 25 | |
| Architecture | 15 | 5 | 10 | |

The rebase onto `c78328ce7` brought in the closed context correction
and a sixteenth architecture project. All 16 matched on that base with
and without this change, bringing the total to 473 distinct projects.
Six exited 0 and ten exited 1. `PureQualifiedSlotContext` succeeded
silently and `PureQualifiedSlotContextMismatch` kept both MIST0144 and
MIST0133 at 4:5. `CompoundGetter` and `CompoundReceiver` kept MIST0272 at
15:19 and 14:38 respectively.

## For the owner

None.
