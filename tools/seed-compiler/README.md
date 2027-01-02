# The seed compiler

Packages today's C#-hosted compiler as a relocatable folder, and proves that the folder alone can build the
[Storm target](../storm-target/README.md) and then the [program model slice](../program-model-target/README.md).
This is generation zero: everything here is compiled from C# or by a compiler that was. It is not a Mist-hosted
compiler, and later generations are separate work.

## Run it

You need Python 3.9, Git, an initialized Storm submodule and a .NET root holding the SDK you name. `build` downloads
packages from nuget.org. `prove` also needs macOS, because it withholds the repository with `sandbox-exec`.

```bash
tools/seed-compiler/seed.py selftest
tools/seed-compiler/seed.py build --dotnet ~/.dotnet --sdk 10.0.113 --output /tmp/seed
tools/seed-compiler/seed.py prove --seed /tmp/seed/seed --expect <manifest sha256> \
    --dotnet ~/.dotnet --sdk 10.0.113 --output /tmp/seed-proof
```

`build` prints the manifest hash that `prove` expects. `--dotnet` takes the folder that holds `sdk` and `shared`, not
a launcher script or link elsewhere on the path. `--revision` packages another commit; the default is `HEAD`, and
uncommitted changes are never packaged.

Each output folder must be new or empty, outside every Git checkout, with no spaces in its path and no
`Directory.Build.props`, `global.json`, `NuGet.Config` or the like above it. Anything else is refused before it is
touched. The recipe never removes a folder, so delete the scratch folders yourself.

To build the compiler on the results, use a second checkout and export both variables:

```bash
export StormMistArtifacts=/tmp/seed-proof/storm-target/bin
export ProgramModelMistArtifacts=/tmp/seed-proof/program-model/bin
tools/test-ledger/run.sh
```

## What `build` does

It copies the pinned commit and its pinned Storm commit into new repositories under the output folder, and publishes
`Source/Mist.CLI` there. The process gets a fixed environment: its own home, temp and package folders, the named .NET
root, and [`NuGet.Config`](NuGet.Config) as the only package configuration. Nothing of the caller's environment
reaches it. `publish.sh` is not involved.

The package is framework-dependent, so `dotnet mist.dll` runs it. That is the form `MIST_CLI` takes in both target
scripts. The single-file form `publish.sh` installs has no `mist.dll` to name.

| Output | Contents |
|---|---|
| `seed/` | The package: the CLI, its dependencies, `Standard/`, `Steering/` and `seed.json` |
| `seed/seed.json` | The manifest. It holds no absolute path and is the same for every output folder |
| `provenance.json` | What belongs to this machine and run: paths, environment, commands, time |
| `source/`, `packages/`, `logs/` | The pinned checkout, the restored packages and the complete build logs |

`seed.json` records each of these:

- both commits, and the SHA-256 of every file in the package
- the SDK, runtime and reference pack, each with its version and a hash of its whole tree
- each project's declared and restored packages, with NuGet's SHA-512 and the assets selected
- the files each C# compilation was given, with hashes, read from the command line MSBuild ran: compiler, sources,
  references, analyzers, grammar and resources. A file outside the checkout, the private packages and the .NET root
  fails the build
- the Storm generator that `Mist.Core` was compiled with
- the four embedded runtime sources, found byte for byte in `Mist.Core.dll`

The SDK writes the checkout's path into one generated configuration file per project. The manifest hashes those with
the path replaced, under `located_configuration`, and `provenance.json` has their real hashes.

## What `prove` does

It checks the package as `check` does, against the expected hash. A package that holds a symbolic link, or any file
other than those its manifest lists, is refused. Then it copies the package and uses only the copy. The sandbox denies
every process reads of this checkout, the main checkout, `~/.mist`, `~/.nuget`, the original package and each `--deny`
path. The .NET root must match the manifest.

1. Runs the unchanged `StandardSurface` sample from scratch and compares its output with the sample suite's expectation.
2. Runs `mist steering` in an empty folder and compares the installed files with the package.
3. Runs `tools/storm-target/build.sh`, then `tools/program-model-target/build.sh`, from a new pinned checkout with no
   compiler in it. Each gets a folder that `prove` has just created.
4. Reads the .NET host's own trace of every process started. The only compiler in it must be the copy's `mist.dll`.
5. Checks the copy again.

`proof.json` lists the applications that ran and the hash of each output. `provenance.json` has the paths.

## Comparing two runs

```bash
tools/seed-compiler/seed.py compare /tmp/seed/seed/seed.json /tmp/seed-2/seed/seed.json
tools/seed-compiler/seed.py compare /tmp/seed-proof/proof.json /tmp/seed-proof-2/proof.json
```

Two seeds of one commit are identical. Two proofs differ in exactly these files, because each holds its folder's path:

| File | Why |
|---|---|
| `source/mist.toml` in both targets | The target scripts write absolute reference paths into it |
| `MistStormSeam.dll` in both targets, `MistProgramModelContracts.dll` | The compiler builds these C# projects with a plain `dotnet build`, which embeds the path of the debug symbols |

The generated Mist, the emitted C# and every assembly Mist compiled are the same.

## Limits

- The .NET SDK and the C# compiler are trusted inputs. They are recorded, not rebuilt.
- The sandbox denies reads by path. It does not cut off the network.
- Only the package's own bytes are checked. A .NET root that changes between `prove`'s check and its use is not noticed.
