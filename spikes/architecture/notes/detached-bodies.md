# MIST-4685 detached body binding

An access through `unknown` can ask whether a later member writes storage.
The binder and the storage collector both used to write member slots.
Only ordinary binding writes them now. Of the six functions identified in
the survey, four are gone (`ResetChainForTrial`, `AddDetached`, `Snapshot`
and `Restore`). The two remaining gatherers read results. There are zero
save-and-restore paths for bodies, chains or accessors.

## Producers and readers

- `BodyBinder.BindDelegateBody` returns a fresh block and the written
  constructor chain. Arguments and statements bind in the same scope,
  in that order. `BoundChain` carries the selected constructor, argument
  expressions, parameter and context types, and written `ref` flags.
- `BodyBinder.BindAccessorBodies` returns the two sides in declaration
  binding order, getter then setter. Each non-auto side carries its block
  or expression. The setter carries the exact local its uses reference.
  The former snapshot omitted this local, so a trial could leave a
  `ValueParameter` on the declaration.
- `BindDelegate` and `BindAccessors` install ordinary results, preserving
  the blocks allocated during declaration. No trial installs a result.
- `StorageWriteRoots.Gather` runs in one `BindingAttempt.Probe`, which
  isolates reports, registrations and captures. `GatherDelegate` and
  `GatherAccessors` take the installed trees for completed members and
  request detached results for unfinished members. Both paths produce
  the same `StorageWriteRoot` inputs.
- `StorageWriteSummaries.Solve` reads the returned blocks, expressions
  and chain arguments through those roots. It follows the chain target
  and keeps getter and setter effects separate. For an instance
  constructor with no selection or arguments, the collector uses
  `ConstructionCalls.ImplicitlyChained` directly. This shares the implicit
  selection rule without consulting a partly bound constructor's
  installed target.

## Limits and proof

Collection stays lazy. During recursion `TryWrites` still returns false
for a pending answer. Ordinary binding checks again against the finished
summary. Initializers already return their expression. No language
correction, diagnostic change or owner document edit was needed.

Two new Tier 2 cases exercise implicit chaining with a stale selection
and arguments, and the distinct setter locals in trial and ordinary
binding. The existing accessor test also checks that collection leaves
the value parameter unset. No removals at any tier or additions at
other tiers.

No added field or settable property is assigned after construction.
The only match for `ThreadStatic|ThreadLocal|AsyncLocal` under
`Source/Mist` names a type in emitted code in `TreeBuilder.Contexts.cs`.
There is no such compiler field.

## CLI comparison

On base `158886ae6`, the original and detached binders gave identical
exit status, stdout and stderr for all 470 projects under `run --quiet`.
These comparisons isolate the binder change before concurrent work
landed on main. The only subsequent edits to the binder were using
`var` and renaming a local function to `addRoot`.

| Group | Projects | Exit counts on both builds |
| --- | ---: | --- |
| Samples | 125 | 118 succeeded, 3 libraries reported MIST0450, 4 projects without entry points reported MIST0108 |
| Staged programs | 293 | 250 exited 0, 41 exited 1, one exited 7 and one exited 134 |
| Staged facts | 39 | 14 exited 0 and 25 exited 1 |
| Architecture programs | 13 | 5 exited 0 and 8 exited 1 |

Both runs of `AllFeaturesV2` matched the 112,314-byte baseline.
All three libraries built quietly on both builds. Both `mist test`
runs on `Testing` passed five cases. Only the reported restore time
differed (163 ms and 153 ms).

Main then added `CompoundGetter`. On base `17bb2d944` all 14 architecture
programs matched again with and without the binder change. Five exited
0 and nine exited 1, including `CompoundGetter` with MIST0272 on both
builds. On base `3c24fbc57` the same comparison matched across all 15
architecture programs, including the newly added `CompoundReceiver`
(exit 1 with MIST0272). This brings the comparison to 472 distinct projects.

## For the owner

None.
