# One reading of a switch pattern

MIST-4665 brings six interpretations in five files into one Stage 5 description,
`PatternReading`. The two recursive splits of alternatives become one. The selected
tuple case in the exhaustiveness analyzer goes from one to zero.

## What the readers use

`PatternReading.Of` takes the bound pattern and the input type. It keeps the original
test for the value algebras and records its comparison or type head, any safe narrowing,
and the parts being tested. A property part keeps its storage identity and the input
type of its own pattern. On an optional, the same reading can require a check of the
present value and give no coverage of absence.

| Former reader | Decision using the reading |
| --- | --- |
| `PatternAnalyzer.Covers` | `ArmFinding` compares the unguarded readings with the judged arm. `Covers` checks the type and constituent or the typed literal. `MatchedValues` still handles exact sets. |
| `NarrowedArms.Read` | `Within.Project` uses the head, member storage, tuple positions and list prefix and suffix to express the arm in the judged space. |
| `ConstituentCoverage.Of` | `Reach` distinguishes whole, no coverage, further checks and unknown. A plain narrower type can match some values but gives no guarantee for the whole constituent. |
| `FiniteCoverage.Read` | The witness search takes elements, intersections and choices from readings. Selected leaves use the same constituent query. An unknown arm stays in the search and can prevent a verdict. |
| `ExhaustivenessAnalyzer.Misses` | Each constituent asks every alternative for its reach. An arm selecting one tuple gives whole coverage there and none elsewhere. A nested product still examines the elements. |
| `ExhaustivenessAnalyzer.Flatten` | Both questions use `Alternatives`. The judged arm keeps failed alternatives. Earlier evidence can omit an unreadable alternative at a narrowed position. Negation requires an exact reading because omitting an alternative would enlarge coverage. |

## Decisions and limits

Switch expressions requirements 6.5 and 7.6 settle guards and the trailing
catch-all. A guarded arm can be judged but gives no coverage. Only an earlier
unguarded catch-all rules out a later catch-all. The limits remain 8 examples,
512 boxes, 20,000 cells and 64 constituent selections. No language correction
or diagnostic change is part of this work.

The type-error walk and projection of actual reads retain their own traversal.
The value algebras retain their distinct domains. For example, completeness
can count declared enum variants while reachability must allow arms emitted
as equality guards. The shared description is local to each analysis and
requires no cache or communication between analyzer runs.

## Verification

The survey's 315 reachability and 232 completeness cases pass on both sides.
The class filter ran 727 cases before and 730 after. No cases were removed.
The 22 direct constituent cases now exercise the shared reading. Four of them
distinguish unknown from a known structural check. Three Tier 1 tests were added.

- A property reading keeps the tested member, its input type and the gap at absence.
- A tuple selected in a nested disjunction receives the coverage of an arm alternative.
  A tuple inside another product still needs checking.
- The independent containment oracle enumerates all four Boolean pairs. Nine
  positional patterns and a catch-all give 55 sets of one or two earlier arms
  against ten later arms, or 550 comparisons. Explicit tests for open types,
  wide integers, unbounded lists, guards and reporting sites remain.

No field or settable property was added that is assigned outside its declaration
or constructor. No thread-static, thread-local or async-local field was found in
tracked `Source/Mist` code. No owner document or baseline changed.

## For the owner

None.
