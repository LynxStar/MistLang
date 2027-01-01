# MIST-4684 — Calls on scope exit

## One release plan

Lifetime planning and purity both decided what a scope would release.
There is now one producer, `LocalLifetimes.Releases`. The 17 places in
`PurityJudge.Exits` that constructed an exit call became one expansion
of the values owed by a scope. Purity has zero producers. The two
selectors for direct handoffs in purity and flow became one in
`RelevantHandoffs`.

`ScopeReleases` shares the body's ordered handoffs with the lifetime
solver. The same index supplies held operands, argument loans with their
parameters, and receiver loans. A constructor chain has its own index
and plan. Covered locals use their acquisition and reachability. The
fallback for untracked holders still checks direct handoffs. A partial
handoff can leave a relevant parameter owing a release on another path.

Each call records holder identity, display name, site, local declaration
when present, reachability, wait status and target. `ReleaseCalls` still
expands a type or storage slot into targets. The cache preserves separate
declared and checked readings per member. Explicit tiers bypass it.

## Readers

| Reader | Input and decision |
| --- | --- |
| `ContextCalls.Walk` | All calls, including waits and unreachable releases. The declaration identifies the frame for the held context keys. |
| `PurityJudge.Walk` | Reached calls other than waits. The name and acquisition site anchor the refusal. Inference uses the same judge. |
| `ReadonlyInference` and `ReadonlyAnalyzer` | The same effects. Reporting keeps its existing distinct site and method pairs. |
| `HandlingCheck` | The same effects for context passage and unseen uses. |
| `HandedThroughout` | Direct release handoffs, with its all-path and property lending rules. |
| `ReplacedTasks` | Direct handoffs other than returns, subject to the task retained by the caller. |
| `TaskHolders` and `LocalLifetimes` | Release handoffs including index arguments. Passing a slot as an argument keeps the slot's own duty. |
| `LifetimeOwners` | The same held operands and loans that supply the release plan. |

`BodyWalker` supplies the shared scope boundary to these readers,
ownership and statement exit checks. Nested functions and async blocks
retain their own exits.

## Switch custody

`LifetimePlan.MatchedReleases` groups transfers by holder. An arm that
takes a temporary releases it through the binding. A path that leaves
the temporary with the switch uses the original holder. A switch with
no taking arm ends its temporary at the scrutinee. A mixed selection
keeps the individually held leaves. No independent scan adds a second
scrutinee release to a handoff.

A release can have several possible calls. For example, with an impure
`Token.Drop`, the following pure method has two diagnostic names at the
same pattern site.

```mist
public static pure int Read() { return Make() switch { var bound => 1 }; }
```

Both the base compiler at `6dbcf04bf` and the changed compiler reported
MIST0139 for `bound` and `matched temporary` at 9:60, with exit 1 and
identical stderr. These are alternative holders for one release.
Preserving all findings requires exposing both to the judge.

## Tests and state

One new Tier 2 case checks the shared temporary and its alternatives.
The existing resuming switch cases check that successive transfers
share one release and retain all three binding identities.
Two task payload cases moved from Tier 1 to Tier 2 because they walk
a hand-built body. Existing tests now ask lifetime planning directly
for releases and effects, including the survey's 22 exit cases. The
task cases also check replay of the wait and payload after an effects
query. Reachability tests check the holder and the flag on the full
record. No cases were deleted.

No added field or settable property is assigned outside its declaration
or constructor. No compiler field uses thread-static, thread-local or
async-local state. The emitter's string naming `AsyncLocal` describes
generated code.

No correction was requested or made. No reader was deferred and no
owner document, baseline or Storm source changed.

## CLI comparison

The .NET 10 CLI ran the 125 sample manifests, 293 staged programs,
39 staged facts programs and 13 architecture probes. The comparison
used `b4cc70a58` before and the exit changes on `158886ae6` after.
Both builds used `mist test` for Testing and `mist build` for the two
other libraries. All 470 exit statuses and stderr streams matched,
as did 469 stdout streams. Testing passed five tests both times.
Only its restore and test durations varied, from 106 to 153 ms and
from 8 to 17 ms.

AllFeaturesV2 produced the exact 112,314-byte baseline with empty
stderr. Four standalone samples without entry points still reported
MIST0108 — ClrRefReadonly, Tuples, TypeAliases and TypeUnions.

After rebasing onto `8ee89a56c`, all 13 architecture probes and the
additional switch probe still matched byte for byte. The full suite
passed before and after that rebase.

A fourteenth architecture probe, CompoundGetter, landed in
`17bb2d944`. On that revision and with the exit changes it gave exit 1,
empty stdout and the same MIST0272 at 15:19. All 14 architecture probes
matched on that rebase, bringing the comparison to 471 projects.

## For the owner

None.
