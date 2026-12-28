# MIST-4716 — Effects and rules

## Guarded releases

[GuardedDrops](../programs/GuardedDrops/) exits 1 with empty stdout and six
MIST0139 findings. At `ee9e304c2` the binding order was `first, last, inner`.
Restoring handoff order gives `first, inner, last` at (11,13), (11,54)
and (12,13), each immediately followed by `matched temporary` at the same
site. This matches the review's output for `b07769329`.

One lifetime plan still decides releases. In `Flow/LifetimePlan.Patterns.cs`,
`MatchedReleases` keeps the holder lookup for unmatched scrutinees and
expands alternatives in the original sequence of moves. In
`Flow/ScopeReleases.Temporaries.cs`, the exit readers now receive those
alternatives directly. A new Tier 2 test checks all six names across a
nested switch. The existing grouping tests still check holder identity.
