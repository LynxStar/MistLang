# MIST-4695 — Slot proofs in ownership

## One description

Eight functions in three files interpreted slot facts. One [`SlotProof`](../../../Source/Mist/ProgramAnalysis/Ownership/SlotProof.cs)
now records the storage path, local identity, known number and proof kind.
The ten storage properties of `Call` are gone. A call carries one typed
`StorageOperation` when needed. A move's retention destination travels
on the existing `Use`, with an explicit argument destination taking
precedence. Seven constructions of a retained-lease refusal in the
walk became one in [`StorageTransfer.Refuse`](../../../Source/Mist/ProgramAnalysis/Ownership/StorageTransfer.cs). Each operation keeps its
own missing evidence, site and wording.

## Readers

| Former reader | What it uses now |
| --- | --- |
| `ElementLocation`, `IndexKey` | `SlotIndices.Element` and `Resolve` identify the array and its index. Stores and preconditions accept an integral literal or the same non-ref local through identity conversions. |
| `SlotNumber`, `SlotIndices.Resolve` | A lender proof uses the constant or the exact value at that read. The first local lender query requests one replay per body root. No preliminary list of replacements and swaps is needed. |
| `SlotFactsOnBranch` | A successful simple type test produces `ProveSlot`. Method entry and the branch use `OwnershipState.Prove`. Absence permits overwrite. A fully untracked alternative permits only overwrite. A join intersects both guarantees. |
| `InvalidatesSlotFacts` | The ownership row identifies evaluations and runs that preserve guards. The table appends `InvalidateGuards` after other effects, including declarations, binding and scope exit. Unknown effects clear all guards. |
| `OwnershipWalk.Step` | `StorageTransfer.Enter` checks the required guard, restoration to the source field and obligations at release before ending grants. A missing guard still reports and continues. A failed restoration skips the call. |
| `OwnershipWalk.Run` | `Prepare` checks declared loan ancestry and stages slot changes. `Transfer` checks each retained move against its destination. `Complete` commits only fully admitted slot changes, forwards active loans, bounds a result by possible lenders and applies guard changes. |

The array contract distinguishes a guard on a name from a lender at a
number. Two locals containing zero do not share a guard. Reassigning
the guarded local invalidates it. A proven swap moves numbered identities
with their entries. An unknown index or mutable borrow loses those
identities while preserving restrictions on possible lenders. Displacing
into a binding requires the specific exclusive lender on every path.
Growth follows the forwarded loan and still owes the original field at
every exit. These decisions follow the [array contract](../../../specs/generic-discipline-and-borrow-contracts/array-contract.md)
and [generic discipline and borrow contracts](../../../specs/generic-discipline-and-borrow-contracts/requirements.md) Requirements 6 and 7.

No intervening operation gained permission. The 16 evaluation forms,
two run forms and exceptions for length, intrinsic comparisons and access
to the invoked member retain their previous treatment. No reader was
deferred. There are no language corrections or diagnostic changes.
No owner documents, sample baselines or Storm files changed.

## Tests and state

One Tier 1 case checks the direction of the implication from absence to
overwrite. Three Tier 2 cases compare an unchanged local, another local
with the same value and a reassigned local. The existing local-index
case checks both the local and the proven number at each read. The
provenance cases now use typed replacements and swaps. No tests were
removed or moved between tiers.

No new field or settable property has a writer outside construction or
initialization. No compiler field uses thread-static, thread-local or
async-local storage. The emitter names `AsyncLocal` in generated code.

## Compatibility checks

The five survey classes passed all 77 cases, including the four additions.
The .NET 10 CLI comparison uses `run --quiet`, `build --quiet` for the
two ordinary libraries and `test --quiet` for `Testing`. Nested C# builds
use the worktree CLI on `PATH`. The application projects run separately
from the libraries they rebuild.

The original comparison used `911735199` for 125 samples, 293 staged
programs, 39 staged facts programs and 15 architecture probes. All 472
exit codes and stderr streams matched. Only two timings from the external
test runner changed in stdout. The concurrent closed-context correction
changed `PureQualifiedSlotContext` and added `PureQualifiedSlotContextMismatch`.
All 16 architecture probes were therefore measured again on `37b4382a5`
before applying the slot changes.

The CLI built at `6ae83de7c` matched the 457 sample and staged
projects on `911735199` and the 16 architecture probes on `37b4382a5`.
All 473 exit codes and stderr streams matched. Of 473 stdout streams,
472 matched byte for byte. In `Testing` the restore time changed from
184 to 223 ms and the duration from 101 to 122 ms. All five tests passed
both times. `AllFeaturesV2` matched all 116,177 bytes of the Windows
checkout baseline, with empty stderr. Four standalone samples without
entry points still reported MIST0108. These were `ClrRefReadonly`,
`Tuples`, `TypeAliases` and `TypeUnions`.

## For the owner

None.
