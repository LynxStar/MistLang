# MIST-4692 — Names held across local returns

A write through a returned reference can reach a captured receiver on one
call and a different object on the next. The same return expression runs
both times. The proof needs the names held at the particular call.

## One lookup per path

At `911735199`, four functions in two files depended on two temporary
fields, `ValueFlow.running` and `ValueNames.holds`. The second field was
swapped and restored by two callers. A mutable set also marked the local
returns being followed. There are now zero temporary fields, zero predicate
swaps and zero shared return stacks. One immutable
[`ValueNames.Lookup`](../../../Source/Mist/ProgramAnalysis/ValueNames.cs)
carries the active function, held-name test, optional flow for call-site
facts and the enclosing lookup. The function identifies the body being
followed. The value under investigation stays the same throughout.

| Reader | What it uses |
| --- | --- |
| `ValueNames` construction | Owner discovery accepts every name. The final lookup uses the solved reference facts when rebinding needs flow, otherwise the initial lookup. |
| [`ValueFlow.Follow`](../../../Source/Mist/ProgramAnalysis/ValueFlow.cs) | Its per-body lattice binds the graph's introducer. Both transfer and replay call `At` with their incoming state to get the same held-name test. |
| `ValueFlow.Judge` and `Given` | Replay records the function for calls and assignments. Both passes supply the lookup to bindings, declarations, stores and exchanges. All inputs of a step use its incoming state. |
| `ValueNames.ReturnedBy` and `Under` | Each local return extends the caller's lookup. A declaration already on this path ends that branch. A sibling return still has the original caller. |
| `ValueNames.OwnerOf` | Tests the reference with the supplied lookup. Shared values, storage, selected results, receivers and lent arguments pass it through to this point. |
| `ValueWrites`, `ReturnedNames` and `ReadonlyConstrainedReceivers` | Start with the solved lookup for their question. Separate member bodies still use the existing return fixed point. |

At the first local call, `HoldsAt` uses the callee's reference facts and
checks captures against the caller's state at that call. A callee's own
local need not exist in the caller's step state. Each further call also
requires every enclosing return's test to pass. Reaching a recursive
call therefore cannot bring an excluded name back into consideration.

The [readonly contract](../../../specs/readonly-contexts/design.md) keeps
possible aliasing separate from a known change. Joins still take the union.
`ValueWrites` retains its distinction between an unseen member and a
reference lent to an unseen body. No finding, diagnostic text or language
rule was changed. No reader was deferred and no correction program was
needed.

## Checks

Two Tier 2 cases added in `ValueWritesTests`, none removed at any tier.
Two local functions return references through each other. After an initial
read, the captured name is assigned either the same receiver or another
object. Writing through the next return counts as a write to the original
receiver only in the first case. All 117 cases passed on both compilers.

No added field or settable property is assigned outside initialization
or construction. No tracked compiler field uses thread-static, thread-local
or async-local state. The emitter names `AsyncLocal` in generated code.
No owner document, sample, baseline or Storm source changed.

## CLI comparison

The built .NET 10 CLI on `911735199` and the refactor on that revision
gave identical exit statuses, stdout and stderr for all 472 projects.
Executables ran and libraries built.

| Group | Projects | Exit 0 | Exit 1 | Other |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Staged facts | 39 | 14 | 25 | |
| Architecture | 15 | 5 | 10 | |

All four standalone sample refusals retained MIST0108. Both runs of
`AllFeaturesV2` matched the 112,314-byte baseline with empty stderr.
The separate `mist test` runs for `Testing` both passed all five cases.
Only restore and test durations varied, from 150 and 16 ms to 141 and
12 ms. The solution built with zero warnings and errors, the format
check passed and the full ledger recorded 29,158 passing tests before
rebasing.

On `c78328ce7`, all 16 architecture probes matched byte for byte with
and without the refactor. The concurrent context correction lets
`PureQualifiedSlotContext` exit 0 on both builds. The new
`PureQualifiedSlotContextMismatch` exits 1 on both, with the same two
MIST0133 and two MIST0144 findings at line 4, column 5.

The rebase on that revision built with zero warnings and errors,
passed the solution format check and passed all 29,047 tests.

## For the owner

None.
