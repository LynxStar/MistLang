# Union entry

## What the conversion carries

Two consumers used to build candidate lists. Ownership had 20 methods in
`UsesTable.PatternEntries` and conversion logic in `Carried`, `CanBe` and
`Covers`. `TupleEntry` separately paired elements, checked conversions and
compared candidates. Both now read `UnionConversion` in Stage 4 binding.
None of the 23 methods in the ownership survey plans a conversion in
ownership any more.

The input is a bound value and its destination. The conversion belongs to
that pair because the same expression can meet several destinations.
Each entry retains the declared constituent, its runtime shape and one of
three outcomes. A selected member excludes the others. Without a winner,
every candidate that cannot be excluded stays possible, even if only one
remains. The literal's recorded choice takes precedence. Values with
different union tags can have the same runtime shape.

`UnionRepresentation` in the Stage 4 ambient provider's `Conversions`
directory is the one place this plan asks about representation. Both
readers reach it through the model contract `IEmittedConversions.Unions`.
Model-only proof queries with no interner keep all unbound entries
possible. The provider uses
`ConversionEvidence` from the concurrent argument conversion work. A
possible conversion keeps a candidate alive. Only proven conversions
can establish a unique narrowest member. The provider handles spelling,
constants, reachable bases, variance, substituted declarations and the
6 tuple and 11 array contracts. It uses the existing `EmittedType` and `StandardConversion`
relations for ambiguity. A Standard declaration that stands for a .NET
type cannot by itself prove or disprove a runtime conversion. No analysis
code calls the emitter.

## Readers

- `ConvertedValue` follows each arm, coalescing operand, cast and tuple
  position through the selected or still possible shapes. It preserves
  the original source for ownership and keeps a boxed union intact.
- `UsesTable.SharedBy` still decides whether a name would share an owned
  value. It supplies the ownership facts to `PatternExposure`, which
  checks the name, including array covariance, constraints and distinct
  tags. Pattern traversal stays with the row.
- `TupleEntry` reads the conversion's element and slot pairs through
  `TupleChoices`. A slot can accept a value freely or require proof of
  a predicate. `TupleRefinementSites` passes those choices on to
  `RefinementAnalyzer` for the final check. The flow proof and the
  diagnostic stay in Stage 5.
- `PlainConstituent` shares the base conversion relation. Its decisions
  about where a plain member needs to be named are unchanged.

Runtime selection and proof have different obligations. For example, with
`type Small = int < 10;`, a stored `(IPoke, int)` going to
`(IPoke, Small) | (IPoke, long)` matches the first representation exactly.
Without evidence for `Small`, the proof still needs the second alternative.
Filtering out all but the runtime winner would lose it. Likewise, several
fitting tuples can leave the proof's element destination unsettled even
when the runtime conversion selects the narrowest. Both decisions are
preserved. The binder's overload policy, ordinary value lowering and
the winning member are unchanged.

## Checks

No corrections, diagnostic edits, owner document edits, Storm changes or
baseline changes. The comparison uses the built CLI for each project,
including refusals, and checks exit status, stdout and stderr. Libraries
build, `Testing` runs under `mist test` and `AllFeaturesV2` also compares
against its checked-in output.

The comparison covered 125 sample projects, 293 staged programs, 39
staged facts programs and 13 architecture programs. The architecture
programs were compared against main after each group landed.
All 470 exit codes and stderr streams matched. The only stdout differences
were the restore and test durations in the external test runner for
`Testing`. All five tests passed on both runs. `AllFeaturesV2` matched
the baseline byte for byte.

Of the survey's 137 Tier 2 route cases, 100 remain there, including the
three sharing decisions. The 37 cases removed from that tier now check
conversion or representation directly. Tier 1 gains 44 cases, including both
declaration orders, constants, variance, indistinguishable members,
Standard substitutions, a sole uncertain candidate, missing representation
evidence and an unproved refined winner. No tests above Tier 2 changed.

No new fields or settable properties have writers outside initialization
or a constructor. No thread-local or async-local compiler fields exist.

## For the owner

The stored tuple example above illustrates why the proof destination may
differ from the runtime winner. Type unions Requirement 6 covers admission
and order independence. Runtime dependent values Requirement 2.8 distinguishes
literal elements from stored values. Neither requires using the runtime
winner as the sole proof candidate. This change preserves both answers.
There is no outstanding decision for this change.