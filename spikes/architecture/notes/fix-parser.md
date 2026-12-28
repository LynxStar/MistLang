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

| Project under `spikes/architecture/programs` | Before at `ee9e304c2` | After |
| --- | --- | --- |
| `LambdaField` | MIST0335 at 1:14 and MIST0108 at `mist.toml` | MIST0127 at 1:25 |
| `NestedLambda` | MIST0127 at 1:20 | MIST0127 at 1:20 and 1:26 |
| `BrokenArgument` | MIST0123 at 1:24 on `+` | MIST0124 at 1:9 and MIST0123 at 1:24 on `+` |

The three MIST-4671 controls retain their results. `StackallocNestedType` reports
only MIST0298 at 1:20 for the undeclared type. `StackallocEmptyTupleSize` reports
MIST0124 at 1:9 and MIST0123 at 1:31. `NumericNamespace` reports MIST0123 at 1:11.

## Tests and state

Five Tier 2 cases use hand-built tokens. They check the diagnostic ranges for
empty lambda parameters in a field and a property, and check the empty-size
diagnostic with a closed, unfinished, or sized malformed argument list. No
tests were removed. No fields or settable properties were added.

## For the owner

Requirement 13.3 in `specs/abstract-type-unification/requirements.md` ties
MIST0127 to a property signature with a body. Should
`abstract A { int f = () => 1; }` instead carry the abstract-member error, and
`abstract A { int P => () => 1; }` receive only the diagnostic at the property
arrow? A decision to apply that wording to these cases would also need to cover
`abstract A { int f = x => 1; }` and `abstract A { int P => x => 1; }`. The two
small projects above preserve the earlier recovery behavior pending that choice.
