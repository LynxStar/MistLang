# Mist-target Storm output for the compiler

`Mist.Core` normally compiles the C# that the Storm source generator emits from `Source/Mist/Grammar`.
This folder builds the same four artifacts with Storm's Mist library (`Source/Storm` in the submodule)
and compiles them with Mist, so the compiler and its tests can be built on them instead. It serves
comparison only: hosting the generator in the build and closing the bootstrap are separate work.

## Run it

Build the C#-target compiler first. It is the stage-zero compiler and the reference.

```bash
dotnet build Mist.slnx
tools/storm-target/build.sh /tmp/storm-target
```

The generator requests per-call parse positions and token declaration paths from Storm. The compiler consumes `MistParser.WithPositions` and `MistLexer.IsDeclaredIn` on both targets.

Then build and test a second checkout on the artifacts. The variable must be an environment variable,
since the test ledger builds as well.

```bash
StormMistArtifacts=/tmp/storm-target/bin tools/test-ledger/run.sh
```

`build.sh` runs resolve, validate, lower, `MemoizationAnalysisPass.Run` and the three renderers over one
shared `EmissionContext`. `provenance.txt` records the commits, the compiler and the hash of each
artifact. `MIST_CLI` selects another compiler's `mist.dll`.
[`tools/seed-compiler`](../seed-compiler/README.md) packages one and runs both target scripts with it in isolation.

## What the variant contains

| Assembly | Source |
|---|---|
| `MistStormTarget` | The rendered runtime, AST, lexer and parser, compiled by Mist |
| `MistStormSeam` | `NodeOrigin`, which the runtime names and the compiler's origins extend, and `SeedNode` |
| `Mist.Core` | The compiler's own C#, without the generator and without `NodeOrigin.cs` |

Nothing falls back to the C# syntax. Without the artifacts `Mist.Core` does not compile. With the
generator left on beside them the syntax types are ambiguous (CS0433).
`StormTargetTests.TheCompilerHoldsNoSyntaxOutsideTheSelectedTarget` checks where the types live.
The other tests there compare the selected target with a fresh C# reference: every public type, member,
signature and enum value, then tokens, positions, trivia, captures, children, parents, parse positions
and diagnostics over six sources.

## What the consumers bind to

[`consumer-abi.txt`](consumer-abi.txt) lists each generated member the compiler uses and where. It was
read from the IL of `Mist.Core` at the change that added this folder. A property with a type is a read and
one without is a write. Token kinds come from the source, because their values are compiled in as constants.

| Consumer | Runtime members | `ImmutableArray` captures | `GroupN` members | Constructors | Token kinds | Other |
|---|---|---|---|---|---|---|
| Lexer and parser wrappers | 31 | 5 | 5 | 0 | 57 | 42 |
| Node extensions | 0 | 4 | 0 | 5 | 0 | 48 |
| Pretty printer | 5 | 86 | 21 | 0 | 0 | 829 |
| ProgramModel | 15 | 81 | 20 | 33 | 1 | 911 |
| Diagnostics and origins | 4 | 0 | 0 | 0 | 0 | 0 |
| Analysis | 6 | 7 | 0 | 1 | 0 | 37 |
| Backend | 6 | 0 | 0 | 1 | 0 | 3 |
| Driver and CLI | 3 | 3 | 0 | 0 | 1 | 4 |

The Mist output keeps all of these. These are the places where it differs, and what was done about each:

| Difference | Decision |
|---|---|
| A node takes the children every parse sets as constructor arguments, so `new NegateUnaryNode { Operand = x }` does not compile | Preserved by the adapter. `SeedConstruction` adds a parameterless constructor to those nodes, which leaves the children null as C# does. The parser still calls the constructor Storm rendered. Mist consumers will not need it |
| A capture some parse can leave out is annotated nullable | Migrated: `CopyingMembers` and one test read the base list after testing it |
| A token nothing matched can have an empty lexeme, where C# has null | Migrated: the pretty printer treats both as an unwritten assignment operator |
| `SyntaxNode.Children()` is not virtual | Migrated: the one test that overrode it builds real nodes |
| Mist's support types add the namespace `Mist.Emission` | Migrated: two tests name `Mist.Driver.Emission` through an alias |
