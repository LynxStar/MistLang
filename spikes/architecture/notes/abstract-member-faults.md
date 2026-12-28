# MIST-4726 Abstract member body diagnostics

Requirement 13.3 permits default bodies on methods and refuses them on
property slots. The parser now reads the body marker from the parsed member
and advances to the member's end. The three parsed forms are an expression
property, a block property, and a block indexer. The last two report at the
accessor list's opening brace if any direct accessor has a body.

There were two sources of body markers, the parsed member and a scan that
could continue into its initializer or body. Each complete member now has
one source, its parsed syntax. After a failed member parse, the recovering
grammar recognizes a property or indexer declaration prefix and captures its
body marker. For a block, it requires the start of an implemented accessor.
The delimiter scan provides the recovery boundary and resumes at the next
member. The ordinary grammar still reports syntax errors in incomplete
members.

## Before and after

The baseline CLI was built from `5822dbcaa522144d29b0fcc2c9e5701759fc5be9`
with .NET SDK 10.0.113. Each of the six library probes exits 1 with empty
stdout before and after. Locations below are one-based line and column.

| Program | Before | After |
| --- | --- | --- |
| [AbstractFieldLiteral](../programs/AbstractFieldLiteral/Program.mist) | MIST0335 at 1:14 | MIST0335 at 1:14 |
| [AbstractFieldEmptyLambda](../programs/AbstractFieldEmptyLambda/Program.mist) | MIST0127 at 1:25 | MIST0335 at 1:14 |
| [AbstractFieldNamedLambda](../programs/AbstractFieldNamedLambda/Program.mist) | MIST0127 at 1:24 | MIST0335 at 1:14 |
| [AbstractPropertyLiteral](../programs/AbstractPropertyLiteral/Program.mist) | MIST0127 at 1:20 | MIST0127 at 1:20 |
| [AbstractPropertyEmptyLambda](../programs/AbstractPropertyEmptyLambda/Program.mist) | MIST0127 at 1:20 and 1:26 | MIST0127 at 1:20 |
| [AbstractPropertyNamedLambda](../programs/AbstractPropertyNamedLambda/Program.mist) | MIST0127 at 1:20 and 1:25 | MIST0127 at 1:20 |

The executable probes [LambdaField](../programs/LambdaField/README.md) and
[NestedLambda](../programs/NestedLambda/README.md) record the same parser
corrections in their existing projects. `AbstractIndexerDefault` retains
four MIST0127 diagnostics at 2:21, 3:33, 4:11, and 5:20.

A scratch library with bodyless property and indexer slots and a default
method containing a typed lambda built silently on both revisions. A
property returning `(int x) => () => (int y) => { return x + y; }` went
from four MIST0127 diagnostics at 1:20, 1:31, 1:37, and 1:48 to one at 1:20.

## Tests and state

Two Tier 2 cases that preserved the former empty-lambda diagnostic behavior
were replaced with six hand-built parser cases. The cases check admission
for all three field initializers and an exact, single diagnostic range for
each property body. One additional Tier 2 case checks the recovery marker
and the next member when the first property's lambda fails to parse. The
CLI probes cover the existing model-level field refusal. No fields or
settable properties were added to checked-in compiler code. No thread-static,
thread-local, or async-local fields exist in checked-in compiler code.

## Verification

The solution build completed with zero warnings and errors, and
`dotnet format Mist.slnx --verify-no-changes` exited 0. The first full run
caught a recovery regression when a tuple type leaves an array suffix
unconsumed. The recovering declaration now consumes postfix suffixes
while the normal parser still reports the syntax error. All 74 focused
parser tests and all 29,157 tests in the final ledger run passed.

The before-and-after CLI comparison ran 499 commands over 125 sample
projects, 293 staged programs, 39 staged facts probes, and 41 architecture
probes. It included a separate `mist test` run for `Testing`. Exit status,
stdout, and stderr matched byte for byte on 492 commands. The six
intentional probe differences appear above. All five `Testing` cases passed
on both builds, with differences limited to scratch paths and timings.
Both `AllFeaturesV2` runs matched the checked-in 112,314-byte stdout baseline.

## For the owner

For `abstract A { int f = 1; }`, the baseline points MIST0335 at `int`
(column 14). The brief says to preserve that row and also to report every
field at its name `f` (column 18). The parser correction retains the
field-declaration range. Resolving the location conflict is required for
delivery.
