# MIST-4715 Proof replay and its readers

## Restoring the declaration request

At `ee9e304c2`, `RefinementAnalyzer.Requests.cs:81` used
`SourceBinding.Of` (`Content/SourceBinding.cs:15`), which needs a source.
The same planner now distinguishes an absent request from a replay-only
request. A refined local without an initializer makes the solver determine
which nested bodies were launched. It has no value to check. Local functions
keep their own entry rule.

Three new Tier 2 rows in `RefinedPositionProofTests` build the bodies by hand.
Before the correction only the uninitialized row failed. No tests were removed.
The CLI produced empty stdout throughout. Success also had empty stderr.
Both diagnostics read `Value '0' does not satisfy refinement '>= 1' on type 'Pos'.`

| Program | Before | After |
| --- | --- | --- |
| [DeadLocal](../programs/DeadLocal/Program.mist) | 1, MIST0271 at 12:33 | 0 |
| [DeadOnly](../programs/DeadOnly/Program.mist) | 1, MIST0271 at 11:33 | 1, MIST0271 at 11:33 |
| [DeadInitialized](../programs/DeadInitialized/Program.mist) | 0 | 0 |

## For the owner

Should a lambda that can never be launched still have its result checked?
[Refinement types §8.4](../../../specs/refinement-types/requirements.md)
requires checking a refined return “using the same rules as variable assignment”.
[Flow-sensitive inference §2](../../../specs/flow-sensitive-refinement-inference/requirements.md)
takes facts from “a condition on the current path”. Neither says whether a
lambda in an unreachable branch gets an independent entry. With
`type Pos = int > 0;`, the three programs above differ only here.

```mist
if (false) { Pos x;     func<Pos> f = () => 0; }
if (false) {            func<Pos> f = () => 0; }
if (false) { Pos x = 1; func<Pos> f = () => 0; }
```

Only the middle one is refused. Without another proof request, the enclosing
body skips replay and the nested lambda is checked. This preserves the
existing distinction pending a language decision.
