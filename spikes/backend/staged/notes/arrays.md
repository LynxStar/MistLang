# Arrays, spans and element access

MIST-4604 compares `8663bd457` with `227321e27` on `spike/staged-arrays`.
The staged emitter lowers 775 more statements in the composed sample.
All previously lowered bodies still lower. Six more samples run as their
own projects and match standard.

## Where the five refusals went

The middle columns count bodies and the statements in those bodies.
“Freed” follows the same closed keys from the original row. The last
column counts occurrences of that refusal by body in the new census.
Rows overlap.

| Original refusal | Status | Before | Freed | Still reporting it |
| --- | --- | ---: | ---: | ---: |
| `type: array or span` | Brought over | 114 / 1,095 | 63 / 444 | 0 |
| `expression: ElementReadExpression` | Partly | 25 / 129 | 0 / 0 | 25 |
| `assignment: target IndexExpression` | Partly | 21 / 581 | 0 / 0 | 21 |
| `foreach over a non-array or converted element` | Partly | 21 / 501 | 7 / 150 | 3 |
| `expression: StackallocExpression` | Partly | 11 / 256 | 6 / 121 | 0 |

* **Types.** The old test admitted a heap array of a nongeneric member
  type and a writable span of a primitive. Reach now follows the element
  recursively. Storage keeps the element type, erases the length, preserves
  view mutability and prints stack-only holders as `ref struct`. A jagged
  allocation sizes the outer dimension. Of the 51 bodies still refused,
  18 use optionals of ownership-qualified values, 12 need absence in a
  wider union, 12 need unsupported optional patterns and 11 need other
  generic constructions. Getting through the sequence type check does
  not guarantee a layout for every element.
* **Projected reads.** A converted iteration variable takes its input
  from the single successful current read. The conversion uses that
  temporary by bound identity. All 25 original cases also report
  `ResultPropagationExpression`. `ResultPropagationBinder` supplies an
  `ElementReadExpression` for the failure payload. Those cases still
  need result propagation. Tuple deconstruction remains outside this work.
* **Locations.** `FlowPlace` identifies direct storage and orders the
  holder and index. Reads, writes and compound updates reuse the same
  settled location, including from-end indices. Range reads copy arrays
  and alias spans. List patterns check the required length before
  reading a suffix or slicing. Of the 21 remaining indexed assignments,
  18 also report an unsupported indexer getter. The other three write
  an immutable-array builder, `Rack` and a derived list. Accessor setters
  belong to the properties and indexers task.
* **Iteration.** Arrays, spans and strings use counted loops. A member
  sequence uses the selected get, advance and current members, with
  selected cleanup on exit. The three remaining refusals are flags loops
  in `ClrFlags` and `PackedTypes`. Other obstacles include unsupported
  properties, generic constructions and enums. The body of
  `Iterators.Program.RunDemo` lowers, but nested enumerator declarations
  still prevent a whole run. Member iteration is checked in the census,
  with no end-to-end claim for those declarations. A cleanup that yields
  another value is refused.
* **Allocation.** An element capture precedes the single size read.
  A wide stack size takes a checked conversion to C# `int`. The lowering
  fills simple dependent slots from one stamp, using a writable temporary
  before exposing a readonly view. An explicit initializer on a dependent
  stamp is still refused, as in `ClosingEvaluation.BodyOrder`. Other
  remaining obstacles include dependent type tests and unknown types.
  An array constructor with an initializer evaluates the function once
  and calls it in ascending order, once per element.

The only extension support added is the supplied, length-preserving
`AsSpan()` projection. No Mist extension blocks, user indexer setters,
nested declarations or enum representations were added.

## Census and cost

I ran the [census commands](../CENSUS.md#reproduce) twice with separate
TSVs and compared the owner, member and origin of every body. This
measures stages 1 through 4. `StagedProgram.Build` routes every built
body through `BodyCheck.Lower`, which requires both shape and path checks.
A refused body contributes no new reach. Whole-project comparisons below
exercise the later stages.

| Measure | Before | After |
| --- | ---: | ---: |
| Bodies reached | 2,148 | 2,228 |
| Bodies lowered | 1,486 | 1,623 |
| Bodies refused | 662 | 605 |
| Statements reached | 10,436 | 10,701 |
| Statements lowered | 3,473 | 4,248 |
| Statements refused | 6,963 | 6,453 |
| Check rejections / crashes | 0 / 0 | 0 / 0 |
| Waiting members | 71 | 75 |
| Distinct body blockers / declaration refusals | 291 / 344 | 283 / 346 |

Of the original bodies, 76 with 599 statements went from refused to
lowered. The queue reached 80 additional bodies, of which 61 with 176
statements lowered. Of the 173 distinct bodies in the five rows, 70 with
506 statements now lower. The other 103 contain 1,400 statements.
Across the whole census the largest remaining blockers are generic
construction (93 bodies), properties without standalone getters (69),
result construction (57) and enum types (49).

`git diff --numstat 8663bd457 227321e27` gives 387 additions and 83
deletions under `Staged/`, and 81 additions and 13 deletions under
`ProgramAnalysis/`. Together that is 468 added lines, or **0.60 added
lines per additional lowered statement**. Net growth is 372 lines,
or 0.48 per statement. Tests, programs and notes are excluded.

## Design checks

1. No missing answer forced a stage to decide program behaviour.
   `FlowContent` orders bounds and captures, describes the stamp and
   initializer fill, and links the successful current read to its binding.
   `ValueConversions` answers which views can widen. The existing
   `BodyContent` and `ConversionFacts` doors supply these answers.
2. No rule needed a parent expression or a source position. A bound
   range has ordered endpoints even when stored in a local. A stack
   allocation has its bound view type before lowering. The same
   `ElementPlace` serves a read, write or receiver.
3. No forbidden dependency or state was needed. The two searches in
   [STAGES.md](../STAGES.md#the-facts-interface) found only 19
   `using Mist.ProgramAnalysis.Content;` lines outside `Facts/`, and
   zero old-emitter imports or thread-static declarations. The new
   dictionaries are per allocation and keyed by bound captures.

## Observable output

| New program | Output in order on both pipelines |
| --- | --- |
| `ArrayFactory` | `0`, `1`, `2`, `10`, `99`, `12`, `entry 0`, `entry 1`, `entry 2`, `e`, `n`, `d` |
| `ArrayConverted` | `convert 1`, `11`, `convert 2`, `12` |
| `ArrayViews` | `10`, `77`, `30`, `42`, `20` |
| `ArrayStamp` | `size`, `9`, `0`, `0` |
| `ArraySizes` | `2 3 4 2 7` |
| `ArraySlots` | `4 4 4`, `6 6 6` |

The six newly running samples are `ArrayLiterals`, `DefiniteAssignment`,
`NamedAllocationElements`, `RangesAndIndices`, `RefStructs` and
`StackOnlyTypes`. The starting staged build crashed on
`DefiniteAssignment` while treating an array as a named constructor
owner. It now emits an allocation and an initializer loop.

I ran both staged builds against all 51 pre-existing spike projects and
121 sample projects with a manifest. I compared exit status, stdout and
stderr byte for byte. The 58 successes, the deliberate throw and 104
refusals were identical. Besides the six successes above, only three
first refusals changed. Each passed an obstacle in this task.

| Sample | Previous first obstacle | Next obstacle |
| --- | --- | --- |
| `FlowFacts` | Length erasure on a span conversion | Regex pattern |
| `ResourceTransfer` | Stack-only holder `Lease` | With block |
| `StandardSurface` | Array or span local | Length without a standalone getter |

I ran standard on all 71 projects that staged could execute, including
the six new programs. All 22 runnable samples and 42 spike projects
matched exactly. The other seven are the [existing order probes](../NOTES.md#order-results-and-existing-standard-differences).
Staged preserved their output. These are the reasons to keep the staged
order where standard differs.

* `L00` reads the first tuple element before the second element's conversion changes it.
* `L01` throws in the first argument's initializer before the later argument can print `bump ran`.
* `L02` reads the box reference, invokes the getter and then copies at transfer, so the copy sees 1.
* `L03` reads the first tuple element before formatting the second changes it.
* `L05` reads the first tuple element before the abstract getter runs in the second.
* `L06` reads the first tuple element before the list pattern calls `Count` in the second.
* `ConstructorThatThrows` acquires handle 60 before the cut throws, so it drops the handle on unwind. Both exits are 134.

Standard `AllFeaturesV2` exited 0 with empty stderr and matched all
112,314 bytes of `samples/__baselines__/AllFeaturesV2.out`. The standard
emitter is unchanged. The only production caller of `ValueConversions`
is the staged `ConversionFacts` door. Changes to flow content supply
lowering data and leave diagnostic rules untouched.

## Verification

Using .NET SDK 10.0.113 at background priority on macOS, the solution
build finished with zero warnings and zero errors. The format check
exited 0 with no diagnostics. The focused ledger passed 288 tests,
including three Tier 1 cases for span storage and conversion and four
Tier 2 cases for content from hand-built nodes. The full solution ledger
passed all 39,708 cases across four assemblies in 148 seconds. Both
failure files were empty.

* Focused run `TestResults/ledger/20261227-060126-1-7lWQrE/`
* Full run `TestResults/ledger/20261227-060558-2-vWL0CV/`

The final build reproduced the census TSV and all 178 staged project
results byte for byte, including the six new programs.
