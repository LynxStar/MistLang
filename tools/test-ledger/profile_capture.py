#!/usr/bin/env python3
"""Profile a built/restored developer loop without capturing ledger stdout/stderr."""
import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import time


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def command(args):
    return subprocess.check_output(args, text=True).strip()


def load_snapshot():
    rows = []
    for line in command(["ps", "-axo", "pid,ppid,pcpu,rss,etime,comm"]).splitlines()[1:]:
        fields = line.split(None, 5)
        if len(fields) == 6:
            if any(name in fields[5].lower() for name in ("dotnet", "testhost", "msbuild", "vbcscompiler")) or float(fields[2]) >= 1:
                fields[5] = Path(fields[5]).name
                rows.append(dict(zip(("pid", "ppid", "cpu_percent", "rss_kib", "elapsed", "command"), fields)))
    return {"load": os.getloadavg(), "processes": rows}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("stratum", choices=["build-inclusive", "test-only"])
    parser.add_argument("label")
    parser.add_argument("--warmup", action="store_true")
    parser.add_argument("--instrumentation", default="none")
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[2]
    os.chdir(repo)
    args.output.mkdir(parents=True, exist_ok=True)
    target = args.output / (args.label + ".json")
    if target.exists():
        raise SystemExit(f"Refusing to overwrite {target}")
    env = os.environ.copy()
    env.update(DOTNET_USE_POLLING_FILE_WATCHER="1", MSBUILDDISABLENODEREUSE="1")
    env.pop("LEDGER_NO_BUILD", None)
    scratch = repo / "TestResults" / "profile" / args.label
    scratch.mkdir(parents=True, exist_ok=False)
    prep = scratch / "preparation-build.log"
    started = datetime.datetime.now(datetime.timezone.utc).isoformat()
    with prep.open("w") as stream:
        status = subprocess.run(["dotnet", "build", "Mist.slnx"], env=env,
                                stdout=stream, stderr=subprocess.STDOUT).returncode
    text = prep.read_text()
    record = {"schema": 1, "label": args.label, "stratum": args.stratum,
              "warmup": args.warmup, "instrumentation": args.instrumentation,
              "utc": started, "source": command(["git", "rev-parse", "HEAD"]),
              "dirty": command(["git", "status", "--short"]),
              "diff_sha256": hashlib.sha256(subprocess.check_output(["git", "diff", "HEAD"])).hexdigest(),
              "preparation": {"command": ["dotnet", "build", "Mist.slnx"],
                              "path": str(prep.relative_to(repo)), "sha256": sha(prep),
                              "bytes": prep.stat().st_size, "exit": status,
                              "zero_warnings": bool(re.search(r"\b0 Warning\(s\)", text))},
              "before": load_snapshot()}
    if status or not record["preparation"]["zero_warnings"]:
        record.update(exclusion="Preparation failed or did not report zero warnings", exit=status)
        target.write_text(json.dumps(record, indent=2) + "\n")
        print(text)
        raise SystemExit(1)
    if args.stratum == "test-only":
        env["LEDGER_NO_BUILD"] = "1"
    cmd = ["tools/test-ledger/run.sh", "Mist.slnx"]
    record["command"] = cmd
    record["environment"] = {key: env.get(key) for key in (
        "DOTNET_USE_POLLING_FILE_WATCHER", "MSBUILDDISABLENODEREUSE", "LEDGER_NO_BUILD",
        "DOTNET_GCServer", "DOTNET_TieredCompilation", "DOTNET_TieredPGO", "COMPlus_gcServer",
        "MIST_PROFILE_DIR", "MIST_PROFILE_ACTIVE")}
    begin = time.perf_counter()
    child = subprocess.Popen(cmd, env=env)
    record["ledger_pid"] = child.pid
    record["exit"] = child.wait()
    record["elapsed_seconds"] = time.perf_counter() - begin
    record["after"] = load_snapshot()
    ledger = (repo / "TestResults/ledger/latest").resolve()
    record["ledger"] = str(ledger.relative_to(repo))
    record["raw"] = [{"path": str(p.relative_to(repo)), "bytes": p.stat().st_size, "sha256": sha(p)}
                     for p in sorted(ledger.rglob("*")) if p.is_file()]
    record["summary"] = (ledger / "summary.txt").read_text() if (ledger / "summary.txt").exists() else None
    record["failures"] = (ledger / "failures.txt").read_text() if (ledger / "failures.txt").exists() else None
    record["build_reported_elapsed"] = re.findall(r"Time Elapsed (.*)", (ledger / "build.log").read_text()) if (ledger / "build.log").exists() else []
    record["ledger_outcome"] = re.findall(r"^outcome: (.*)$", (ledger / "env.txt").read_text(), re.M)
    record["exclusion"] = "warmup" if args.warmup else ("nonzero ledger exit; triage required" if record["exit"] else None)
    target.write_text(json.dumps(record, indent=2) + "\n")
    print(f"profile: {args.label} exit={record['exit']} elapsed={record['elapsed_seconds']:.6f}s input={target}", flush=True)
    raise SystemExit(record["exit"])


if __name__ == "__main__":
    main()
