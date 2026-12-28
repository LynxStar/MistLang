# MIST-4686 — Backing writes in lifetime planning

## One store transfer

Two places decided replacement and handoff, the flow planner for ordinary
assignments and the emitter for a setter's backing field. Both now use
`LocalLifetimes.StoreTransfer`. A store that reuses its target keeps the
old value. Otherwise the previous holding determines replacement, the
source gives up its duty at the value expression, and a tracked destination
acquires the value at the assignment.

The emitter's one extra body walk and six calls that changed the plan are
gone. The planner also folds its check for assignments needing flow into
its existing body walk.

| Reader | What it reads |
| --- | --- |
| `MemberBody.Accessor` | The automatic setter and closed storage type still determine when to synthesize a body. |
| `ProgramFacts.Read` | The property, setter local, corresponding parameter and closed property type supply `BackingStorage` to the planner. It passes the returned plan straight to `ReleaseDuties`. |
| `LocalLifetimes.Solved` | The closed type determines whether the backing slot owes release. The assignment's indexed `ValueHandoff` identifies the location and input. |
| `LocalLifetimes.HandedOn` and `Record` | The store transfer supplies the source handoff, destination acquisition and replacement decision for flow-dependent stores. |
| `BodyLifetimes` and `ReleaseDuties` | The completed plan supplies construction state, replacement, parameter release and marks. Exit records still describe the same paths. |

The backing slot starts constructed and owned. The input guard is needed
even if a branch skips the write. Only a direct read of the setter local
hands the parameter on. A copy replaces the old value while leaving the
input duty alone. A coalescing assignment or a write to another property
gets neither backing duty. These facts apply to explicit setters too.
Planning them from the indexed handoff preserves duties for sites that
reachable flow replay skips.

## Tests and state

One Tier 2 case moved from `StorageDutyTests` to
`ReplacementLifetimePlanTests`. It checks the optional relevant value
through the planner. Five additional Tier 2 cases cover a clone, two
branches with distinct same-named locals, coalescing and property identity,
and two closings of an unreached store. The initializer cases remain in
place. No tests were discarded and no other tier changed.

No added field or settable property is assigned outside its declaration
or constructor. No compiler field uses thread-static, thread-local or
async-local state. The `AsyncLocal` name in `TreeBuilder.Contexts`
describes generated code.

No language correction was requested or made. No reader was deferred.
No diagnostic, owner document, sample, baseline or Storm source changed.

## CLI comparison

The .NET 10 CLI ran 125 sample manifests, 293 staged programs, 39 staged
facts programs and 16 architecture probes before the change on
`874c76ffa` and after it on `58366b2c4` with the planner changes.
Testing ran via `mist test`, the two other libraries via `mist build`
and the rest via `mist run`.

All 473 exit statuses and stderr streams matched. Of the 473 stdout
streams, 472 matched byte for byte. Only Testing's reported restore and
test durations varied, from 115 to 116 ms and from 10 to 11 ms. Its five
tests passed both times.

`PropertyEnding` exercises both the explicit and automatic setter.
Both runs exited 0 with empty stderr and printed the same six lines.

```text
1
clear
2
3
done
4
```

`AllFeaturesV2` exited 0 with empty stderr and printed the 112,314-byte
baseline both times. All 1,343 emitted C# files matched by relative path
and byte content, including the input guard and replacement in
`DropSemantics.PermitSlot.g.cs`.

## For the owner

None.
