# MIST-4723 Drop declarations with parameters

Stage 5 had zero declaration checks for Drop semantics Requirement 2.3.
The declaration-shape analyzer now has one decision for methods written in
Mist. It reads the same method lists it uses for signature checks on types
and in extension blocks. Abstract slots share the type list path. The
reporter uses the name token's span and the declaration's existing source
provenance. Imported CLR members have no Mist method declaration. Local
functions sit in bodies and do not enter the member lists.

Cleanup discovery, synthesis, slot filling, ownership, flow, and emission
continue to read their existing parameterless cleanup decision. The one new
fixed declaration error is `MIST0737`. The diagnostics crosswalk has one
new row for it, with the coordinator's stated exception for that row.
The operator also approved regenerating the book's diagnostic catalog.
The generator added one row for `MIST0737`.

## Before and after

I used the CLI built with .NET SDK 10.0.113. The before build was
`648c11f0a03628df48c34382ba3446e998a4cf09`. Positions below are
one-based line and column. Successes have empty stderr and refusals have
empty stdout.

| Program | Before | After |
| --- | --- | --- |
| [DropParameters](../programs/DropParameters/Program.mist) | Exit 0, silent | Exit 1, four `MIST0737` errors at the instance name (3,17), static name (8,24), extension name (13,17), and abstract slot name (18,10). The parameterless control produces no error. |
| [DropOverload](../programs/DropOverload/Program.mist) | Exit 0, prints `7` then `release` | Exit 1, `MIST0737` at (6,17) |
| [PureOverload](../programs/PureOverload/Program.mist) | Exit 1, `MIST0139` at (8,46) | Exit 1, `MIST0737` at (4,22) and the same `MIST0139` |
| `OrdinaryCall` | Exit 0, prints `7` then `release` | Same |
| `PureOrdinary` | Exit 1, `MIST0139` at (8,46) | Same |
| Method-local `int Drop(int value)` | Exit 0, prints `37` | Same |
| Imported CLR `int Drop(int value)` | Exit 0, prints `42` | Same |

The two ordinary-call controls were recreated in scratch by renaming the
parameterized methods and their call sites in the two overload programs.

The comparison covered 495 runs on each build, including 125 sample
projects, 293 staged probes, 39 staged facts probes, 35 architecture
probes, and the three scratch Mist controls. The four waiting-receiver
probes used the documented CLR fixture. The only differences outside the
three corrected programs were test runner and restore timings for
`Testing`, which passed all five tests on both builds. AllFeaturesV2
matched the committed 112,314-byte output baseline.

## Tests

Six Tier 1 cases cover the decision on instance methods, static methods,
extension methods, abstract slots, parameterless declarations, and imported
members. Four Tier 2 cases pin the exact name range and verify the analyzer
reaches each relevant method list. The existing Tier 1 diagnostic text
freeze test pins the new message. No tests were added at Tiers 3–6.

Of the MIST-4713 tests, one Tier 1 owned-receiver case was removed because
the existing owned-receiver theory already covers the reachable decision.
The other Tier 1 case still checks an ordinary call's argument-only
handoff. One Tier 2 case still checks that an ordinary call borrows its
receiver and takes the selected argument. The other Tier 2 case still
checks the impure exit cleanup after a pure member call. Those three cases
now use admissible method names.

No fields or settable properties were added. No thread-static, thread-local,
or async-local field exists in checked-in compiler source. The emitter's
reference to `AsyncLocal` names a type in generated code.

## For the owner

No open language questions.
