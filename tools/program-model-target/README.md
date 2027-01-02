# The Mist slice of the program model

`Mist.Core` normally compiles C# twins of the helpers in `Source/Mist.ProgramModel`. This folder compiles the Mist
sources, so the compiler and its tests can be built on them instead. The contracts and the bridge are in
[`specs/program-model-port/design.md`](../../specs/program-model-port/design.md).

The slice reads Storm's syntax, so it needs the [Storm target](../storm-target/README.md) too. Build the default
compiler first.

```bash
dotnet build Mist.slnx
tools/storm-target/build.sh /tmp/storm-target
tools/program-model-target/build.sh /tmp/storm-target/bin /tmp/program-model
```

The output folder must be new, empty or an earlier output of this script, which a `.program-model-target` file marks.
The script refuses any other folder, and one that holds the Storm target it reads, before it removes anything.

Then build and test a second checkout on both. They must be environment variables, since the test ledger builds too.

```bash
export StormMistArtifacts=/tmp/storm-target/bin
export ProgramModelMistArtifacts=/tmp/program-model/bin
tools/test-ledger/run.sh
```

`provenance.txt` records the commit, the compiler and the hash of each source and of the assembly.

With the variable set, `Mist.Core` compiles neither the twins nor the contracts, so it does not build without the
slice. `ProgramModelTargetTests` checks which assembly the helpers came from.

## Verify the combined bridge

From a clean checkout with the Storm submodule initialized, run this opt-in check with Python 3.9+,
Git, Bash and the .NET SDK on macOS. Use a temporary directory outside the checkout.

```bash
git submodule update --init
python3 tools/program-model-target/verify.py
```

The command verifies local `HEAD`. It prints a unique scratch directory and leaves it for inspection.
It makes three local clones there, ignores inherited target and compiler selections, and runs the two
build scripts above with fresh output paths. Existing targets are untouched.

- The JSON files contain MSBuild items after building each project. The check compares full paths
  relative to each checkout. Every evaluated `ProgramModelSeed` (including ordinary filenames) and
  `ProgramModelContract` must compile in the default core. The contract project must compile the
  contracts without seeds. The variant core must compile neither. An in-memory copy of its input
  set with one explicit seed added must fail the same check.
- The check verifies both provenance manifests against the commits, compiler path, staged sources
  and assemblies. It also compares the entire staged model source set with the checkout. It prints
  the resolved assembly identities and hashes, checks the four variant reference paths and compares
  the copies beside the core with the target binaries and the contracts with the checkout build.
- The third clone has Storm and a separate directory containing only the contracts. Its core build
  must fail with a missing model reference warning and a missing `FieldResult` type. Unexpected
  diagnostic codes fail the check. See `missing.log` in scratch.

This checks the declared bridge and suffix convention. It cannot identify undeclared equivalents
in ordinary C# files or prove final production closure. C# adapters such as `LookupEntities.cs` and
`TypeNamingSites.cs` remain. Storm's generated sources are checked against its manifest, without
an independent regeneration. The check does not run the test suite or sample acceptance.

For regression checks, set `scratch` to the printed absolute path. Run the following in each
positive clone, starting with the default. In the variant export both variables as shown above,
using `$scratch/storm/bin` and `$scratch/model/bin`. Unset both for the default.

```bash
dotnet build Mist.slnx
LEDGER_NO_BUILD=1 tools/test-ledger/run.sh Test/Mist.Tests --filter FullyQualifiedName~ProgramModelTargetTests
LEDGER_NO_BUILD=1 tools/test-ledger/run.sh
dotnet format Mist.slnx --verify-no-changes
```

Each clone keeps its own `TestResults/ledger`. Remove the scratch directory when finished with it.
