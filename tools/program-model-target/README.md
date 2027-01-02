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
