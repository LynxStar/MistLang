# MIST-4683 — Three flow rules read one ordered write

## Where the answer lives

The survey found six functions in three rules selecting write forms. All
six now use one description, with zero independent lists of write forms.
[FlowContent.WriteAt](../../../Source/Mist/ProgramAnalysis/Flow/FlowWrites.cs)
projects the step's existing `WriteAction` order through
[OrderedWrite](../../../Source/Mist/ProgramAnalysis/Content/OrderedWrite.cs).
A direct `FlowWrite` retains its `SourceWrite`, so each store carries the
target as written, its storage and its incoming value together.
`SourceUse` identifies the sites that can write.

A swap has two old reads before either store. Each store receives the other
side's value. A replace or take identifies its result site and the old value
it returns. A compound reads on `Run` and computes and stores on `Evaluate`.
The unsplit target of a refused tuple remains available for diagnostics.
Its recovery leaves never enter the store sequence.

## Readers

- **Definite assignment** reads declarations, introductions, matches,
  normal-return outputs and ordered stores in `Transfer`. An uninitialized
  declaration clears its required slots. `JudgeOldValue` checks exchange
  reads against the entry state. The early tuple check and later computed
  target check keep their separate diagnostic sites. For a refused tuple
  the rule still settles only the assignable names to prevent cascades,
  at the read for a coalescing update and at the write otherwise.
  `StorageElements` still requires every owed leaf. Joins intersect.
- **Result errors** use one transfer for all the stores. It reads the
  incoming state for every value and accumulates changes separately.
  The expression returning an old value is itself the identity in the
  error set, replacing the table of synthetic locals. `Exchanged` is gone.
  Joins take the union.
- **Position** asks `FlowContent.Open().Destinations(site)` for the same
  source targets without needing a graph. `JudgeDestination` handles
  ordinary and exchanged targets together, retaining the priorities for
  readonly receivers, assignability, statement position, locals, references
  and holders. `PositionDecision` supplies the diagnostic verbs.

## Scope and checks

The brief calls for unchanged findings. There is no language correction
or changed-output program. Argument filling stays with `WriteEffects.Filled`
so a call that can return without filling an output gives no credit.
Each rule retains its own diagnostic policy. No reader was deferred.

Three Tier 2 cases in `FlowWriteContentTests` cover the two-way swap,
the returned and stored values of a replace, and the distinction between
a spread and its storage with and without a graph. Existing Tier 2 cases
also check split compound steps, unfilled declarations, outputs and recovery.
No tests were removed. No other tier gained tests.

Fields or settable properties added and assigned outside initialization or
construction — none. The two new init-only properties are
`FlowWrite.Source` (initialized by `CloseWrite`) and `StepContent.Recovery`
(initialized by `WithStorage`). No compiler field uses thread-static, thread-local or
async-local state. The emitter names `AsyncLocal` in generated code.

## CLI comparison

The .NET 10 CLI ran 125 sample manifests, 293 staged programs, 39 staged
facts programs and 13 architecture probes. The before build was
`6dbcf04bf`. The after build was the ordered write change on `158886ae6`,
before the subsequent rebases. The 13 architecture probes also matched on
the rebase onto `f0fe44754`.

The new `CompoundGetter` probe was measured on `17bb2d944` and on the
ordered write rebase there. Both gave exit 1, empty stdout and identical
MIST0272 at 15:19. All 14 architecture probes matched on this rebase.

The later `CompoundReceiver` probe on `3c24fbc57` gave exit 1, empty
stdout and MIST0272 at 14:38 before and after the rebase. All 15
architecture probes matched.

All 472 exit statuses and stderr streams matched. Both sets had 388 exits
with code 0, 82 with code 1, one with code 7 and one with code 134.
The six standalone sample refusals were unchanged, two with MIST0450
and four with MIST0108. Both libraries built silently with exit 0.

Stdout matched byte for byte in 471 projects, including the full
112,314-byte `AllFeaturesV2` baseline. The remaining sample, `Testing`,
passed five tests under `mist test` in both runs. Its only differences
were restore time (142 to 157 ms) and test duration (12 to 14 ms).

## For the owner

None.
