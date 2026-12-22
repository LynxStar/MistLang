#!/usr/bin/env python3
"""MIST-3043 wrapper: one untimed preparation build, then one wrapper-timed ledger run.

usage: capture.py <scratch-dir> <variant> <label> [--warmup] [--target <project>] [--filter <vstest filter>]

The timed series used the defaults (Mist.slnx, no filter); --target and --filter serve the fixed-input owner runs.

variant plain     no instrumentation
variant end       DOTNET_STARTUP_HOOKS recorder, end-of-process record only
variant timeline  recorder plus 250 ms counter samples and the tiering event listener
variant owner     temporary owner-thread patch must already be applied; recorder in end mode

The ledger subprocess inherits stdout and stderr. Nothing here pipes or filters it.
"""
import argparse
import hashlib
import json
import os
import pathlib
import re
import subprocess
import time

repo = pathlib.Path(__file__).resolve().parents[4]
DOTNET_DIR = "/Users/lynxstar/.dotnet"
ALLOW = ("DOTNET_USE_POLLING_FILE_WATCHER", "MSBUILDDISABLENODEREUSE", "LEDGER_NO_BUILD", "DOTNET_STARTUP_HOOKS",
         "MIST3043_GC_DIR", "MIST3043_GC_MODE", "MIST3043_OWNER_DIR", "DOTNET_gcServer", "DOTNET_GCServer",
         "DOTNET_gcConcurrent", "DOTNET_GCHeapCount", "DOTNET_TieredCompilation", "DOTNET_TieredPGO",
         "DOTNET_TC_QuickJitForLoops", "DOTNET_ReadyToRun", "COMPlus_gcServer", "COMPlus_TieredCompilation")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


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
    parser.add_argument("variant", choices=("plain", "end", "timeline", "owner"))
    parser.add_argument("label")
    parser.add_argument("--warmup", action="store_true")
    parser.add_argument("--target", default="Mist.slnx")
    parser.add_argument("--filter")
    args = parser.parse_args()
    scratch = (repo / args.scratch).resolve()
    attempts = scratch / "attempts"
    attempts.mkdir(parents=True, exist_ok=True)
    target = attempts / (args.label + ".json")
    if target.exists():
        raise SystemExit(f"{target} exists; attempts are never overwritten")
    env = dict(os.environ)
    env["PATH"] = DOTNET_DIR + os.pathsep + env.get("PATH", "")
    env["DOTNET_USE_POLLING_FILE_WATCHER"] = "1"
    env["MSBUILDDISABLENODEREUSE"] = "1"
    for name in ("DOTNET_STARTUP_HOOKS", "MIST3043_GC_DIR", "MIST3043_GC_MODE", "MIST3043_OWNER_DIR"):
        env.pop(name, None)
    status = subprocess.run(["git", "status", "--porcelain"], cwd=repo, capture_output=True, text=True).stdout.splitlines()
    record = {"schema": 1, "label": args.label, "variant": args.variant, "warmup": args.warmup,
              "head": subprocess.run(["git", "rev-parse", "HEAD"], cwd=repo, capture_output=True, text=True).stdout.strip(),
              "git_status": status}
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
    env["LEDGER_NO_BUILD"] = "1"
    if args.variant != "plain":
        hook = scratch / "recorder" / "GcRecorder.dll"
        directory = scratch / "gc" / args.label
        directory.mkdir(parents=True)
        env["DOTNET_STARTUP_HOOKS"] = str(hook)
        env["MIST3043_GC_DIR"] = str(directory)
        env["MIST3043_GC_MODE"] = "timeline" if args.variant == "timeline" else "end"
        record["recorder"] = {"sha256": sha(hook), "bytes": hook.stat().st_size, "directory": str(directory.relative_to(repo))}
    if args.variant == "owner":
        directory = scratch / "owner" / args.label
        directory.mkdir(parents=True)
        env["MIST3043_OWNER_DIR"] = str(directory)
        record["owner_directory"] = str(directory.relative_to(repo))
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
    record["exclusion"] = "warmup" if args.warmup else ("nonzero ledger exit; triage required" if record["exit"] else None)
    target.write_text(json.dumps(record, indent=2) + "\n")
    print(f"mist3043: {args.label} variant={args.variant} exit={record['exit']} elapsed={record['elapsed_seconds']:.6f}s", flush=True)


if __name__ == "__main__":
    main()
