# MIST-4703 — What takes a task value

Six functions in four files navigated the model to identify a task's use. The
survey counted 16 escape labels, seven home arms, eight forwarding arms and
seven store arms. One [TaskUse](../../../Source/Mist/ProgramAnalysis/Content/TaskUse.cs)
now describes the path. Each step records the value, its immediate parent,
the consuming role and site, any local and the next use when the value travels
further. The parent can differ from the site. For example, an await reaches
the call through a member access. The six readers have no separate syntax
walks for these roles.

## Readers

| Reader | Decision from the path |
| --- | --- |
| `UsesTable.HoldOf` | The first holder sets the lease end. Direct await ends it immediately, a declaration binds it and a discarded statement leaves it to its enclosing block. A lift makes its grants in the lifting row. |
| `UsesTable.Lender` | The initializer must produce a task held by that very local. Replay the producer rows in order, including the operand before its async wrapper, and take the first grant lasting until the local. The self-initializer guard stays in place. |
| `UsesTable.EscapingThrough` | The call, lift and async block use the same path for permission and wording. The report reads the role after selection, conversion and async wrappers. It keeps the original task phrase and lender. A method capture remains a capture. |
| `TaskHomes.Forwarding` | Replaced by `ForwardsTask` and `Next`. A task-valued selection or conversion continues. Suppressing an implicit wait continues and records suppression. Only a recognized `WhenAll` forwards through its input array. |
| `TaskHomes.Of` | Explicit await precedes synchronous completion. Otherwise the final role selects a local, pattern binding, tuple target, block or escape site. |
| `TaskHandovers.Stored` | At a parameter read, `Carried` follows selected values, Result payloads and aggregate elements to a return or store. Writes through references hand on the task. Ordinary local assignments keep it. Only `Selected` reaches a call argument for the parameter lookup. |

A switch result can reach a return. Its guard and scrutinee cannot take that
path. A call that carries a lease through an arm to a declaration still fails
the whole-initializer rule in [ownership §12.5](../../../specs/ownership-v3/requirements.md#requirement-12-async-members).
Similarly, an awaited `WhenAll` can settle an ordinary element but cannot
make the array a permitted first holder of a lease.

`PassedTasks` supplies the callee declaration and parameter. The handover
proof obtains the body or applies the existing bodyless declaration rule.
It still solves handovers before reads, once per parameter, including
recursive groups. A later propagation can abandon a transfer before its
holder takes the value.

## Scope and tests

No reader was deferred. There are no language corrections or changed
diagnostics. No owner documents, baselines or Storm files changed.

Two Tier 1 cases separate switch results from guards and suppression from
parameter transfer. Six Tier 2 cases cover two refused first holders, a
selected argument, a returned aggregate with a Result payload, and writes
to ordinary and ref locals. No tests were removed. The existing wording
cases also check the refusal site and lender for each form.

No new field or settable property is assigned outside its declaration or
constructor. No compiler field uses thread-static, thread-local or async-local
storage. The emitter names `AsyncLocal` in generated code.

## Compatibility

The focused ledger passed all 109 cases, including the survey's eight task
slot cases, 11 original home cases and 38 original escape cases.

The .NET 10 CLI at `09adaaac9` and the implementation on `13985a5e0`
matched byte for byte on exit status, stdout and stderr for all 473
`run --quiet` invocations. These covered 125 samples, 293 staged programs,
39 staged facts programs and 16 architecture probes. The comparison
includes refusals and the nonzero exits of `ChosenExit` and
`ConstructorThatThrows`. Both `AllFeaturesV2` runs matched all 112,314
bytes of the checkout baseline.

All three libraries also built silently with exit 0. The additional
`mist test samples/Testing --quiet` run passed all five cases both times.
Only the two elapsed times printed by the external runner changed, from
138 to 125 ms for restore and from 15 to 8 ms for execution.

## For the owner

None.
