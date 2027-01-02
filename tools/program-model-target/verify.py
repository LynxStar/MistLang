"""Check the ProgramModel bridge in fresh checkouts of the local commit."""

import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

REPO = Path(__file__).resolve().parents[2]
STORM = "Source/Storm.SourceGenerator"
CORE = "Source/Mist/Mist.csproj"
CONTRACTS = "tools/program-model-target/Contracts/MistProgramModelContracts.csproj"
ITEMS = "ProgramModelSeed,ProgramModelContract,Compile,ReferencePathWithRefAssemblies"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def git(root, *args):
    return subprocess.check_output(["git", *args], cwd=root, text=True).strip()


def checkout(root, revision):
    git(REPO, "clone", "-q", "--no-checkout", str(REPO), str(root))
    git(root, "checkout", "-q", "--detach", revision)
    git(root, "-c", "protocol.file.allow=always", "-c", f"submodule.{STORM}.url={REPO / STORM}",
        "submodule", "update", "--init", "--", STORM)
    require(not git(root, "status", "--porcelain"), f"Dirty checkout: {root}")


def build(root, project, label, env):
    result = root.parent / f"{label}.json"
    subprocess.run(["dotnet", "msbuild", project, "-restore", "-t:Build", "-warnaserror",
                    f"-getItem:{ITEMS}", "-getProperty:TargetPath", f"-getResultOutputFile:{result}"],
                   cwd=root, env=env, check=True)
    data = json.loads(result.read_text())
    target = Path(data["Properties"]["TargetPath"])
    require(target.is_file(), f"Missing {target}")
    return data["Items"], target


def paths(root, items, kind):
    return {Path(item["FullPath"]).resolve(strict=True).relative_to(root) for item in items[kind]}


def compare(label, expected, actual):
    require(expected == actual, f"{label}: missing {sorted(expected - actual)}, unexpected {sorted(actual - expected)}")


def check_inputs(default, variant, before, after, shared):
    seeds = paths(default, before, "ProgramModelSeed")
    interfaces = paths(default, before, "ProgramModelContract")
    require(seeds and interfaces, "Empty bridge inventory")
    suffix = {file.relative_to(default) for file in (default / "Source/Mist").rglob("*.ProgramModelSeed.cs")
              if not {"obj", "bin"}.intersection(file.relative_to(default).parts)}
    compare("suffix seeds", suffix, {p for p in seeds if p.name.endswith(".ProgramModelSeed.cs")})
    compare("variant seeds", seeds, paths(variant, after, "ProgramModelSeed"))
    compare("variant contracts", interfaces, paths(variant, after, "ProgramModelContract"))
    bridge = seeds | interfaces
    compare("default Compile", bridge, bridge & paths(default, before, "Compile"))
    compare("contracts Compile", interfaces, bridge & paths(default, shared, "Compile"))
    compiled = paths(variant, after, "Compile")

    def exclude_bridge(inputs):
        compare("variant Compile", set(), bridge & inputs)

    exclude_bridge(compiled)
    print(f"{len(seeds)} seeds ({len(suffix)} suffix, {len(seeds - suffix)} explicit), "
          f"{len(interfaces)} contracts in default, none in variant ({len(compiled)} inputs)")
    require(seeds - suffix, "No explicit seeds for the discrepancy probe")
    probe = min(seeds - suffix)
    try:
        exclude_bridge(compiled | {probe})
    except ValueError as error:
        print(f"Injected seed rejected: {error}")
    else:
        raise ValueError("Injected seed escaped detection")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def provenance(folder, source, assembly, headers):
    lines = (folder / "provenance.txt").read_text().splitlines()
    require(lines[:len(headers)] == headers, f"Wrong provenance headers: {lines[:len(headers)]}")
    files = {p.relative_to(source) for p in source.rglob("*.mist")}
    require(files, f"No sources in {source}")
    staged = folder / "source"
    compare("staged Mist files", files, {p.relative_to(staged) for p in staged.rglob("*.mist")})
    hashes = {}
    for path in files:
        value = digest(source / path)
        require(value == digest(staged / path), f"Wrong staged source: {path}")
        hashes[f"source/{path}"] = value
    hashes[f"bin/{assembly}"] = digest(folder / "bin" / assembly)
    expected = sorted(f"{value}  {name}" for name, value in hashes.items())
    require(sorted(lines[len(headers):]) == expected, f"Provenance mismatch: {folder}")
    print(f"{assembly}: matched {len(files)} sources and assembly SHA-256")


def references(before, after, output, storm, model, contracts):
    for path in [storm / "MistStormTarget.dll", storm / "MistStormSeam.dll",
                 model / "MistProgramModel.dll", model / contracts.name]:
        name = path.stem

        def matching(items):
            return [item for item in items["ReferencePathWithRefAssemblies"]
                    if item["FusionName"].split(",")[0] == name]

        require(not matching(before), f"Unexpected default reference: {name}")
        found = matching(after)
        require(len(found) == 1 and Path(found[0]["FullPath"]).resolve() == path,
                f"Wrong variant reference: {name}")
        value = digest(path)
        for copy in [output.parent / path.name, model / path.name]:
            require(digest(copy) == value, f"Assembly mismatch: {copy}")
        if path.name == contracts.name:
            require(digest(contracts) == value, "Contracts differ from checkout build")
        print(found[0]["FusionName"], value)


def missing_model(root, env, contracts):
    partial = root.parent / "contracts-only"
    partial.mkdir()
    shutil.copyfile(contracts, partial / contracts.name)
    log = root.parent / "missing.log"
    with log.open("w") as stream:
        result = subprocess.run(["dotnet", "build", CORE, "--nologo", "--tl:off"],
                                cwd=root, env=dict(env, ProgramModelMistArtifacts=str(partial)),
                                stdout=stream, stderr=subprocess.STDOUT)
    lines = log.read_text().splitlines()
    warnings = [line for line in lines if "warning " in line]
    errors = [line for line in lines if "error " in line]
    require(result.returncode == 1 and warnings and all(
        re.search(r"warning MSB(3106|3245):", line) and str(partial / "MistProgramModel.dll") in line
        for line in warnings), f"Expected only the missing model reference warning: {log}")
    require(all(re.search(r"error CS(0246|0538|0103):", line) for line in errors)
            and any("error CS0246:" in line and "'FieldResult'" in line for line in errors),
            f"Expected missing model types without setup errors: {log}")
    print(f"Missing model rejected (exit 1, CS0246 FieldResult): {log}")


def main():
    revision = git(REPO, "rev-parse", "HEAD")
    require(not git(REPO, "status", "--porcelain"), "Commit changes before verifying HEAD")
    require(not Path(tempfile.gettempdir()).resolve().is_relative_to(REPO), "Set TMPDIR outside the checkout")
    scratch = Path(tempfile.mkdtemp(prefix="mist-bridge-")).resolve()
    print(f"Verifying {revision} in {scratch}", flush=True)
    default, variant, missing = [scratch / name for name in ("default", "variant", "missing")]
    for root in (default, variant, missing):
        checkout(root, revision)

    env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US")
    for name in ("StormMistArtifacts", "ProgramModelMistArtifacts", "MIST_CLI"):
        env.pop(name, None)
    before, _ = build(default, CORE, "default", env)
    subprocess.run(["dotnet", "build", "Source/Mist.CLI", "-warnaserror"], cwd=default, env=env, check=True)
    cli, = (default / "Source/Mist.CLI/bin/Debug/net10.0").rglob("mist.dll")
    storm, model = scratch / "storm", scratch / "model"
    for script, args in [("storm-target", [storm]), ("program-model-target", [storm / "bin", model])]:
        with (scratch / f"{script}.log").open("w") as log:
            subprocess.run([f"tools/{script}/build.sh", *args], cwd=default, check=True,
                           env=dict(env, MIST_CLI=str(cli)), stdout=log)

    commit = f"mist {revision}"
    compiler = f"compiler {cli}"
    provenance(storm, storm / "source", "MistStormTarget.dll",
               [commit, f"storm {git(default / STORM, 'rev-parse', 'HEAD')}", compiler])
    provenance(model, default / "Source/Mist.ProgramModel", "MistProgramModel.dll", [commit, compiler])
    shared, contracts = build(default, CONTRACTS, "contracts", env)
    env.update(StormMistArtifacts=str(storm / "bin"), ProgramModelMistArtifacts=str(model / "bin"))
    after, output = build(variant, CORE, "variant", env)
    check_inputs(default, variant, before, after, shared)
    references(before, after, output, storm / "bin", model / "bin", contracts)
    missing_model(missing, env, contracts)
    print(f"Bridge verified: {scratch}")


if __name__ == "__main__":
    main()
