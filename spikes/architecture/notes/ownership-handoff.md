# Ownership handoffs in evaluation order

Nine selectors in three flow files now read one source description,
`StepHandoffs`. It uses the bound `ArgumentInput`, `AppliedOperator` and
`SourceWrite` mappings. Each `ValueHandoff` identifies the site, source,
recipient, role and timing. `BodyHandoffs` indexes transfers and loans by
site for one body. The solver and its replay ask the same `FlowStep` for
the transfers that enter there. A tuple introduction gets only its own
target. A call evaluates its receiver first and records its argument
transfers before its receiver transfer.

The signature input to `FlowGraphs.HandoffsOf` takes precedence. Otherwise
the graph's declared or checked reading supplies the answer. The declared
reading stays provisional even after publication. No description is cached
on the shared graph across readings.

## Readers

| Former selector | Input now |
| --- | --- |
| `HeldOperands.Taken` | The ordered operands and their pending interval, including receivers, indices, array and tuple elements and initializer entries. |
| `HeldOperands.HeldValue` | The held leaves of each source, including the chosen payload of an owned Result. |
| `HeldOperands.ElementLeaves` | The same leaf traversal with tuple propagation. Tuple lifetime marks use it too. |
| `LentValues.Of` | Argument and location loans and their formal parameters. |
| `LentValues.HeldReceiver` | The receiver's role under the requested signatures and the selected temporary or yielded owner. |
| `LentValues.InitializerReceiver` | Whether the receiver loan ends with the initializer, given the reads and tasks the declaration keeps. |
| `LentValues.Fresh` | Payloads and freshness under the loan role, including the difference between a location and a value. |
| `LocalLifetimes.Changes` | Transfers entering this step, the current holdings and the transfer mark. |
| `LocalLifetimes.Taken` | The same transfers, projected to selections whose individual owners need marks. |

Four readers also relate the selected value to its end. `LifetimeOwners.Bind`
uses the pattern site's whole value or selected leaves. Yielded leaves are
lent only when all are covered by the body's indexed loans or a switch hold.
This removes two walks that rediscovered the loans. `UsesTable.Selections`
reads the arm's result, initial read and continuation from `ArmTransfer`.
`UsesTable.Ends` uses that arm's tests in reverse order and computes the
chosen places once for both the surviving names and the field loan.
A failed guard can return a temporary to the next test. An explicit move
does not resume, and a guard that consumes its binding leaves nothing to
restore.

## Timing and scope

The last potentially throwing operand tells the emitter where to mark the
transfer. A later propagating initializer can still leave before construction,
so its evaluation is recorded separately from the argument mark. Purity asks
the same ordering question with its narrower proof of statement exits.
A repeated index shared by two accessors still has its own release policy.
Relevant aliases, call-entry gates, loan ends at a statement or declaration,
and per-iteration cleanup keep their existing rules.

There are no language corrections, diagnostic changes or deferred selectors.
The brief requires identical behavior. No owner documents, baselines or
Storm sources changed.

## Tests and state

Two Tier 2 cases added and none removed at any tier. One follows two array
literals through a switch. The second arm cannot owe the first array. A later
argument failure leaves the selected array with the caller, while a failure
after entry leaves it with the callee. The other checks that a call through
a function value without a projected signature can be held for a loan and
does not become a pending temporary for a taking parameter. It also checks
that a trailing literal does not move the last possible exit.

No new field or settable property is assigned outside its declaration or
constructor. No thread-static, thread-local or async-local field is used.

## For the owner

None.
