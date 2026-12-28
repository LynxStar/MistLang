# MIST-4680 — Member uses in source

## One description per analysis scope

Two `Analyze` switches and two `JudgeCounted` helpers identified the
same seven forms of use. Both rules built a receiver index. Each found
the implicit reads of a from-end index, a slice and a list pattern.

[`SourceUse.MembersIn`](../../../Source/Mist/ProgramAnalysis/Content/SourceUse.Members.cs)
now supplies both rules. The runner builds **one list and one receiver
index** per scope. Neither rule has a separate member discovery switch
or counted-read helper. The runner passes the list in source order to
each analyzer through `AnalysisContext.MemberUses`. It retains the
expressions a diagnostic is about, so each rule checks the current
failure evidence when reporting.

| Source | What the shared description supplies |
| --- | --- |
| Member access and bare property reference | The selected field or property, effective receiver, access direction and whether the use is through self |
| Indexer | The selected indexer followed by a read of its implicit count, even for a store |
| Slice and list pattern | The distinct declared members in `CountedReads.Declared` order, including slice methods |
| Initializer assignment and property subpattern | A write on the constructed type or a read on the narrowed type, with the entry or part as the site and no failure inputs |

The brief requires source checks even on unreachable paths. The
description uses the effects rules' `SourceUse`, including `Access`,
`Entry`, `List` and the selected calls. It keeps a use when an accessor
is missing or when a discard skips execution. `Runs` and `PotentialCalls`
keep their existing meanings.

## Readers and limits

- `AccessibilityAnalyzer` checks the written name and uses the lookup
  owner when the declaration lacks one. It also consumes fields, calls,
  method references and creations in order. Protected access still uses
  the effective receiver. Construction has its own access domain.
  A count reached through an indexer without a declaring type remains
  outside that visibility check. Predicate exposure uses the same
  description over the predicate's own nodes and retains its narrower
  scope and failure policy.
- `AccessorAnalyzer` checks the selected property or indexer using
  its declaration name, owner and accessor pair. It still decides
  initialization and backing-field privileges from the construction
  frame, nested bodies and access through self. Extension writes keep
  their dedicated diagnostic. Extension visibility still depends on
  the separate block and hidden-type checks.

No language correction was requested or made. There is no correction
program. Diagnostic text and owner documents are unchanged.

## Tests and state

Four Tier 2 cases added to `SourceUseTests` cover a from-end store,
a discarded property with no getter, an initializer without a setter
beside a failed entry, and shared count identity across list reads
and a slice. No tests removed or changed tier. The focused run passed
371 cases, including all 35 `AccessorSiteTests` and the six visibility
and four getter cases in `CountedReadRuleTests`.

Fields or settable properties added and assigned outside their
declaration or constructor — none. No tracked compiler field uses
thread-static, thread-local or async-local state. The string
`AsyncLocal` in `TreeBuilder.Contexts.cs` names an emitted type.

## CLI checks

The comparison uses .NET 10 builds of `6dbcf04bf` and that same base
with the six-file source and test change, before rebasing.

A temporary refusal probe read a private getter and placed three
other uses inside `if (false)`. Both builds exited 1 with empty
stdout and identical stderr. In order, the diagnostics were
`MIST0159` at 17:26 (private property), `MIST0216` at 14:26 (private
getter), `MIST0214` at 18:26 (missing getter), and `MIST0215` at
19:18 (missing setter). This checks rule order as well as the use of
unreachable source.

Both `AllFeaturesV2` runs exited 0 with empty stderr and matched the
112,314-byte baseline. Both `mist test` runs on `Testing` passed five
cases. Only the runner timings differed, with restore at 150 and
152 ms and test duration at 17 and 15 ms.

All 470 `mist run --quiet` comparisons matched byte for byte on
stdout and stderr, with identical exit statuses.

| Directory | Projects | Exit statuses on each build |
| --- | ---: | --- |
| `samples` | 125 | 118 successes, three MIST0450 library refusals and four MIST0108 missing entry points |
| `spikes/backend/staged/programs` | 293 | 250 exited 0, 41 exited 1, one exited 7 and one exited 134 |
| `spikes/backend/staged/facts/programs` | 39 | 14 exited 0 and 25 exited 1 |
| `spikes/architecture/programs` | 13 | Five exited 0 and eight exited 1 |

The three libraries and `AllFeaturesV2` also built with exit 0 and
empty output on both builds.

After rebasing onto `17bb2d944`, all 14 architecture programs matched
on both streams and exit status. The new `CompoundGetter` program was
compared against a clean CLI build of that revision. Both runs exited
1 with empty stdout and the same MIST0272 at 15:19. This brings
coverage to 471 projects. The four-diagnostic probe also matched.

## For the owner

None.
