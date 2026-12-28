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

## For the owner

None.
