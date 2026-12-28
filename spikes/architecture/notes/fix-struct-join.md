# MIST-4717 — Struct assignment across a join

## One storage layout

Two descriptions of local assignment disagreed. Stage 5 could assign a
subtree through its leaves. The lowered-body checker recognized only a
store to the whole local and read the holder of a field destination.
There is now one layout per body for both readers. The checker still
checks the operations that lowering actually produced, so a lost store
can still fail rule 1.

| Reader | Evidence |
| --- | --- |
| `DefiniteAssignmentAnalyzer` | `FlowGraphs.AssignmentsOf` supplies the original tracked slots and local-function reads together. The flow solution still intersects assigned leaves at joins. |
| `ProgramFacts.Read` and `BodyContent` | The same `LocalAssignmentSlots` exposes a read-only view of each tracked value's storage. `LocalStoragePath.Keys` maps fields to the same projections for both readers. Hidden and unknown leaves still count. |
| `BodyLowering.LocalOf`, `LocalPlace` and `MemberPlace` | A lowered local carries its layout. A field reached through a place projects that layout. A value holder still requires a read. |
| `BodyPaths` | Each uninitialized local with a layout has a cell per leaf on each path. A field read requires just its subtree. Stores and output arguments fill their leaves only on success. Once all leaves are present, the path has the same state as a whole store. Scope exit clears partial writes. |

## Correction

[MixedJoin](../programs/MixedJoin/) assigns a whole point on one branch
and both fields on the other. At `ee9e304c2` Stage 5 accepted it, then
emission exited 1 with empty stdout and `MIST0423` reporting that `p` was
read on a path that gave it no value. With the fix it exits 0, prints
`2` followed by a newline and has empty stderr.

Deleting the write to `p.Y` gives exit 1, empty stdout and Stage 5
`MIST0220` at the return (9,16) on both builds. This follows
[definite assignment requirement 2](../../../specs/definite-assignment/requirements.md#requirement-2-local-variable-read-before-assignment-detection).
A nested probe reads the first field to set the second and returns the
inner struct while an outer sibling is unassigned. It prints `2` and
`0` for the two branches.

## Coverage and scope

Added nine Tier 2 cases and removed none. The rebase onto `cdd0400f4`
brought in the same two admission cases for fresh direct and nested
locals. One theory in `StructAssignmentAdmissionTests` keeps both and
adds their two partial-path refusals. Seven in
`FieldAssignmentTests` use hand-built lowered steps to check complete and
incomplete joins, leaf and subtree reads, declaration order, value holders
and output writes on normal and exceptional exits. No other tier changed.

No new field or settable property is assigned after initialization.
`LoweredLocal.Assignment` is init-only and `BodyLowering.LocalOf` supplies
it in production. No thread-static, thread-local or async-local compiler
field was added. The existing `AsyncLocal` string is emitted C#.
Source diagnostics, the sample baseline, owner documents and Storm are
unchanged. No part of the correction was deferred.

## Paired CLI checks

With SDK 10.0.113, I compared the built CLI at `ee9e304c2` and the fix
on that base. The 125 sample manifests, 293 staged programs, 39 staged
facts programs and 17 architecture programs gave 474 pairs. Only
`MixedJoin` differed in exit status, stdout or stderr. All three library
builds exited 0 with empty streams. Both `mist test samples/Testing`
runs passed five tests. Only the reported restore and test durations
differed.

After rebasing onto `7aa416cd1`, I compared that base and the rebased
compiler on all 24 architecture programs, the partial control and
`AllFeaturesV2`. Again only `MixedJoin` differed. Each pair of builds
matched the 112,314-byte baseline and emitted identical paths and bytes
for all 1,343 generated C# files. The total C# size was 2,288,619 bytes
on the first base and 2,288,444 bytes on the second. The same 26 pairs
on `56102c86e` gave the same results as on the second base. On
`cdd0400f4` the comparison also included `Collision`. Only `MixedJoin`
differed and all 1,343 C# files still matched that base.

The rebase onto `690f2b674` kept the conversion route in `BodyContent`
alongside the assignment query. The 32 comparisons on that base covered
all 30 architecture programs, the partial control and `AllFeaturesV2`.
Only `MixedJoin` changed. All 1,343 C# files matched byte for byte
(2,288,444 bytes) and the sample matched the stdout baseline.

## For the owner

None.
