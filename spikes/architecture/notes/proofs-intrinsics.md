# MIST-4691 — Library lengths, indices and ranges

## One description per resolved operation

At `911735199`, six functions in three analysis files interpreted library
members. There is now one model description, `SequenceOperation`, and
zero member-name checks in those readers. The description lives in
`Model.Members` because its operands are already children of the bound
expressions. Traversing them again would double-count their evaluation.
A bound call, construction or property access records its operation from
the selected declaration. An unresolved call or a same-named user member supplies no guarantee.
The CLR importer still owns CLR declaration identity. Its existing
`SequenceLengthOperation` now binds to the same source, start and count
as a Standard intrinsic.

| Reader | What it uses |
| --- | --- |
| `SequenceLengths.Of`, formerly two overloads | The bound length source. A static extension takes its single argument through operatorless conversions. An instance call uses its receiver. Analysis still requires a sized source and result. |
| `Lengths.OfCall` | The count when present, otherwise the remaining length after the start or the entire source length. The declared length remains the fallback. |
| `SequenceLengths.CopiesArray`, now `CopiedArray` | The span construction's source. Analysis requires an array with the same element identity. |
| `RangeKnowledge.Index` | The original magnitude and direction, the zero edge or the selected endpoint of a saved range. Flow snapshots the evaluated magnitude. Conversions and unary operators keep their existing guards. |
| `RangeKnowledge.Range` | The same two optional bounds for written ranges, constructors, factories and the all-range property. Missing bounds keep the defaults in ranges-and-indices Requirement 10. |
| `RangeProof.AfterEvaluation` | The range and length of an unconditional validation. Requirement 10.9 applies to the continuing path. Analysis still pairs the captured range with the normalized length. |

No language correction was requested or made. No reader was left on the
old recognition path. No diagnostic text, sample, baseline, owner document
or Storm source changed. No added field or settable property has a writer
outside initialization or a constructor. Tracked compiler source has no
thread-static, thread-local or async-local field. The emitter names
`AsyncLocal` in generated code.

## Tests

Eleven Tier 1 cases were added. Ten cover binding a declaration to its
operands, including lookalikes, missing selections and unknown directions.
One checks that a later value of a local cannot replace the evaluated
magnitude of `Index.FromEnd`. The existing Tier 1 call-form assertions
read the bound source. A call with an unsupported argument list now has
no length description where the old tuple held an unused receiver.
Both yield no length fact. No cases were removed or changed in tier.

## Verification

The focused ledger passed 243 cases. The built CLI matched exit status,
stdout and stderr byte for byte across 473 projects. Executables ran
and libraries built. The 457 sample and backend comparisons use the
baseline at `911735199`. The architecture group uses `e720f5981` so
both sides include the concurrent context correction and its new
mismatch probe. The comparison was repeated with the refactor on
`c78328ce7` after moving the description into `Model.Members`.
The full ledger passed 29,056 cases there, including the walker coverage
check that caught the initial placement in the expression node namespace.

| Group | Projects | Exit 0 | Exit 1 | Other exits |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Staged facts | 39 | 14 | 25 | |
| Architecture | 16 | 6 | 10 | |

The four samples without an entry point retained MIST0108.
`AllFeaturesV2` printed all 112,314 baseline bytes with empty stderr.
The additional `mist test` on `Testing` passed five cases on each build.
Only the external runner's restore and test times changed, from 153 and
23 ms to 170 and 16 ms on the repeat run.

## For the owner

None.