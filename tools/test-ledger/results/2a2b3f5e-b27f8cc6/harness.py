#!/usr/bin/env python3
"""MIST-3044 fixed-input harness run. usage: harness.py <scratch-dir> <label> [--warmups 5] [--repeats 30]

Needs the probe applied and the solution built with it. Builds harness/Harness.csproj into its ignored bin and obj (untimed), then runs it
once with MIST3044_DIR=<scratch>/builds/<label>. Stdout and stderr are inherited.
"""
import argparse
import hashlib
import json
import os
import pathlib
import subprocess
import sys

sys.dont_write_bytecode = True
import time

here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
sys.path.insert(0, str(here))
import capture  # noqa: E402


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("scratch")
    parser.add_argument("label")
    parser.add_argument("--warmups", type=int, default=5)
    parser.add_argument("--repeats", type=int, default=30)
    args = parser.parse_args()
    scratch = (repo / args.scratch).resolve()
    target = scratch / "attempts" / (args.label + ".json")
    if target.exists():
        raise SystemExit(f"{target} exists; attempts are never overwritten")
    state = subprocess.run([sys.executable, str(here / "probe.py"), "status"], capture_output=True, text=True, check=True).stdout.split()[0]
    if state != "applied":
        raise SystemExit("the harness needs the probe applied")
    env = dict(os.environ)
    env["PATH"] = capture.DOTNET_DIR + os.pathsep + env.get("PATH", "")
    env["DOTNET_USE_POLLING_FILE_WATCHER"] = "1"
    env["MSBUILDDISABLENODEREUSE"] = "1"
    env.pop("MIST3044_STACKS", None)
    out = here / "harness" / "bin" / "Debug" / "net10.0"
    prep = scratch / "prep" / (args.label + ".txt")
    prep.parent.mkdir(parents=True, exist_ok=True)
    with prep.open("w") as log:
        code = subprocess.run(["dotnet", "build", str(here / "harness" / "Harness.csproj")],
                              cwd=repo, env=env, stdout=log, stderr=subprocess.STDOUT).returncode
    text = prep.read_text()
    record = {"schema": 1, "label": args.label, "variant": "harness", "warmups": args.warmups, "repeats": args.repeats,
              "head": subprocess.run(["git", "rev-parse", "HEAD"], cwd=repo, capture_output=True, text=True).stdout.strip(),
              "git_status": subprocess.run(["git", "status", "--porcelain"], cwd=repo, capture_output=True, text=True).stdout.splitlines(),
              "probe_patch_sha256": capture.patch_sha(),
              "harness_sha256": {name: capture.sha(here / "harness" / name) for name in ("Harness.cs", "Harness.csproj")},
              "preparation": {"exit": code, "zero_warnings": "0 Warning(s)" in text, "zero_errors": "0 Error(s)" in text, "sha256": capture.sha(prep)}}
    if code or not record["preparation"]["zero_warnings"]:
        record.update(exclusion="harness build failed or reported warnings", exit=code)
        target.write_text(json.dumps(record, indent=2) + "\n")
        raise SystemExit(1)
    record["mist_core_sha256"] = capture.sha(out / "Mist.Core.dll")
    directory = scratch / "builds" / args.label
    directory.mkdir(parents=True)
    env["MIST3044_DIR"] = str(directory)
    record["builds_directory"] = str(directory.relative_to(repo))
    record["command"] = ["dotnet", "harness/bin/Debug/net10.0/Mist.Tests.dll", str(args.warmups), str(args.repeats)]
    record["environment"] = {key: env.get(key) for key in capture.ALLOW}
    record["before"] = capture.load_snapshot()
    begin = time.perf_counter()
    record["exit"] = subprocess.Popen(["dotnet", str(out / "Mist.Tests.dll"), str(args.warmups), str(args.repeats)], cwd=repo, env=env).wait()
    record["elapsed_seconds"] = time.perf_counter() - begin
    record["after"] = capture.load_snapshot()
    record["raw"] = [{"path": str(p.relative_to(repo)), "bytes": p.stat().st_size, "sha256": hashlib.sha256(p.read_bytes()).hexdigest()}
                     for p in sorted(directory.glob("*.tsv"))]
    record["exclusion"] = "nonzero harness exit" if record["exit"] else None
    target.write_text(json.dumps(record, indent=2) + "\n")
    print(f"mist3044: {args.label} variant=harness exit={record['exit']} elapsed={record['elapsed_seconds']:.6f}s", flush=True)


if __name__ == "__main__":
    main()
