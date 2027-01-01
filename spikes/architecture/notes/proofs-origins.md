# MIST-4693 — Where a dependent slot comes from

A copy of a struct can keep its slot after the source variable changes.
The old proof still describes the value that was copied. It cannot justify
a read from the replacement.

At `d743b6b4a`, six functions in five files handled parts of that route.
They now use one [SlotRoute](../../../Source/Mist/ProgramAnalysis/Rules/SlotRoute.cs).
The existing bindings store the route as a chain. One step names an evaluated
owner and a member. Following it yields the value that owns the next step.
Tuple positions use the canonical fields. A concrete slot uses its declaration.
An abstract slot also names its selected closing, as required by
[runtime-dependent values, Requirements 7 and 11](../../../specs/runtime-dependent-values/requirements.md).

There is one operation for restoring a slot whose declared facts must be
read again, down from two. Two loops deciding which equalities to keep
became one in [SlotEqualities](../../../Source/Mist/ProgramAnalysis/Rules/SlotEqualities.cs).
The proof uses copies common to all alternatives, then the existing bounded
integer prover when necessary.

## Readers

| Survey reader | Where it gets the answer |
| --- | --- |
| `FactFlow.CarrySlots` | Removed. Tuple evaluation, declarations and assignments pass their evaluated source to `SlotReads.Copy`. Each tuple position binds a snapshot of the already evaluated element. `TupleElement` follows those same positions. |
| `SlotReads.Copy` | Materializes previously unread slots against the evaluated source before either value can be replaced. `CopySlots` transfers the same slot values to the destination. Creation, member results, casts, switch selections and abstract conversions use the same route operations. Only the selected conversion can rename an abstract closing. |
| `FactFlow.Join.SlotPaths` | `SlotRoute.Paths` indexes slots, tuple positions and their stable parents, adding each qualifying edge once even in a cycle. The join matches each route on the two incoming owners and the merged owner. A position needs both inputs. A stable member seen on one side keeps the link on that side only. The next slot read can recover its declared bounds. |
| `FactFlow.Join.KeepSlotEqualities` | `SlotEqualities.AtJoin` receives only pairs observed on both sides. Each side must prove the equality. A merge at the alternative limit also rechecks unchanged pairs. |
| `FactFlow.Widen.CarryLoopSlots` | Reads the joined routes in binding order from owners retained by widening. An entry owner cannot acquire a different observation. Stable members extend the set of owners. Recovered slots use the same restoration as a join. `AtLoop` proves equalities against the already joined header facts. |
| `FactFlow.AtCall` | Follows the canonical field and slot on the receiver selected by `ReceiverStorage`. A reference or defensive copy was evaluated before the arguments. A struct location may hold a replacement by the call. An open receiver that could use either still joins both. `SlotMeeting.AtOperand` uses `CopySlots` for that receiver while keeping the operand's earlier facts. |

## Limits and tests

All six readers are covered. No correction was requested and no proof rule
was widened. There are no newly accepted programs to list. Mutable storage
still depends on the write analysis. A getter that produces a fresh value
supplies no stable edge between reads.

One Tier 1 case exercises a readonly cycle leading to a slot alongside a
writable link. Two Tier 2 cases copy a property on both branches of a
hand-built body. A newly read stored property proves the required equality.
A factory-backed getter gives `MIST0640`. No tests were removed or moved
between tiers. Existing tests cover receiver replacement during argument
evaluation, abstract closings, nested tuple writes, one-sided reads and
proofs required on every loop exit.

No added field or settable property is assigned outside its declaration or
constructor. No compiler field uses thread-static, thread-local or async-local
state. The emitter names `AsyncLocal` in generated code. No owner document,
Storm source, sample, diagnostic text or baseline changed.

## Verification

The focused ledger passed 2,024 tests. The full ledger on the original
base passed 29,048, including all three new cases. SDK 10.0.113 built
the solution with zero warnings and errors. The solution format check
passed after removing an unused import.

The CLI comparison uses `d743b6b4a` before and after the compiler change,
before the import cleanup and rebase. Each executable ran with `--quiet`.
The two ordinary libraries built and `mist test` ran the five tests in
`Testing`. The CLI from this worktree was on the path for nested builds.

| Group | Projects | Exit 0 | Exit 1 | Other exits |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Staged facts | 39 | 14 | 25 | |
| Architecture | 16 | 6 | 10 | |

All 473 exit statuses and stderr streams matched. So did 472 stdout
streams. The external test runner's restore and test durations changed
from 139 and 11 ms to 151 and 15 ms. All five tests passed both times.
Both runs of `AllFeaturesV2` printed the 112,314 bytes of the baseline
with empty stderr. The four standalone samples without entry points
retained MIST0108.

After integrating the ownership and nested call changes on `693837982`,
the build and format check passed and all 29,058 tests passed. After rebasing
onto `874c76ffa`, the build again had zero warnings and errors, the format
check passed and all 29,069 tests passed.

## For the owner

None.
