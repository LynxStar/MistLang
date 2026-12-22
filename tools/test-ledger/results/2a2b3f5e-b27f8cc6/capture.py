#!/usr/bin/env python3
"""MIST-3044 wrapper: one untimed preparation build, then one wrapper-timed ledger run.

usage: capture.py <scratch-dir> <variant> <label> [--target <project>] [--filter <vstest filter>] [--no-stacks]

variant plain   the probe patch must be absent
variant probe   the probe patch must be applied (probe.py apply); MIST3044_DIR is set to <scratch>/builds/<label>

The ledger subprocess inherits stdout and stderr. Nothing here pipes or filters it.
"""
import argparse
import gzip
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import time

here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
DOTNET_DIR = "/Users/lynxstar/.dotnet"
ALLOW = ("DOTNET_USE_POLLING_FILE_WATCHER", "MSBUILDDISABLENODEREUSE", "LEDGER_NO_BUILD", "DOTNET_STARTUP_HOOKS", "MIST3044_DIR",
         "MIST3044_STACKS", "DOTNET_gcServer", "DOTNET_GCServer", "DOTNET_gcConcurrent", "DOTNET_GCHeapCount", "DOTNET_TieredCompilation",
         "DOTNET_TieredPGO", "DOTNET_TC_QuickJitForLoops", "DOTNET_ReadyToRun", "COMPlus_gcServer", "COMPlus_TieredCompilation")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def patch_sha():
    return hashlib.sha256(gzip.decompress((here / "probe.patch.gz").read_bytes())).hexdigest()


def load_snapshot():
    listing = subprocess.run(["ps", "-axo", "pid,pcpu,etime,comm"], capture_output=True, text=True).stdout
    rows = []
    for line in listing.splitlines()[1:]:
        parts = line.split(None, 3)
        if len(parts) == 4 and re.search(r"dotnet|testhost|MSBuild|VBCSCompiler", parts[3]):
            rows.append({"pid": int(parts[0]), "pcpu": parts[1], "etime": parts[2], "name": os.path.basename(parts[3])})
    return {"utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()), "loadavg": list(os.getloadavg()), "dotnet_processes": rows}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("scratch")
    parser.add_argument("variant", choices=("plain", "probe"))
    parser.add_argument("label")
    parser.add_argument("--target", default="Mist.slnx")
    parser.add_argument("--filter")
    parser.add_argument("--no-stacks", action="store_true")
    args = parser.parse_args()
    scratch = (repo / args.scratch).resolve()
    attempts = scratch / "attempts"
    attempts.mkdir(parents=True, exist_ok=True)
    target = attempts / (args.label + ".json")
    if target.exists():
        raise SystemExit(f"{target} exists; attempts are never overwritten")
    probe_state = subprocess.run([sys.executable, str(here / "probe.py"), "status"], capture_output=True, text=True, check=True).stdout.split()[0]
    if probe_state != {"plain": "absent", "probe": "applied"}[args.variant]:
        raise SystemExit(f"variant {args.variant} needs the probe {'absent' if args.variant == 'plain' else 'applied'}; it is {probe_state}")
    env = dict(os.environ)
    env["PATH"] = DOTNET_DIR + os.pathsep + env.get("PATH", "")
    env["DOTNET_USE_POLLING_FILE_WATCHER"] = "1"
    env["MSBUILDDISABLENODEREUSE"] = "1"
    for name in ("DOTNET_STARTUP_HOOKS", "MIST3044_DIR", "MIST3044_STACKS"):
        env.pop(name, None)
    record = {"schema": 1, "label": args.label, "variant": args.variant,
              "head": subprocess.run(["git", "rev-parse", "HEAD"], cwd=repo, capture_output=True, text=True).stdout.strip(),
              "git_status": subprocess.run(["git", "status", "--porcelain"], cwd=repo, capture_output=True, text=True).stdout.splitlines(),
              "probe_patch_sha256": patch_sha() if args.variant == "probe" else None}
    prep = scratch / "prep" / (args.label + ".txt")
    prep.parent.mkdir(parents=True, exist_ok=True)
    with prep.open("w") as out:
        code = subprocess.run(["dotnet", "build", "Mist.slnx"], cwd=repo, env=env, stdout=out, stderr=subprocess.STDOUT).returncode
    text = prep.read_text()
    record["preparation"] = {"command": ["dotnet", "build", "Mist.slnx"], "exit": code, "sha256": sha(prep), "bytes": prep.stat().st_size,
                             "zero_warnings": bool(re.search(r"\b0 Warning\(s\)", text)), "zero_errors": bool(re.search(r"\b0 Error\(s\)", text)),
                             "reported_elapsed": re.findall(r"Time Elapsed (.*)", text)}
    if code or not record["preparation"]["zero_warnings"]:
        record.update(exclusion="preparation build failed or reported warnings", exit=code)
        target.write_text(json.dumps(record, indent=2) + "\n")
        raise SystemExit(1)
    record["mist_core_sha256"] = sha(repo / "Test/Mist.Tests/bin/Debug/net10.0/Mist.Core.dll")
    env["LEDGER_NO_BUILD"] = "1"
    if args.variant == "probe":
        directory = scratch / "builds" / args.label
        directory.mkdir(parents=True)
        env["MIST3044_DIR"] = str(directory)
        if args.no_stacks:
            env["MIST3044_STACKS"] = "0"
        record["builds_directory"] = str(directory.relative_to(repo))
    record["command"] = ["tools/test-ledger/run.sh", args.target] + (["--filter", args.filter] if args.filter else [])
    record["environment"] = {key: env.get(key) for key in ALLOW}
    record["before"] = load_snapshot()
    begin = time.perf_counter()
    child = subprocess.Popen(record["command"], cwd=repo, env=env)
    record["exit"] = child.wait()
    record["elapsed_seconds"] = time.perf_counter() - begin
    record["after"] = load_snapshot()
    ledger = (repo / "TestResults/ledger/latest").resolve()
    record["ledger"] = str(ledger.relative_to(repo))
    record["raw"] = [{"path": str(p.relative_to(repo)), "bytes": p.stat().st_size, "sha256": sha(p)}
                     for p in sorted(ledger.rglob("*")) if p.is_file()]
    for name in ("summary", "failures"):
        path = ledger / (name + ".txt")
        record[name] = path.read_text() if path.exists() else None
    record["ledger_outcome"] = re.findall(r"^outcome: (.*)$", (ledger / "env.txt").read_text(), re.M)
    record["exclusion"] = "nonzero ledger exit; triage required" if record["exit"] else None
    target.write_text(json.dumps(record, indent=2) + "\n")
    print(f"mist3044: {args.label} variant={args.variant} exit={record['exit']} elapsed={record['elapsed_seconds']:.6f}s", flush=True)


if __name__ == "__main__":
    main()
