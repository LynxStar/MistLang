# Declared and checked ownership in flow analysis

## How to request a reading

Use `graphs.WithOwnership(OwnershipReading.Declared)` for provisional work and
`graphs.WithOwnership(OwnershipReading.Checked)` for the published answers. Pass
the returned `FlowGraphs` to the whole operation, including any deferred work.
Both readers share the same compilation cache and the same graph for each body.

Four members used to coordinate through the thread making the ownership check.
`Made` recorded that thread, `Check` compared it with the caller, and `Tiers` and
`ExitsOf` relied on the result. There are now zero thread IDs and one immutable
choice per reader. `Made` is gone. The shared cache accepts the choice explicitly.
A declared read never starts the check and stays declared after publication.
A checked read can demand the single result. The guard on the initialization
lock rejects recursive construction and never selects a tier.

There is still one exit cache per body. Its key pairs member identity with the
requested reading. `ExitsOf` supplies the corresponding tiers to the drop producer.
A checked request therefore computes its own sequence even if the same member
already has a partially or fully read declared sequence.

## Readers

| Reader | Input |
| --- | --- |
| `ProgramAnalysisRunner` | Selects checked ownership for the analysis contexts, ordinary purity inference and downstream emission. |
| `OwnershipResults.Of` | Selects declared ownership for both the signature pass and the purity inference that supplies its promises. The pass still passes its evolving signatures directly to body checks. |
| `PurityJudge.ExitDrops` | Gets local tiers from the selected exit reader and switch field owners from the same view. Purity, readonly, handling and context checks pass their view through to it. |
| `LocalLifetimes`, `LifetimeOwners` | Use the selected local tiers for lifetime planning. The plan also reads switch field owners from the selected check. |
| `LentValues` | Reads local tiers, clone decisions, receiver levels and switch field owners from the selected view. |
| `FreshReceivers`, `CloneCalls`, `CopyCalls` | Read clone decisions from that view. |
| `Origins` and its referent analysis | Read signatures, receiver levels and loan information from that view. |
| `ContextCalls`, `HandlingCheck`, `ReleaseCalls` | Use the selected tiers for context and scope ownership. |

Explicit tier or signature inputs retain precedence. A caller supplying its own
tiers still bypasses the exit cache. Detached graphs have no program to check
and keep no exit sequences. No reader was left on a thread-dependent path.
No language decision, diagnostic or sample correction was requested or made.

## Proof

One Tier 2 case added, none removed at any tier. The new case exercises the
re-entry guard and a subsequent successful check. Three existing Tier 2 cases
now cover separate replay of declared and checked exits, stable declared tiers
before, during and after publication, and a deferred exit over an inferred loan.
On that hand-built body the declared exit drops `alias` even when enumerated
after publication. The checked exit drops `original`.

No new fields or settable properties are assigned outside construction or
initialization. The shared cache retains the existing lazy values. No
thread-static, thread-local or async-local field is used.

## For the owner

None.
