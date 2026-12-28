# MIST-4702 — Calls and captures of nested bodies

At `d743b6b4a`, five functions in three files built three inventories for
proofs. They now read one [NestedCalls](../../../Source/Mist/ProgramAnalysis/Flow/NestedCalls.cs)
per root graph through `FlowGraphs.NestedOf`. Both ownership readings share
that graph and its lazy inventory. The inventory indexes declarations before
resolving references so a call can precede its declaration.

[NestedBodies](../../../Source/Mist/ProgramAnalysis/Flow/NestedBodies.cs)
supplies the source side of that inventory. Each use records what the
invocation selected, which local method the call or conversion names,
which declaration a method reference identifies and what can escape.
Each closure has its own names, outer reads, stores and captured writes.
The graph associates evaluations with these uses and records which
launches have a path from entry. `Follow` visits each target once even
when sibling functions call each other.

## Readers

| Previous lookup | What the reader uses |
| --- | --- |
| `BodyHolders.Functions` | `Source.Scopes` supplies parameters, own names, reads, writes and selected callees. The write fixed point starts with private copies of the captured writes. It still includes source calls after a return and bodies with no callers. |
| `OptionalBodies.Index` | The graph inventory maps each introducer to its body. `NarrowedIn` includes narrowed locals in descendants. |
| `OptionalBodies.ClosureAt` | `ReferencesIn` gives declaration, creation and method reference sites. Replay selects sites with possible incoming facts. `Follow` uses those edges when propagating clears and fills. |
| `NestedEntries.LaunchOf` | `LaunchAt` identifies a lambda or async block at creation and a local function at invocation or conversion. Calls through a closed method retain exact method identity here. Reference and write lookups use the source declaration. |
| `NestedEntries.LaunchedBy` | `LaunchedBy` follows reachable launches within the graph being judged. The reader selects targets needing immutable entry facts or lent objects. An uncalled declaration still receives its declaration facts or the uncalled lending state. |

`UnseenWrites` uses the same captures for ordinary stores and for the
solver's subsets of optional stores. `ReadingFunctions` and `ObjectReach`
use the recorded escapes, calls outside the closure, outer reads and
stores. A function converted to a value can run later even when it also
has a direct caller. A lifted async operand still contributes to escape
analysis without introducing a separate graph.

No reader was deferred. No correction was specified or made. Diagnostic
text, owner documents, sample baselines and Storm sources are unchanged.

## Tests and state

Four Tier 2 cases in `NestedCallsTests` use hand-built bodies. They cover
a cycle with a direct call and an escaping function, a sibling reached
through a conversion across a scope boundary, a dead call and an uncalled
writer, and a closed method's identity at entry. No tests were removed
or moved, and none were added at other tiers.

No added field or settable property has a writer outside initialization
or construction. The compiler has no thread-static, thread-local or
async-local field. The emitter names `AsyncLocal` in generated code.

## Compatibility

The .NET 10 CLI ran executables and built libraries under `--quiet` on
`d743b6b4a` and with this change on that base. All 473 projects kept
their exit status, stdout and stderr byte for byte.

| Group | Projects | Exit 0 | Exit 1 | Other |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Staged facts | 39 | 14 | 25 | |
| Architecture | 16 | 6 | 10 | |

Both `AllFeaturesV2` runs matched all 112,314 bytes of the baseline with
empty stderr. The four standalone samples without entry points kept
MIST0108. Separate `mist test` runs on `Testing` passed all five cases
both times. Only the external runner's restore time varied, from 112 to
106 ms.

SDK 10.0.113 built the solution with zero warnings and errors. The format
check passed and the full ledger recorded 29,049 passes before rebasing.
After the rebase onto `fa42272b7`, the solution built with zero warnings
and errors, the format check passed and all 29,055 tests passed.

## For the owner

None.
