# MIST-4674 — Accesses and calls at a source use

## Where the answer lives

The survey counted **14 functions in five rules**, including four ways to
decide whether a target was read. All five rules now ask
[`SourceUse`](../../../Source/Mist/ProgramAnalysis/Content/SourceUse.cs).
One description connects the bound site, its writes, the direction of each
access and the members involved. The 14 selection sites have no independent
lists of expression kinds for those decisions. Each rule still decides which
effects it admits.

## How to ask

- Start with `SourceUse.Of(node)`. Keep walking `BodyWalker.ChildrenOf(node)`
  even when the use has no calls. A failed expression retains its inputs.
  `Site` is the original node. `Writes` gives the `SourceWrite` leaves,
  including tuple recovery. `Update` gives the unsplit assignment.
- When the parent is available, `SourceUse.Child(node, parent)` associates a
  direct target with its writer. With a whole scope, include each use in
  `SourceAccesses`. Ask `At(node)` for storage or `Named(node)` for the
  written target. For a spread, the former reaches the operand and the latter
  reaches the wrapper. `AnalysisContext.UseOf(node)` uses the runner's
  existing assignment index.
- `Access.ReadsValue` says whether the old value is needed.
  `Access.Direction` selects accessors, so a plain store through a returned
  reference reads the getter to acquire the address. `Access.ReadsHolder`
  records whether a containing value needs its own read. Writing a part
  inside a struct does not independently read the field holding the struct.
- Ask `use.Runs(content)` for ordered `MemberRun` records. Use the body's
  `FlowContent` when available or `FlowContent.Open()` for an unlowered
  site. This combines the phases of **one** use. For `obj.P += v`, the
  getter, operator and setter keep their respective source sites. For
  `obj.P = v`, only the setter runs, or only the getter when it supplies
  the reference. A coalescing store reads first and writes on absence.
  The bound inputs and their schedule come from the flow factories.
  Do not count a target again when consuming the whole write.
- `PotentialCalls(graphs)` supplies named edges with their diagnostic
  anchors and context keys. For example, two absolute bounds can leave
  `Count` in that survey even when the slice runs without reading it.
  `Deferred` identifies a method taken as a value. Its `RunKind.Deferred`
  record describes forwarding at conversion and does not invoke the method.
  For callbacks, use `Copies`, `Comparisons`, `Formatting` and `Iteration`
  with the rule's own reachability and promise checks.

## Readers

| Reader | Facts consumed and policy retained |
| --- | --- |
| `PurityJudge` | The scope index replaces `MarkWritten` and `IsRead`. `JudgeNode` reads storage, holder, writes, operations, calls, tests and triggers. Receiver silencing, delayed view reads and diagnostic order stay local. |
| `ContextCalls` | `Walk` reads named edges and deferred references. The access index replaces `DirectionOf`. Frames still govern held keys, nested bodies and cleanup. |
| `ReadonlyInference` | Both body and use checks read the direct target's value demand, writes, dispatch, construction, comparisons and copies. `IndexWrites` gets counted calls. `LoopWrites` gets the methods and current getter that can reach beyond the enumerator. A plain ref store needs the address but no old value. |
| `ReadonlyAnalyzer` | `Judge` reads the runner's use, paired exchanges, receiver and accessor directions. `JudgeCounted`, `JudgeLoop` and `CloneWrites` use index, pattern, iteration and copy facts. The frame still governs constructor privileges and the choice of complaint. |
| `FieldEffects` | `Writes` checks the selected call, operator, initializer or target slot. It keeps the separate handed and unhanded checks, examines the computed value and target for compounds, and remains conservative about every allocation. |

## Scope and evidence

No language correction was requested or made. There is no changed-output
probe. The distinction between a possible call and a run, and between a
value read and acquiring an address, follows the task brief. Scope exits,
pattern receiver paths and implementation selection retain their existing
owners. The proof-change report was absent from the inspected base.

Nine Tier 2 cases in `SourceUseTests` use hand-built inputs. They cover
operator order, ordinary and returned-reference stores, a spread, value and
reference holders, a failed parent with an indirect call and method value,
a possible count, and coalescing. Six existing Tier 1 cases now ask
`SourceAccess.IsValueStorage`. No tests were removed. No other tier gained
cases.

Fields or settable properties added and assigned outside initialization or
construction — none. The access index owns readonly collections populated
by `Include`. No tracked compiler field uses thread-static, thread-local or
async-local state.

## CLI comparison

The .NET 10 CLI ran 125 sample manifests, 293 staged programs, 39 staged
facts programs and 12 architecture probes. The original 466 results came
from `d8a77edeb`. The three manifest probes added during the run were
measured on `0ce2efc5c`. The after build used `0ce2efc5c` plus the access
change, before formatting cleanup and the subsequent backend rebase.

All 469 exit statuses and stderr streams matched. Stdout matched byte for
byte in 468 cases, including the 112,314-byte `AllFeaturesV2` baseline.
The remaining sample, `Testing`, passed five tests under `mist test` both
times. Restore time changed from 124 to 148 ms and test duration from 9
to 15 ms. The six standalone sample refusals under `mist run` were
unchanged, with MIST0450 for two libraries and MIST0108 for four projects
without an entry point.

After rebasing onto `09ea1682b`, all 13 architecture probes matched,
including the new `AbstractIndexerDefault` probe measured on that base.
It exited 1 with empty stdout and four identical MIST0127 diagnostics at
2:21, 3:33, 4:11 and 5:20. This brought overall coverage to 470 projects.
Both libraries also built with exit 0 and empty output. The solution built
without warnings and the format check passed.

## For the owner

None.
