# MIST-4713 — Cleanup after overloads and incoming tasks

MIST-4723 now refuses the declarations in `DropOverload` and `PureOverload` with `MIST0737` at the method name.

## Which call releases the receiver

Four flow readers had five tests of the name alone. All four now use
[`OwnedTypes.IsDrop`](../../../Source/Mist/ProgramAnalysis/OwnedTypes.cs),
the same parameterless instance method test as ownership checking.
`OwnedReceivers.Dropped` pairs that decision with the explicit receiver.

| Reader | Decision |
| --- | --- |
| `OwnedReceivers.Declared` and `TakesThis` | The release itself takes no second duty. Overloads follow their declared or inferred receiver tier. |
| `StepHandoffs.Receiver` | Only the explicit receiver of the release gets the drop role. |
| `RelevantHandoffs.Direct` | The release can hand on a receiver whose cleanup does not repeat. An overload passes its arguments normally. |
| `LocalLifetimes.TakesSelection` | An overload can transfer the chosen argument, including a binding local to one switch arm. |

The same predicate now gates the storage owner in `ScopeReleases` and
the existing storage checks there and in `LifetimeOwners`, `BodyLifetimes`
and `MemberWaits`. No flow reader tests the spelling independently.
Declaration admission, virtual dispatch and interface matching are unchanged.

## Which parameter owes cleanup

Two answers become one. Wait analysis read the open plan alone. Lowering
also checked the concrete type and could add an exit release by discipline.
[`ClosedReleases.Parameter`](../../../Source/Mist/ProgramAnalysis/Flow/ClosedReleases.cs)
now returns the entry state and release together. It applies the parameter
modifiers, retained input, projected ownership, flow and concrete cleanup
checks. `MemberWaits.Entry` follows the resulting release for the closed
type. `BodyLifetimes` supplies that answer to lowering and its checker via
`ReleaseDuties`, including the retained slots of a specialized call.

Under [structured concurrency §7.7](../../../specs/structured-concurrency/requirements.md#requirement-7-structured-concurrency-guarantee),
the caller remains responsible for a task passed as an argument.
`TaskHolders.EntryOf` uses the same task reference test for the closed
fallback and flow entry. An uncovered incoming task starts unowned and owes
nothing. A tracked replacement keeps its guarded release. A linear
`ValueTask` starts owned and still ends here unless handed on
([drop semantics §8](../../../specs/drop-semantics/requirements.md#requirement-8-valuetaskt-as-linear-type)).

## Correction programs

I ran the review programs from `92f4f7065` on main at `ee9e304c2`
and with the changes here using the .NET 10.0.113 CLI. Successful runs
have empty stderr. Refusals have empty stdout.

| Program | Before | After |
| --- | --- | --- |
| [DropOverload](../programs/DropOverload/Program.mist) | Exit 0, `7` | Exit 0, `7` then `release` |
| [PureOverload](../programs/PureOverload/Program.mist) | Exit 0, silent | Exit 1, `MIST0139` at 8,46 for dropping `t` at scope exit from pure method `Read` |
| [TaskReturn](../programs/TaskReturn/Program.mist) | Exit 1, two `MIST0003` errors | Exit 0, `7` |
| [OnlySelection](../programs/OnlySelection/Program.mist) | Exit 1, two `MIST0003` errors | Exit 0, silent |
| [DirectTask](../programs/DirectTask/Program.mist) | Exit 1, two `MIST0003` errors | Exit 0, silent |
| [UnusedTask](../programs/UnusedTask/Program.mist) | Exit 1, two `MIST0003` errors | Exit 0, silent |

The two errors in each task case came from `await task;` in a synchronous
`finally`. C# treated `await` as a missing type and `task` as a redeclaration.
The empty `Ignore` body now stays empty. The renamed controls
`OrdinaryCall` and `PureOrdinary` gave the expected output and refusal on
both builds.

## Tests and scope

Two Tier 1 cases check the owned receiver of an overload and the argument
handoff. Four Tier 2 cases check a borrowed receiver with a selected argument,
the impurity of the exit call, incoming and replaced tasks alongside a
linear value task, and a generic parameter whose cleanup can suspend for one
closing and stays with the caller for another. No tests were removed.

No new fields or settable properties are assigned outside a declaration or
constructor. The compiler has no thread-static, thread-local or async-local
fields. The emitter names `AsyncLocal` for generated code. No owner documents,
baselines or Storm files changed.

## For the owner

Should declaring an overload named `Drop` itself be refused?
[Drop semantics §2](../../../specs/drop-semantics/requirements.md#requirement-2-drop-method-declaration)
calls `Drop()` a “special method name” in §2.1 and says “The `Drop()` method
SHALL NOT accept any parameters” in §2.3. Section 2.8 requires exactly one
linear cleanup. The compiler still accepts both declarations in
[DropOverload](../programs/DropOverload/Program.mist). Only the first
performs cleanup.

```mist
public linear class Item
{
    public void Drop() { }
    public void Drop(int n) { }
}
```
