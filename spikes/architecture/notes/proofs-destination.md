# MIST-4678 — Choosing a refinement destination

An unproven integer can enter `Positive | int` through `int`. The factory
already knows how to enter that member. The proof now returns `int` as the
selection and leaves the emission hint empty. In `Small | long`, where
`Small` refines `int`, the same value can require an explicit `long` hint.
Keeping these two answers separate preserves both decisions.

## One choice per obligation

At `8ee89a56c`, six functions in four files included two candidate filters,
two implementations of satisfaction and a second proof pass to record the
entry. [RefinementDestination.Bind](../../../Source/Mist/ProgramAnalysis/Rules/RefinementDestination.cs)
now supplies one filter. [RefinementDecision.Choose](../../../Source/Mist/ProgramAnalysis/Rules/RefinementDecision.cs)
checks each candidate it visits once. There is one evidence check and
no second pass through the prover. A refusal retains the failed candidate,
known values, proof result and any literal that violated the predicate.
A declaration already refused has its own status and draws no further finding.

| Reader | Input and decision |
| --- | --- |
| `RefinementDecision.Judge` and `Satisfies` | Read the choice with the supplied literal, real and integral knowledge. The diagnostic adapter preserves the distinction between a violation, a missing proof and a weaker source refinement. |
| `NeedRefinement` | Uses the effective type and entry policy already supplied by `ClosingSites.TargetOf` for shared value destinations. Other positions retain their bound target. Flow supplies the proof and the interpretation of symbolic bounds. The first exhaustion outranks an earlier missing proof. |
| Entry recording | `EnterProven` is gone. Only a choice needing an explicit entry calls `Enter` or `EnterPresent`. An optional payload is still checked only when there is no direct refined candidate and the position permits plain entry. |
| `NeedStored` | A stored tuple element cannot be redirected to another proven member. If a different member holds, the check uses the evidence for the type-selected member and reports against that member. |
| `Meets` and `TupleEntry.Of` | A slot already paired by the conversion is checked directly. Tuple choice keeps the first failing slot of the preferred tuple instead of calling the proof callback again. |
| `NeedSlot`, `ProvesFromEnd` and `EntersBounds` | Computed positions use the same type filter without a written constant. The from-end shortcut still requires a symbolic proof. A written index can also use a fitting constant. |
| `RefinementFindings` | Literal diagnostics consume the violating literal. Integral diagnostics use the same violation check on the requirement as stated for reporting, where only exact member limits can establish a violation. |

## Limits

The conversion supplies its declared entries and slot reachability.
The proof filter still requires an identity or implicit conversion of
unrefined types, or a fitting constant. A runtime winner can erase a
predicate, so a member reachable by naming it explicitly remains a proof
alternative. Tuple choices reuse the bound conversion. The existing
plain-member preference and factory rules decide which entry needs naming.
Anonymous constraints with symbolic bounds keep their direct requirement
check. No language correction, diagnostic text change, owner document
edit, Storm change or sample edit was needed.

The SDK 10.0.403 format check also required parentheses around
`readings is not null` in `IndexTarget.cs`. This makes the existing
precedence explicit. No added field or settable property is written
outside initialization or a constructor. No tracked compiler field is
thread-static, thread-local or async-local. The emitter uses the name
`AsyncLocal` for a type in generated code.

## Verification

Five Tier 1 cases cover the plain choice without a hint, one proof per
candidate when naming an alternative, first exhaustion, a refused
declaration and a violating literal. One existing Tier 2 reporting fixture
supplies the violation directly. No tests were removed or changed in tier.
The focused run passed all 2,232 cases. On top of `b85908df4` the full
suite passed all 29,144 cases, the build had zero warnings and errors
and the solution format check passed.

The built CLI produced identical exit statuses, stdout and stderr for all
472 projects. Executables ran and libraries built. The first 470 comparisons
use `8ee89a56c` and the proof change on `56038ed1a` before import and
parentheses cleanup. The concurrent `CompoundGetter` program uses
`17bb2d944` with and without this change. Both runs reported MIST0272 at
line 15, column 19 and exited 1. The same comparison on `3c24fbc57`
for `CompoundReceiver` preserved MIST0272 at line 14, column 38,
including the failing case for `a.x`.

| Group | Projects | Exit 0 | Exit 1 | Other exits |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 3762504530 on Windows |
| Staged facts | 39 | 14 | 25 | |
| Architecture | 15 | 5 | 10 | |

The four samples without an entry point retained MIST0108. Nested C#
builds used this checkout's CLI on the path. The C# bridge ran separately
from the build of its shared library to avoid concurrent writes to
`Lib.dll`. `AllFeaturesV2` matched all 116,177 bytes of the Windows
checkout's baseline with empty stderr. The additional `mist test` command
passed all five `Testing` cases on each build. Only the external runner's
restore and test times changed, from 180 and 86 ms to 185 and 97 ms.

## For the owner

None.