#!/usr/bin/env python3
"""Audit xUnit parallelisation and collection configuration of the four test projects at HEAD.

  source_audit.py <source-audit.json>

Reads tracked files only (git ls-files, including the Storm submodule's own index), so build
output cannot leak in. Every hit keeps its path, line and text; every scanned file set keeps a
count and a combined hash, so an absent setting is an observed absence, not an unsearched one.
"""
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys

REPO = Path(__file__).resolve().parents[4]
PROJECTS = {
    "storm.sourcegenerator.tests.dll": "Source/Storm.SourceGenerator/Test/Storm.SourceGenerator.Tests",
    "storm.consumerintegration.tests.dll": "Test/Mist.StormIntegration.Tests",
    "mist.tests.dll": "Test/Mist.Tests",
    "mist.cli.tests.dll": "Test/Mist.CLI.Tests",
}
SETTINGS = re.compile(r"CollectionBehavior|DisableTestParallelization|MaxParallelThreads|maxParallelThreads|"
                      r"parallelizeAssembly|parallelizeTestCollections|parallelAlgorithm|TestCaseOrderer|"
                      r"TestCollectionOrderer|(?<![A-Za-z])TestFramework\(|RunSettingsFilePath|VSTestSetting|"
                      r"ServerGarbageCollect|ConcurrentGarbageCollect|TieredCompilation|TieredPGO|"
                      r"System\.GC\.|AssemblyFixture")
DEFINITION = re.compile(r"\[CollectionDefinition\((.*)\)\]")
USAGE = re.compile(r"^\s*\[Collection\((.*)\)\]")
CLASS = re.compile(r"\b(?:class|record)\s+([A-Za-z_][A-Za-z0-9_]*)")
NAMESPACE = re.compile(r"^\s*namespace\s+([A-Za-z0-9_.]+)")
FIXTURE = re.compile(r"\b(IClassFixture|ICollectionFixture|IAsyncLifetime)\b")
WAIT = re.compile(r"\b(Task\.Delay|Thread\.Sleep)\s*\(")


def tracked(directory):
    base = REPO / directory
    top = subprocess.check_output(["git", "-C", str(base), "rev-parse", "--show-toplevel"], text=True).strip()
    names = subprocess.check_output(["git", "-C", str(base), "ls-files", "-z", "."]).decode().split("\0")
    return sorted((base / name).resolve() for name in names if name), top


def relative(path):
    return str(path.relative_to(REPO.resolve()))


def audit(assembly, directory):
    files, top = tracked(directory)
    digest = hashlib.sha256()
    settings, definitions, usages, fixtures, waits, runner_configs = [], [], [], {}, [], []
    for path in files:
        data = path.read_bytes()
        digest.update(relative(path).encode() + b"\0" + hashlib.sha256(data).digest())
        if path.name in ("xunit.runner.json",) or path.suffix == ".runsettings":
            runner_configs.append({"path": relative(path), "text": data.decode()})
        if path.suffix not in (".cs", ".csproj", ".json", ".props", ".targets", ".runsettings"):
            continue
        lines = data.decode("utf-8", errors="replace").splitlines()
        namespace = None
        for number, line in enumerate(lines, 1):
            found = NAMESPACE.match(line)
            if found and path.suffix == ".cs":
                namespace = found[1]
            if SETTINGS.search(line):
                settings.append({"path": relative(path), "line": number, "text": line.strip()})
            if path.suffix != ".cs":
                continue
            found = DEFINITION.search(line)
            if found:
                following = next((CLASS.search(later) for later in lines[number:number + 6] if CLASS.search(later)), None)
                definitions.append({"path": relative(path), "line": number, "arguments": found[1],
                                    "class": following[1] if following else None, "namespace": namespace})
            found = USAGE.match(line)
            if found:
                following = next((CLASS.search(later) for later in lines[number:number + 8] if CLASS.search(later)), None)
                usages.append({"path": relative(path), "line": number, "argument": found[1],
                               "class": following[1] if following else None, "namespace": namespace,
                               "full_class": f"{namespace}.{following[1]}" if following and namespace else None})
            for name in FIXTURE.findall(line):
                fixtures[name] = fixtures.get(name, 0) + 1
            if WAIT.search(line):
                waits.append({"path": relative(path), "line": number, "text": line.strip()[:200]})
    derived = []
    for usage in usages:
        pattern = re.compile(r"\bclass\s+[A-Za-z0-9_]+\s*(?:\([^)]*\))?\s*:\s*[^{]*\b" + re.escape(usage["class"] or "\0") + r"\b")
        for path in files:
            if path.suffix == ".cs":
                for number, line in enumerate(path.read_text(errors="replace").splitlines(), 1):
                    if pattern.search(line):
                        derived.append({"base": usage["class"], "path": relative(path), "line": number, "text": line.strip()})
    packages = []
    for path in files:
        if path.suffix == ".csproj":
            for number, line in enumerate(path.read_text().splitlines(), 1):
                if re.search(r"PackageReference|TargetFramework|ProjectReference|AssemblyName", line):
                    packages.append({"path": relative(path), "line": number, "text": line.strip()})
    return {"assembly": assembly, "directory": directory, "git_toplevel_is_submodule": Path(top) != REPO.resolve(),
            "tracked_files": len(files), "tracked_cs_files": sum(p.suffix == ".cs" for p in files),
            "tracked_tree_sha256": digest.hexdigest(), "runner_config_files": runner_configs,
            "parallelisation_setting_hits": settings, "collection_definitions": definitions,
            "collection_usages": usages, "classes_deriving_from_collection_classes": derived,
            "fixture_interface_mentions": dict(sorted(fixtures.items())),
            "task_delay_or_thread_sleep_text_hits": waits, "project_lines": packages}


def main():
    shared = []
    for name in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json",
                 "Test/Directory.Build.props", "Test/Directory.Build.targets", ".runsettings", "Mist.slnx"):
        path = REPO / name
        shared.append({"path": name, "present": path.exists(),
                       "sha256": hashlib.sha256(path.read_bytes()).hexdigest() if path.exists() else None,
                       "text": path.read_text() if path.exists() and path.stat().st_size < 4000 else None})
    runtime = []
    for assembly, directory in PROJECTS.items():
        for path in sorted((REPO / directory / "bin/Debug/net10.0").glob("*.Tests.runtimeconfig.json")):
            runtime.append({"path": str(path.relative_to(REPO)), "json": json.loads(path.read_text())})
    result = {"schema": 1, "head": subprocess.check_output(["git", "-C", str(REPO), "rev-parse", "HEAD"], text=True).strip(),
              "submodule": subprocess.check_output(["git", "-C", str(REPO), "submodule", "status"], text=True).strip(),
              "shared_configuration_files": shared, "built_runtimeconfig": runtime,
              "projects": [audit(assembly, directory) for assembly, directory in PROJECTS.items()]}
    Path(sys.argv[1]).write_text(json.dumps(result, indent=1) + "\n")
    print(json.dumps({p["assembly"]: {"definitions": len(p["collection_definitions"]), "usages": len(p["collection_usages"]),
                                      "settings": len(p["parallelisation_setting_hits"]),
                                      "runner_configs": len(p["runner_config_files"])} for p in result["projects"]}))


if __name__ == "__main__":
    main()
