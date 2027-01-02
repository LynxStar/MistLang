"""Collect file evidence independently of the caller's generation and version labels."""

import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import tempfile


def resolve(command, exists=os.path.exists, which=shutil.which):
    if exists(command):
        tokens = [command]
    else:
        prefix, _, rest = command.partition(" ")
        if prefix == "dotnet" and rest.lower().endswith(".dll") and exists(rest):
            tokens = [prefix, rest]
        else:
            try:
                tokens = shlex.split(command)
            except ValueError:
                tokens = [command]
    if not tokens:
        return [command]
    launcher = tokens[0]
    if os.path.dirname(launcher) or exists(launcher):
        launcher = os.path.abspath(launcher)
    else:
        found = which(launcher)
        if found:
            launcher = os.path.abspath(found)
    args = [os.path.abspath(t) if exists(t) else t for t in tokens[1:]]
    if len(args) == 1 and args[0].lower().endswith(".dll"):
        args[0] = os.path.abspath(args[0])
    return [launcher, *args]


def open_binary(path):
    if not path.is_file():
        raise FileNotFoundError(path)
    return path.open("rb")


def fingerprint(path, opener=open_binary):
    if path and os.path.isabs(path):
        try:
            with opener(Path(path)) as stream:
                return {"path": str(path), "sha256": hashlib.file_digest(stream, "sha256").hexdigest()}
        except OSError:
            pass
    return {"path": str(path) if path else None, "sha256": None}


def host_paths(lines):
    paths = {}
    for line in lines:
        match = re.match(r"Adding tpa entry: (.+), AssemblyVersion:", line)
        if match:
            path = Path(match[1])
            if path.name.lower() in ("mist.dll", "mist.core.dll", "system.private.corelib.dll"):
                paths[path.name.lower()] = path
    return paths


def compiler_files(argv, cwd):
    version, paths = "unknown", {}
    with tempfile.TemporaryDirectory() as folder:
        for verb in ("version", "--version"):
            trace = Path(folder, verb + ".log")
            env = dict(os.environ, DOTNET_HOST_TRACE="1", DOTNET_HOST_TRACEFILE=str(trace))
            try:
                proc = subprocess.run([*argv, verb], cwd=cwd, env=env, capture_output=True,
                                      text=True, errors="replace", timeout=120)
                if proc.returncode == 0 and proc.stdout.strip():
                    version = proc.stdout.strip()
                    if trace.is_file():
                        with trace.open(encoding="utf-8", errors="replace") as lines:
                            paths = host_paths(lines)
                    break
            except (OSError, subprocess.TimeoutExpired):
                continue

    entry = paths.get("mist.dll")
    if len(argv) == 2 and Path(argv[0]).stem.lower() == "dotnet" and argv[1].lower().endswith(".dll"):
        entry = os.path.realpath(argv[1])
    return version, {
        "launcher": fingerprint(os.path.realpath(argv[0]) if os.path.isabs(argv[0]) else argv[0]),
        "entryAssembly": fingerprint(entry),
        "implementation": fingerprint(paths.get("mist.core.dll")),
        "runtime": fingerprint(paths.get("system.private.corelib.dll")),
    }


def reference_packs(sdks):
    roots = {Path(match[1]).parent for line in sdks.splitlines()
             if (match := re.search(r"\[(.+)\]$", line))}
    return sorted(str(ref) for root in roots
                  for ref in root.glob("packs/Microsoft.NETCore.App.Ref/*/ref/net*"))


def generator_record(record, manifest):
    if record.get("Version") != 1 or record.get("ConsumerManifestPath") != manifest:
        return None
    keys = ("ToolchainIdentity", "GeneratorIdentity", "RunKey")
    if all(isinstance(record.get(k), str) and re.fullmatch("[0-9a-f]{64}", record[k]) for k in keys):
        return {k: record[k] for k in keys}
    return None


def generators(cache, project):
    records = []
    for path in Path(cache).glob("generators/*/runs/*/provenance.json"):
        try:
            data = json.loads(path.read_bytes())
            if isinstance(data, dict) and (record := generator_record(data, str(project / "mist.toml"))):
                records.append(record)
        except (OSError, ValueError):
            continue
    return records or None
