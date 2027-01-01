# What a step can change in a refinement proof

Ten functions across three files answered parts of the same question. Transfer
worked out writes as it ran, and loop widening reconstructed them from a list of
nodes. Both now use one producer, `ChangeIndex.Describe` in
`FactFlow.StepChanges.cs`. It builds one `StepChanges` per distinct flow step
in a body. A loop holds references to those same descriptions for blocks on
paths from its header back through its latch. A path that can only leave the
loop contributes no writes to the next iteration.

The description keeps the expressions that name places. A holder can depend on
the value currently bound to a receiver, so caching the resolved holder would
carry a proof across a redirection. `ChangedPlace.Resolve` uses the incoming
bindings at the point of use. It combines the holder and the possible referents
with the body's write reach. Transfer changes the bindings. Widening asks
whether a proposed stable holder can be affected.

## Readers

| Survey reader | Where its decision comes from now |
| --- | --- |
| `Step` | `Transfer` supplies the indexed description. The compound read saves the input at `Run`, before evaluating the operand. The later store consumes the saved value. |
| `InvalidateFields` | `ApplyWrites` tests `FieldChanges.Includes` for mutable fields, whole-receiver replacement and writes to ref parameters. |
| `InvalidateArguments` | `ApplyWrites` passes the places from `Arguments` to `Replace`. |
| `ApplyWrites` | Reads the struct receiver, fields, argument places and call reach in that order. |
| `Exchanged` | Uses `Stores` for both sides, preserves the old payload and installs the incoming payloads from the state before the exchange. |
| `EndPlaces` | `EndStore` ends the resolved referents and covered bindings, excluding the direct destination from the reach sweep. |
| `ForgetStructReceiver` | `StructReceiver` identifies the owned local whose members a call can change. |
| `ForgetImplicitReceivers` | `FollowObjects` consumes `ImplicitReceivers` and the evaluated `ObjectReceivers`. This also replaces the separate `ObjectReach.Written` scan. |
| `LoopChanges.Writes` | Checks `StepChanges.Affects` for the collected steps against the loop input. Presence follows its local. |
| `LoopChanges.Ends` | `ResolvedPlace.Affects` checks the direct holder, referents, aliases and reach. |

`FlowContent` supplies the getter run and the step at which construction runs.
The ordered writes introduced in `5194e882c` supply direct stores through
`WriteAt(step).Stores`. For a rejected tuple only, transfer still visits
`SourceUse.Writes` for recovery. These leaves give no evidence of actual stores
for receivers or loop widening. `SourcePlace`, `ImplicitReceiverCalls` and
`WriteEffects` supply accesses, implicit calls, argument locations and possible
referents. `FieldEffects` still owns readonly inference for selected members,
including the operator and setter. A counted index can invoke the count getter
before a stored value is evaluated, so the index step also carries that effect.

## Corrections

Both corrections landed before restructuring. The getter sets `x` to 9 while
`Need` accepts only zero. The old proof must end before checking the argument.

| Program or variation | Before | After |
| --- | --- | --- |
| [CompoundGetter](../programs/CompoundGetter/Program.mist), `P += Need(x)` | Exit 0, printed `9` | Exit 1, empty stdout, `MIST0272` at 15:19 |
| Separate read, `var old = P; Need(x);` | `MIST0272` at 15:27 | Same |
| Getter only returns zero | Exit 0, printed `0` | Same |
| [CompoundReceiver](../programs/CompoundReceiver/Program.mist), `a.P += Need(a.x)` under a guard on `a.x` | Exit 0, printed `9` | Exit 1, empty stdout, `MIST0272` at 14:38 |
| Distinct fresh objects, `b.P += Need(a.x)` | Exit 0, printed `0` | Same |

The first correction covered the current object's field. The explicit receiver
probe exposed the same ordering error for a fact attached to a fresh value.
Only the evaluated receiver loses its member facts. The two corrections are
`17bb2d944` and `3c24fbc57`.

## Decisions retained

The store includes the earlier getter's possible field writes in its conservative
boundary. Removing that boundary would admit `P += (x = 0); Need(x);` with the
writing getter. This control still gives `MIST0272` at 15:28. The getter runs
once. The store reuses the description of its effects.

The loop still handles object identity through `WidenObjects`. The scalar
stability check cannot establish that two iterations hold the same object.
Escape, controlled construction and iteration still determine when a receiver
can be tracked. Those decisions belong to the existing object analysis.
All ten readers use the shared description or have been replaced.

## Checks and state

Two theories in `FactHolderFlowTests` add four Tier 2 cases on hand-built
bodies. They cover writing and harmless getters, then the same and unrelated
fresh receivers. No tests were removed. No cases were added at other tiers.
Existing body tests cover ref redirection, calls, exchanges and loop stability.

The built CLI comparison for the restructuring covered 125 sample projects,
293 staged programs, 39 staged facts programs, 15 architecture programs and
two controls. All 473 cases shared with the first correction kept their exit
status and stderr. Only the restore and duration times from `mist test` varied
on stdout (five tests passed both times). The added `CompoundReceiver` case
matched the second correction. All 112,314 bytes of `AllFeaturesV2` stdout
matched the checked-in baseline. The seven getter probes, including the two
controls, also matched the second correction byte for byte.

No added field or settable property is assigned outside its declaration or
constructor. The step cache and counted-index lookup belong to one analysis.
The source scan under `Source/Mist` found no thread-static, thread-local or
async-local fields. No owner documents, diagnostics, Storm sources or sample
baselines changed in this work.

## For the owner

None.
