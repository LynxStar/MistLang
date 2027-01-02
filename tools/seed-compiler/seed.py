#!/usr/bin/env python3
# Packages the C#-hosted compiler as a relocatable seed, and proves what the package can do alone.
#
#   tools/seed-compiler/seed.py build --dotnet <root> --sdk <version> --output <new folder> [--revision <commit>]
#   tools/seed-compiler/seed.py check --seed <package> [--expect <manifest sha256>]
#   tools/seed-compiler/seed.py prove --seed <package> --expect <manifest sha256> --dotnet <root> --sdk <version>
#                                     --output <new folder> [--deny <path>]...
#   tools/seed-compiler/seed.py compare <record.json> <record.json>
#   tools/seed-compiler/seed.py selftest
#
# The README says what each command establishes. Exit 0 is success, 1 a failed step or a difference, 2 a refusal.

import argparse
import datetime
import hashlib
import json
import os
import platform
import re
import shlex
import shutil
import subprocess
import sys
from pathlib import Path

SCHEMA = 1
TOOL = Path(__file__).resolve().parent
REPO = TOOL.parents[1]
STORM = "Source/Storm.SourceGenerator"
PROJECTS = {
    "Storm.SourceGenerator": f"{STORM}/Storm.SourceGenerator.csproj",
    "Mist": "Source/Mist/Mist.csproj",
    "Mist.CLI": "Source/Mist.CLI/Mist.CLI.csproj",
}
ASSEMBLIES = {"Storm.SourceGenerator.dll": "Storm.SourceGenerator", "Mist.Core.dll": "Mist", "mist.dll": "Mist.CLI"}
FRAMEWORK = "10.0"
LOCATED = ".GeneratedMSBuildEditorConfig.editorconfig"
GENERATOR = f"{STORM}/bin/Release/netstandard2.0/Storm.SourceGenerator.dll"
RUNTIME_SOURCES = "Source/Mist/Backends/CSharpTranspiler/Runtime"
RESOURCES = ["NumericParsing", "TextOperations", "ArrayOperations", "PosixLocale"]
CONTENT = [("Source/Standard", "**/*.mist", "Standard"), ("distribute/steering", "mist-*.md", "Steering"),
           ("distribute/steering", "agents-block.md", "Steering")]
REQUIRED = ["mist.dll", "mist.deps.json", "mist.runtimeconfig.json", "Mist.Core.dll", "Steering/agents-block.md"]
PROPERTIES = {
    "PublishSingleFile": "false",
    "SelfContained": "false",
    "PublishTrimmed": "false",
    "PublishReadyToRun": "false",
    "UseAppHost": "false",
    "TreatWarningsAsErrors": "true",
}
MANIFEST = "seed.json"
EXAMPLE = "StandardSurface"
AMBIENT = ["Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props",
           "global.json", "NuGet.Config", "nuget.config", "NuGet.config", ".editorconfig", ".globalconfig"]


class Refusal(Exception):
    """An input or destination the recipe does not accept."""


class Failure(Exception):
    """A step ran and did not do what it must."""


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def hashes(root, skip=()):
    root = Path(root)
    return {path.relative_to(root).as_posix(): sha256(path)
            for path in sorted(root.rglob("*"))
            if (path.is_file() or path.is_symlink()) and path.relative_to(root).as_posix() not in skip}


def tree_digest(root):
    listing = "".join(f"{digest}  {name}\n" for name, digest in sorted(hashes(root).items()))
    return hashlib.sha256(listing.encode()).hexdigest()


def neutral_sha256(path, source):
    """The hash of a file the SDK writes the checkout's location into, as if the checkout were at /_."""
    return hashlib.sha256(Path(path).read_bytes().replace(str(source).encode(), b"/_")).hexdigest()


def write_json(path, value):
    Path(path).write_text(json.dumps(value, indent=2, sort_keys=True) + "\n")


def new_folder(path):
    """Claims an absent or empty folder outside every Git checkout. Nothing here ever removes a folder."""
    folder = Path(path).expanduser().resolve()
    if folder.exists() and (not folder.is_dir() or any(folder.iterdir())):
        raise Refusal(f"{folder}: not a new or empty folder")
    if re.search(r"[\s,;=%$*?'\"]", str(folder)):
        raise Refusal(f"{folder}: MSBuild properties cannot carry this path; name one without spaces or punctuation")
    for ancestor in folder.parents:
        if (ancestor / ".git").exists():
            raise Refusal(f"{folder}: inside the Git checkout {ancestor}")
        found = [name for name in AMBIENT if (ancestor / name).exists()]
        if found:
            raise Refusal(f"{folder}: {ancestor / found[0]} would change the build")
    folder.mkdir(parents=True, exist_ok=True)
    return folder


class Sdk:
    def __init__(self, root, version):
        self.root = Path(root).expanduser().resolve()
        self.version = version
        self.host = self.root / "dotnet"
        for needed in (self.host, self.root / "sdk" / version):
            if not needed.exists():
                raise Refusal(f"{needed}: missing from the .NET root")
        self.runtime = self._newest("shared/Microsoft.NETCore.App")
        self.reference = self._newest("packs/Microsoft.NETCore.App.Ref")

    def _newest(self, folder):
        found = [path for path in (self.root / folder).glob(f"{FRAMEWORK}.*") if re.fullmatch(r"\d+(\.\d+)+", path.name)]
        if not found:
            raise Refusal(f"{self.root / folder}: holds no {FRAMEWORK} version")
        return max(found, key=lambda path: [int(part) for part in path.name.split(".")])

    def record(self):
        return {
            "sdk": {"version": self.version, "tree_sha256": tree_digest(self.root / "sdk" / self.version)},
            "host_sha256": sha256(self.host),
            "runtime": {"version": self.runtime.name, "tree_sha256": tree_digest(self.runtime)},
            "reference_pack": {"version": self.reference.name, "tree_sha256": tree_digest(self.reference)},
        }


class Scratch:
    """A private home, temp folder, package folder and environment under one owned folder."""

    def __init__(self, folder, sdk, deny=()):
        self.folder = folder
        self.sdk = sdk
        self.deny = [str(path) for path in deny]
        self.log = folder / "logs"
        for name in ("home/.nuget/NuGet", "tmp", "packages", "logs"):
            (folder / name).mkdir(parents=True)
        shutil.copyfile(TOOL / "NuGet.Config", folder / "home/.nuget/NuGet/NuGet.Config")
        write_json(folder / "global.json", {"sdk": {"version": sdk.version, "rollForward": "disable"}})
        self.environment = {
            "PATH": f"{sdk.root}:/usr/bin:/bin:/usr/sbin:/sbin",
            "HOME": str(folder / "home"),
            "TMPDIR": str(folder / "tmp"),
            "LANG": "en_US.UTF-8",
            "DOTNET_ROOT": str(sdk.root),
            "DOTNET_CLI_HOME": str(folder / "home"),
            "DOTNET_MULTILEVEL_LOOKUP": "0",
            "DOTNET_NOLOGO": "1",
            "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
            "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false",
            "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH": "false",
            "MSBUILDDISABLENODEREUSE": "1",
            "UseSharedCompilation": "false",
            "NUGET_PACKAGES": str(folder / "packages"),
        }
        self.commands = []

    def run(self, name, command, cwd=None, **extra):
        command = [str(part) for part in command]
        if self.deny:
            rules = "".join(f"(deny file-read* (subpath {json.dumps(path)}))" for path in self.deny)
            command = ["/usr/bin/sandbox-exec", "-p", f"(version 1)(allow default){rules}", *command]
        self.commands.append({"name": name, "command": command, "environment": extra})
        print(f"{name} ...", flush=True)
        result = subprocess.run(command, cwd=cwd or self.folder, env={**self.environment, **extra},
                                stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        (self.log / f"{name}.out").write_bytes(result.stdout)
        (self.log / f"{name}.err").write_bytes(result.stderr)
        if result.returncode != 0:
            tail = (result.stdout + result.stderr).decode(errors="replace")[-3000:]
            raise Failure(f"{name}: exit {result.returncode}, logs in {self.log}\n{tail}")
        return result.stdout.decode(), result.stderr.decode()

    def provenance(self, **more):
        return {
            "schema": SCHEMA,
            "created": datetime.datetime.now(datetime.timezone.utc).isoformat(),
            "host": {"system": platform.platform(), "machine": platform.machine()},
            "recipe": {name: sha256(TOOL / name) for name in ("seed.py", "NuGet.Config")},
            "roots": {"scratch": str(self.folder), "dotnet": str(self.sdk.root)},
            "environment": self.environment,
            "denied_reads": self.deny,
            "commands": self.commands,
            **more,
        }


def git(folder, *arguments):
    result = subprocess.run(["git", "-C", str(folder), *arguments], capture_output=True, text=True)
    if result.returncode != 0:
        raise Refusal(f"git {' '.join(arguments)} in {folder}: {result.stderr.strip()}")
    return result.stdout.strip()


def pins(revision):
    commit = git(REPO, "rev-parse", "--verify", f"{revision}^{{commit}}")
    entry = git(REPO, "ls-tree", commit, STORM).split()
    if len(entry) < 3 or entry[1] != "commit":
        raise Refusal(f"{commit}: records no {STORM} submodule")
    if not (REPO / STORM / ".git").exists():
        raise Refusal(f"{REPO / STORM}: submodule not initialized; run git submodule update --init")
    git(REPO / STORM, "cat-file", "-e", f"{entry[2]}^{{commit}}")
    return commit, entry[2]


def pinned_checkout(target, commit, storm):
    """Copies exactly the two pinned commits into repositories that share nothing with this one."""
    for origin, folder, pin in ((REPO, target, commit), (REPO / STORM, target / STORM, storm)):
        folder.mkdir(parents=True, exist_ok=True)
        git(folder, "init", "--quiet")
        git(folder, "fetch", "--quiet", "--depth", "1", str(origin), pin)
        git(folder, "-c", "advice.detachedHead=false", "checkout", "--quiet", "FETCH_HEAD")
        if git(folder, "rev-parse", "HEAD") != pin:
            raise Failure(f"{folder}: not at {pin}")
    dirty = git(target, "status", "--porcelain")
    if dirty:
        raise Failure(f"{target}: not clean\n{dirty}")


class Roots:
    """Names each absolute path by the declared root that holds it, and refuses one no root holds."""

    def __init__(self, **roots):
        self.roots = sorted(((name, str(path)) for name, path in roots.items()), key=lambda root: -len(root[1]))

    def name(self, path):
        full = os.path.normpath(path)
        for name, root in self.roots:
            if full.startswith(root + os.sep):
                return f"{name}/{Path(full[len(root) + 1:]).as_posix()}"
        raise Failure(f"{path}: an input from outside the declared roots")


def compilations(log, source, roots):
    """Reads what each C# compilation was given from the command line MSBuild ran."""
    found = {}
    for line in log.splitlines():
        if not re.match(r"\s*\S+/csc /noconfig ", line):
            continue
        compiler, *words = shlex.split(line)
        output = next(word[5:] for word in words if word.startswith("/out:"))
        project = ASSEMBLIES.get(Path(output).name)
        if project is None:
            raise Failure(f"{output}: an unexpected compilation")
        folder = (source / PROJECTS[project]).parent
        inputs = {"compiler": [compiler, f"{compiler}.dll"], "sources": [], "references": [], "analyzers": [], "grammar": [], "resources": [], "configuration": []}
        kinds = {"/reference:": "references", "/analyzer:": "analyzers", "/additionalfile:": "grammar", "/resource:": "resources",
                 "/analyzerconfig:": "configuration"}
        for word in words:
            kind = next((kind for prefix, kind in kinds.items() if word.startswith(prefix)), None)
            if kind is not None:
                inputs[kind].append(word.split(":", 1)[1].split(",")[0])
            elif not word.startswith("/") or os.path.isfile(word):
                inputs["sources"].append(word)
        located = [file for file in inputs["configuration"] if file.endswith(LOCATED)]
        inputs["configuration"] = [file for file in inputs["configuration"] if file not in located]
        found[project] = {kind: {roots.name(folder / file): sha256(folder / file) for file in files}
                          for kind, files in inputs.items()}
        found[project]["located_configuration"] = {roots.name(folder / file): neutral_sha256(folder / file, source)
                                                   for file in located}
    missing = set(PROJECTS) - set(found)
    if missing:
        raise Failure(f"no compilation recorded for {', '.join(sorted(missing))}")
    return found


def restored(source, packages):
    record = {}
    for name, project in PROJECTS.items():
        assets = json.loads((source / project).parent.joinpath("obj/project.assets.json").read_text())
        folders = [Path(folder).resolve() for folder in assets["packageFolders"]]
        if folders != [packages]:
            raise Failure(f"{name}: restored from {folders}, not only {packages}")
        resolved = {}
        for target in assets["targets"].values():
            for library, entry in target.items():
                if entry["type"] != "package":
                    continue
                files = {kind: sorted(entry.get(kind, {})) for kind in ("compile", "runtime", "runtimeTargets", "resource")}
                resolved[library] = {
                    "sha512": assets["libraries"][library]["sha512"],
                    "assets": {kind: names for kind, names in files.items() if names},
                }
        declared = {name: value["version"] for framework in assets["project"]["frameworks"].values()
                    for name, value in framework.get("dependencies", {}).items()}
        record[name] = {"declared": declared, "resolved": resolved}
    return record


def check_content(package, source):
    """The shipped sources and embedded resources are the pinned commit's bytes."""
    for folder, pattern, name in CONTENT:
        for file in (source / folder).glob(pattern):
            shipped = package / name / file.relative_to(source / folder)
            if not shipped.is_file() or shipped.read_bytes() != file.read_bytes():
                raise Failure(f"{shipped}: not the pinned {file.relative_to(source)}")
    core = (package / "Mist.Core.dll").read_bytes()
    embedded = {}
    for name in RESOURCES:
        file = source / RUNTIME_SOURCES / f"{name}.cs"
        if file.read_bytes() not in core:
            raise Failure(f"Mist.Core.dll does not embed {file.name}")
        embedded[f"Mist.Runtime.{name}.cs"] = sha256(file)
    return embedded


def check(package, expect=None):
    """Refuses a package unless its files are exactly those its manifest lists."""
    package = Path(package).expanduser().resolve()
    manifest = package / MANIFEST
    if not manifest.is_file():
        raise Refusal(f"{package}: no seed package ({MANIFEST} is missing)")
    identity = sha256(manifest)
    if expect is not None and identity != expect:
        raise Refusal(f"{manifest}: sha256 {identity}, expected {expect}")
    try:
        record = json.loads(manifest.read_text())
        listed = record["files"]
    except (ValueError, KeyError) as error:
        raise Refusal(f"{manifest}: not a seed manifest ({error!r})")
    if record.get("schema") != SCHEMA:
        raise Refusal(f"{manifest}: schema {record.get('schema')}, expected {SCHEMA}")
    actual = hashes(package, skip={MANIFEST})
    problems = [f"missing {name}" for name in sorted(listed.keys() - actual.keys())]
    problems += [f"unlisted {name}" for name in sorted(actual.keys() - listed.keys())]
    problems += [f"changed {name}" for name in sorted(listed.keys() & actual.keys()) if listed[name] != actual[name]]
    problems += [f"manifest omits {name}" for name in REQUIRED if name not in listed]
    if not any(name.startswith("Standard/") for name in listed):
        problems.append("manifest omits Standard/")
    if not problems:
        dependencies = json.loads((package / "mist.deps.json").read_text())
        for target in dependencies["targets"].values():
            for library in target.values():
                problems += [f"missing dependency {Path(file).name}" for file in library.get("runtime", {})
                             if not (package / Path(file).name).is_file()]
    if problems:
        raise Refusal(f"{package}: " + "; ".join(problems))
    return identity, record


def build(arguments):
    sdk = Sdk(arguments.dotnet, arguments.sdk)
    commit, storm = pins(arguments.revision)
    folder = new_folder(arguments.output)
    scratch = Scratch(folder, sdk)
    source, package = folder / "source", folder / "seed"
    pinned_checkout(source, commit, storm)

    log = scratch.log / "publish.msbuild.log"
    scratch.run("publish", [
        sdk.host, "publish", source / PROJECTS["Mist.CLI"], "-c", "Release", "-o", package, "--nologo",
        f"-p:PathMap={source}=/_", *(f"-p:{name}={value}" for name, value in PROPERTIES.items()),
        f"-flp:logfile={log};verbosity=normal;encoding=UTF-8"])

    embedded = check_content(package, source)
    roots = Roots(source=source, packages=scratch.folder / "packages", dotnet=sdk.root)
    compiled = compilations(log.read_text(encoding="utf-8-sig"), source, roots)
    if f"source/{GENERATOR}" not in compiled["Mist"]["analyzers"]:
        raise Failure("Mist.Core was not compiled with the pinned Storm generator")
    record = {
        "schema": SCHEMA,
        "generation": "zero: the C#-hosted compiler, built by the .NET SDK",
        "entry": "mist.dll",
        "revisions": {"mist": commit, "storm": storm},
        "properties": PROPERTIES,
        "dotnet": sdk.record(),
        "generator": {"path": GENERATOR, "sha256": sha256(source / GENERATOR)},
        "package_sources": re.findall(r'<add key="[^"]*" value="([^"]*)"', (TOOL / "NuGet.Config").read_text()),
        "packages": restored(source, scratch.folder / "packages"),
        "compilations": compiled,
        "embedded": embedded,
        "files": hashes(package),
    }
    write_json(package / MANIFEST, record)
    identity, _ = check(package)
    write_json(folder / "provenance.json", scratch.provenance(
        seed_manifest_sha256=identity,
        located_inputs={path: sha256(folder / path) for inputs in compiled.values() for path in inputs["located_configuration"]}))
    print(f"seed {package}\nmanifest sha256 {identity}")


def applications(trace):
    """The managed application each .NET host start launched, in order, from the host's own trace."""
    return re.findall(r"^Launch host: .*?, app: (.*?), argc: ", trace, re.M)


def prove(arguments):
    sdk = Sdk(arguments.dotnet, arguments.sdk)
    original = Path(arguments.seed).expanduser().resolve()
    identity, manifest = check(original, arguments.expect)
    used = sdk.record()
    if used != manifest["dotnet"]:
        raise Refusal(f"{sdk.root}: not the .NET the seed was built with")
    commit, storm = manifest["revisions"]["mist"], manifest["revisions"]["storm"]
    if pins(commit) != (commit, storm):
        raise Refusal(f"{commit}: does not pin Storm {storm}")
    folder = new_folder(arguments.output)

    home = Path.home()
    main = Path(git(REPO, "rev-parse", "--path-format=absolute", "--git-common-dir")).resolve().parent
    deny = [REPO, main, home / ".mist", home / ".nuget", original, *(Path(path).resolve() for path in arguments.deny)]
    if platform.system() != "Darwin":
        raise Refusal("prove withholds the repository with sandbox-exec, which only macOS has")
    for path in deny:
        if path == folder or path in folder.parents or path == sdk.root or path in sdk.root.parents:
            raise Refusal(f"{path}: withheld, but holds something the proof uses")

    source = folder / "source"
    pinned_checkout(source, commit, storm)
    scratch = Scratch(folder, sdk, deny)
    seed = folder / "relocated" / "seed"
    shutil.copytree(original, seed)
    check(seed, identity)
    cli = seed / manifest["entry"]
    for path in deny:
        if path.exists() and subprocess.run(
                ["/usr/bin/sandbox-exec", "-p", f"(version 1)(allow default)(deny file-read* (subpath {json.dumps(str(path))}))",
                 "/bin/ls", str(path)], capture_output=True).returncode == 0:
            raise Failure(f"{path}: still readable inside the sandbox")
    if list(source.rglob("mist.dll")):
        raise Failure(f"{source}: already holds a compiler")

    def traced(name, command, expected, cwd=None, **extra):
        trace = scratch.log / f"{name}.trace"
        output = scratch.run(name, command, cwd, COREHOST_TRACE="1", COREHOST_TRACEFILE=str(trace), **extra)
        started = applications(trace.read_text(errors="replace"))
        compilers = {path for path in started if Path(path).name in ("mist.dll", "mist")}
        if compilers != {str(cli)}:
            raise Failure(f"{name}: ran {sorted(compilers)}, not {cli}")
        for path in expected:
            if str(path) not in started:
                raise Failure(f"{name}: never ran {path}")
        runs[name] = [roots.name(path) for path in started]
        return output

    runs = {}
    roots = Roots(scratch=folder, dotnet=sdk.root)

    example = folder / "example"
    shutil.copytree(source / "samples" / EXAMPLE, example)
    output, errors = traced("example", [sdk.host, cli, "run", example, "--quiet"], [])
    expected = (source / "tools/sample-acceptance/expectations" / f"{EXAMPLE}.out").read_text()
    if output != expected or errors:
        raise Failure(f"example: output differs from the committed expectation, see {scratch.log}")

    steered = folder / "steered"
    steered.mkdir()
    traced("steering", [sdk.host, cli, "steering", steered], [])
    for file in (seed / "Steering").glob("mist-*.md"):
        installed = steered / ".mist/agents" / file.name
        if not installed.is_file() or installed.read_bytes() != file.read_bytes():
            raise Failure(f"{installed}: not the packaged steering file")
    if (seed / "Steering/agents-block.md").read_text().strip() not in (steered / "AGENTS.md").read_text():
        raise Failure("steering: AGENTS.md lacks the packaged block")

    storm_target, model_target = folder / "storm-target", folder / "program-model"
    storm_target.mkdir()
    traced("storm-target", ["/bin/bash", source / "tools/storm-target/build.sh", storm_target],
           [storm_target / "generator/bin/StormMistTarget.dll"], MIST_CLI=str(cli))
    model_target.mkdir()
    traced("program-model", ["/bin/bash", source / "tools/program-model-target/build.sh", storm_target / "bin", model_target],
           [], MIST_CLI=str(cli))
    for target in (storm_target, model_target):
        if f"compiler {cli}\n" not in (target / "provenance.txt").read_text():
            raise Failure(f"{target}: its provenance names another compiler")
    check(seed, identity)

    record = {
        "schema": SCHEMA,
        "generation": "zero: built by the seed, whose compiler is C#",
        "seed_manifest_sha256": identity,
        "revisions": manifest["revisions"],
        "dotnet": used,
        "applications_run": runs,
        "example": {"name": EXAMPLE, "stdout_sha256": hashlib.sha256(output.encode()).hexdigest(), "files": hashes(example)},
        "steering": hashes(steered),
        "storm_target": hashes(storm_target, skip={"provenance.txt"}),
        "program_model": hashes(model_target, skip={"provenance.txt"}),
    }
    write_json(folder / "proof.json", record)
    write_json(folder / "provenance.json", scratch.provenance(seed=str(original), relocated=str(seed)))
    print(f"storm target {storm_target / 'bin'}\nprogram model {model_target / 'bin'}\nproof {folder / 'proof.json'}")


def differences(left, right, path=""):
    if isinstance(left, dict) and isinstance(right, dict):
        found = []
        for key in sorted(left.keys() | right.keys()):
            where = f"{path} > {key}" if path else key
            if key not in right or key not in left:
                found.append(f"only in the {'first' if key in left else 'second'}: {where}")
            else:
                found += differences(left[key], right[key], where)
        return found
    return [] if left == right else [f"differs: {path}"]


def compare(arguments):
    left, right = (json.loads(Path(path).read_text()) for path in (arguments.left, arguments.right))
    found = differences(left, right)
    print("\n".join(found) or "the records are identical")
    return 1 if found else 0


def main():
    if sys.argv[1:] == ["selftest"]:
        sys.dont_write_bytecode = True
        import selftest
        return selftest.run()
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    command = commands.add_parser("build")
    command.add_argument("--revision", default="HEAD")
    for name in ("--dotnet", "--sdk", "--output"):
        command.add_argument(name, required=True)
    command.set_defaults(run=build)
    command = commands.add_parser("check")
    command.add_argument("--seed", required=True)
    command.add_argument("--expect")
    command.set_defaults(run=lambda arguments: print(f"manifest sha256 {check(arguments.seed, arguments.expect)[0]}"))
    command = commands.add_parser("prove")
    for name in ("--seed", "--expect", "--dotnet", "--sdk", "--output"):
        command.add_argument(name, required=True)
    command.add_argument("--deny", action="append", default=[])
    command.set_defaults(run=prove)
    command = commands.add_parser("compare")
    command.add_argument("left")
    command.add_argument("right")
    command.set_defaults(run=compare)
    arguments = parser.parse_args()
    try:
        return arguments.run(arguments) or 0
    except Refusal as refusal:
        print(f"refused: {refusal}", file=sys.stderr)
        return 2
    except Failure as failure:
        print(f"failed: {failure}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
