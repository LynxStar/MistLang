# MIST-4694 — Ordered handling effects

## What a call reads

Eight sites in six handling files used a second route to the callee's
body. All eight now use one publication, `HandlingSignature.Effects`.
Only the member being proved opens its roots. Its nested functions still
share its flow analysis and use the existing bounded function summaries.

The order is represented by cumulative snapshots. For instance, if a
method replaces `Kept`, invokes a callback and replaces `Kept` again, the
callback's snapshot contains the first replacement and the exit contains
the second. A missing entry leaves a field alone. An empty source set
clears it. At a conditional replacement the incoming field itself can
still be a source. Substitution reads all sources from the state on
entry to the call, so moving one field cannot alter the source of
another move in the same snapshot.

| Reader | Published input |
| --- | --- |
| `HandlingSignatures.Prove` | The worklist registers signature reads and compares effects by their contents, including context key identity. An effect change alone schedules callers. The per-proof `bodyOf` lookup is gone. |
| `HeldValues` constructor | A chained constructor's exit, whether work might finish later, and the existing escape and context checks. |
| `Move` | Intermediate field states at possible callback runs and the replacements at exit. |
| `EffectsOnInstance`, formerly `BodyOnInstance` | The concrete member's effects for calls on this instance. |
| `MayFinishLater`, formerly the `OnInstance` walk | The member's own async and captured-function facts and the corresponding flag of each called instance member. |
| `RunBy` and `RunsOf` | The formal parameter's run snapshots and the context keys offered there, closed at the call. The six foreign type names are in `ClrCallbacks.RunsAtOnce`. |
| `RunOthers` | Whether the call hands on a function or may run others. Unknown calls retain the fallback that invalidates certainty where a replacement is possible. |
| `MayReplace` | The callee's published replacement flag. Each member computes it from its own writes and calls. |

`KeptRunsAt` substitutes a stored run's snapshot at the call site.
Stored runs retain the context alternatives for each distinct state.
As before, a constructor judges a stored function using only proven
copies. It does not infer an ambient argument from an unknown invocation.
The ordinary handling pass still decides when ordered evidence contributes
to a finding. This is readonly-contexts requirement 22. No new ownership
fact is inferred under ownership-v3 requirement 21.5.

## Recursion and state

`EffectCycles` works on member identities and ordered dependencies.
Only members in a recursive component need variants for the different
entries into that component. A call back into an active member uses
the unknown-call fallback. Replacement and async flags still propagate
around the cycle. The entry matters when a callback is reachable through
one side of a mutually recursive pair. The order in which unrelated
callers request signatures must not decide which side can see it.

Six save-and-restore sites became zero. Each solve and transfer takes an
explicit `Evaluation`, including its read frame. A nested run gets its
own copy. The pending and uncertain states are fields on `Holdings`.
`InstancePart.IsSure` separates direct copies from possible sources.
There are no special suffixes on field names and no synthetic local
variables for these slots. The existing limits of 32 nested solves,
256 extra states, 16 certainty variants and 64 runs still apply.

No new field or settable property is assigned outside initialization or
construction. No compiler field uses thread-static, thread-local or
async-local state. The emitter names `AsyncLocal` for generated code.

## Tests

Three Tier 2 cases added and none removed at any tier. Two hand-built
bodies check definite and conditional replacement before a forwarded
callback, its offered key, parameter substitution and a later reset.
The third enters a mutually recursive pair through both members and
checks the stored run and its context. The focused ledger passed 163
cases, including all 127 cases from X135–X137 and all 12 work-bound
cases from T006. The bounds are unchanged.

The built CLI comparison against `911735199` covered 125 sample
projects, 293 staged programs, 39 staged facts programs and 15
architecture programs. All 472 exit statuses and stderr streams
matched. All stdout matched byte for byte except the restore and test
timings printed by `mist test` for Testing, which passed all five tests
both times. AllFeaturesV2 matched all 112,314 baseline bytes.
The comparison uses sequential reruns of CSharpReferences and
EfCoreMigrations with both compilers. Building their libraries while
the apps built the same projects interfered with generated output.
The two interop libraries passed `mist build`. A separate `mist run`
comparison on all three libraries, including Testing, returned exit 1,
empty stdout and identical MIST0450 diagnostics.

After rebasing onto `4deec38f3`, all 16 architecture programs matched
that base on exit status and both streams. This includes the successful
PureQualifiedSlotContext and the refusal of the new
PureQualifiedSlotContextMismatch, bringing the total to 473 projects.

No language correction was requested or made. No reader was deferred.
No owner document, baseline or Storm source changed.

## For the owner

None.
