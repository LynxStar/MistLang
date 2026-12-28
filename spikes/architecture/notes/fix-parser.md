# Parser diagnostic compatibility

## Corrections

Abstract member recovery still asks `TypeReference` about a parenthesis in a
non-parameter position. When that trial fails, recovery steps over the balanced
parentheses before it resumes looking for markers. Method parameters continue to
suppress body markers.

When `ElementTypeRef` stops before a malformed argument list on a named type,
the stackalloc size scan asks the existing `RecoveringTypeArgumentList` rule
where the list closes. There is one grammar production and one adapter for
testing a candidate closing token. The size scan reads the closing position.
Type-argument diagnosis and ambiguous comparison recovery read the expression
spans from the same adapter.

Run each project below with `mist run <project> --quiet`. All three exit 1
with empty stdout both before and after the fix. Locations are line and column
in `Program.mist` unless the manifest is named. A CLI built from `b07769329`
produced the same exit status, stdout and stderr as the corrected CLI for all
three programs.

| Project under `spikes/architecture/programs` | Before at `cdd0400f4` | After |
| --- | --- | --- |
| `LambdaField` | MIST0335 at 1:14 and MIST0108 at `mist.toml` | MIST0127 at 1:25 |
| `NestedLambda` | MIST0127 at 1:20 | MIST0127 at 1:20 and 1:26 |
| `BrokenArgument` | MIST0123 at 1:24 on `+` | MIST0124 at 1:9 and MIST0123 at 1:24 on `+` |

The three MIST-4671 controls retain their results. `StackallocNestedType` reports
only MIST0298 at 1:20 for the undeclared type. `StackallocEmptyTupleSize` reports
MIST0124 at 1:9 and MIST0123 at 1:31. `NumericNamespace` reports MIST0123 at 1:11.

## Size-check cost

One `ElementTypeRef` rule and one `Grammar.ReadAt` adapter still serve the size
trial. Previously each trial handed the adapter the entire suffix. The scan now
finds one boundary per visited statement or block segment and passes that limit
to both the element-type trial and malformed argument-list recovery. The
element-type trial includes the delimiter as lookahead. Stackallocs in the same
segment reuse its boundary, and the size check still reads the brackets from the
original stream.

Storm's generated rule entry point takes a token stream and starts at index
zero. An offset-based solution would also need to avoid rebuilding its
default-channel index for each trial. Bounding the input uses the existing
adapter and leaves the generator untouched. Other users of `Grammar.ReadAt`
keep their existing bounds.

The probe parsed pre-lexed source with `var valueN = stackalloc int[1];` per
statement and checked for zero diagnostics. The token counts sum the lengths of
the slices passed to the element-type trials. The byte counts are allocations
on the calling thread for the whole parse, excluding lexing, from the fifth
parse of each input with .NET SDK 10.0.113.

| Declarations | Trial tokens before | Trial tokens after | Bytes before | Bytes after |
| ---: | ---: | ---: | ---: | ---: |
| 100 | 45,150 | 500 | 14,619,200 | 5,824,928 |
| 200 | 180,300 | 1,000 | 46,988,736 | 11,692,080 |
| 400 | 720,600 | 2,000 | 165,111,072 | 23,473,624 |
| 800 | 2,881,200 | 4,000 | 614,130,536 | 47,134,992 |

Each declaration in the probe now contributes five tokens to the trials. The
bound is per segment, so several stackallocs inside one long expression may
still have overlapping trial slices.

## Tests and state

Five Tier 2 cases use hand-built tokens. They check the diagnostic ranges for
empty lambda parameters in a field and a property, and check the empty-size
diagnostic with a closed, unfinished, or sized malformed argument list. No
tests were removed. No fields or settable properties were added.

## Regression checks

The first paired CLI run compared exit status, stdout and stderr for 125
samples, 332 staged projects and 27 architecture projects against
`cdd0400f4`. All 481 projects outside the three corrections matched, and both
`AllFeaturesV2` runs matched the checked-in stdout baseline.

On base `493e819e9`, the CLI before and after the size-check change matched on
all 487 projects. On compiler base `5ae77d230`, 14 paired CLI probes matched,
including the historical diagnostic probes, the MIST-4671 controls, the
programs added by concurrent work, and `AllFeaturesV2`. Both runs of
`mist test samples/Testing` passed five tests, with differences limited to
duration values.

## For the owner

Requirement 13.3 in `specs/abstract-type-unification/requirements.md` ties
MIST0127 to a property signature with a body. Should
`abstract A { int f = () => 1; }` instead carry the abstract-member error, and
`abstract A { int P => () => 1; }` receive only the diagnostic at the property
arrow? A decision to apply that wording to these cases would also need to cover
`abstract A { int f = x => 1; }` and `abstract A { int P => x => 1; }`. The two
small projects above preserve the earlier recovery behavior pending that choice.
