# Parse state and keyword ownership

Mist advances Storm from `b71f605` to
`32b5cc6518f68cabcf9f795c3f233f0b17b71fcb`. This includes the STORM-9
formatting fix on top of `a613471`. Only the submodule pointer changed
on the Storm side.

## Who owns the answer

The old generated parser held nine thread-static fields and exposed two
static positions. All 180 generated rule entries now construct a private
`State` per call through `WithPositions`. The rule returns its node, end
and farthest position together. The node-only entry delegates to that
same call. No static position reads remain in Mist or its tests.

`Grammar.Read` accepts a rule returning that tuple. `ReadAt` translates
both positions from a slice to the caller's token indices. The 12 call
sites use ten generated rules.

| Reader | What the call supplies |
| --- | --- |
| `MistParser.Parse` | Compilation unit, consumed length and deepest token reached for incomplete input |
| Stack allocation size check | Element type and end of the bounded trial |
| Abstract property check | Member declaration or recovering property default from a slice |
| Type argument recovery | Qualified name and end, recovering list and end, repaired primary, compilation unit or field, indexer body and end, and parameter list with both positions |

Keyword membership had two descriptions, the declarations in
`tokens/keywords.storm` and an interval in the qualified-name scan.
`ReclassifyKeywordsInQualifiedNames` now asks `MistLexer.IsDeclaredIn`
about the declaring file. All 83 keywords come from that file. No other
Mist token-kind ordering comparison was found. Comparing the generated
enums by name and ordinal gave the same 150 entries, from `NAMESPACE`
at 0 to `Error` at 149, including `EndOfFile` at 148.

The build emits the parser, lexer, AST and runtime under
`Source/Mist/obj/Debug/net10.0/generated`. The eight tracked files under
`Source/Mist/Generated` are extensions and none changed. The generated
AST matched byte for byte. Storm reported no new grammar diagnostic
and no grammar text changed. Both inline blocks choose between a newtype
starting with `NEW` after the shared prefix and an alias whose type
cannot start with `NEW`. No change from inline dispatch was observed.

## Corrected line after a carriage return

`spikes/architecture/programs/CarriageReturn/Program.mist` consists of
bytes `0D 7D`, a lone carriage return followed by `}`. Both CLIs exit 1
with empty stdout and locate MIST0123 at (2,1). The old message began
“Unexpected '}' at line 1.” The new one begins “Unexpected '}' at line 2.”
Storm `82cd8f9` counts a lone CR as a line break, so the token's line now
agrees with Mist's source location. The rest of the message is unchanged.

## CLI comparison

The comparison used the CLI built with .NET SDK 10.0.113 at
`0d9ecb8ae` and on the same base with Storm `a613471` and the parser
changes. Rebuilding with `32b5cc6` produced a byte-for-byte match for
all four generated files (parser, lexer, AST and runtime), so the same
comparison applies to the final pin.

Each project ran with `run --quiet` or `build --quiet` for declared
libraries. Nested builds used the corresponding CLI on `PATH`. The
counts compare raw streams, including diagnostics from intentionally
invalid programs.

| Projects | Same exit | Same stdout | Same stderr |
| --- | ---: | ---: | ---: |
| Samples, including both projects in each interop sample | 127/127 | 127/127 | 127/127 |
| Staged programs | 293/293 | 293/293 | 293/293 |
| Staged facts | 39/39 | 39/39 | 39/39 |
| Architecture programs including the new probe | 111/111 | 111/111 | 110/111 |

The only stderr difference was the carriage return above.
`ClrRefReadonly`, `TypeAliases` and `TypeUnions` still report MIST0108
when run alone. Both `AllFeaturesV2` runs exited 0 with empty stderr
and matched the unchanged 123,108-byte baseline exactly.

In a separate `mist test samples/Testing --quiet` run on each build,
all five tests passed with exit 0 and empty stderr. Only tool timings
in stdout differed. Restore took 145 ms and 89 ms respectively, and
the test runner reported 15 ms and 7 ms.

## Tests and state

Seven direct parser checks take the end from the call they assert on.
The completeness property gets its expected line from the known prefix,
independently of subsequent recovery parses. The 24 cases in the compound
assignment, exchange and parenthesized element type classes move from
Tier 1 to Tier 2. The completeness property moves from Tier 4 to Tier 2.
All exercise only the syntax module. One new Tier 2 case checks the
message and location after a lone CR. No Mist tests were removed or
added at other tiers.

No Mist field or settable property was added. In Storm's generated
`State`, six fields are readonly. Only the current call's state advances
or restores `_pos` and updates `_hasError`. Its token consumption step
alone raises `_farthest`. Neither the generated parser nor checked-in
Mist code declares a thread-static, thread-local or async-local field.
The emitter's existing `AsyncLocal` string names a type in a target
program. No model or analysis C# file references `Mist.Backends`.

## Verification

The build at `f33432319` on `0d9ecb8ae` finished with zero warnings
and errors using .NET SDK 10.0.113. The 90 format errors in Storm
at `a613471` are resolved by STORM-9. The full
`dotnet format Mist.slnx --verify-no-changes` check passed without
diagnostics.

All 29,285 tests passed across four assemblies, including 1,024 Mist
parsing cases and the Tier 6 baseline. The full run is recorded in
`TestResults/ledger/20261228-143656-4-ijPGw5`.

## For the owner

No open decisions.
