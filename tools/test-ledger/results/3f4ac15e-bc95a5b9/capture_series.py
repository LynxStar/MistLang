#!/usr/bin/env python3
"""Serialised MIST-3042 capture: quiet gate, then the accepted profile_capture.py, per attempt.

Usage: capture_series.py <scratch-attempt-dir> <label:stratum[:warmup]>...
The gate never stops a process; it only waits. Other sessions' idle dotnet-family processes
(reused MSBuild nodes, compiler servers) are recorded and tolerated; one using CPU is not. Each gate observation is retained beside the
attempt as <label>.gate.json, and a gate that times out is recorded as not quiet, never dropped.
"""
import json
from pathlib import Path
import re
import subprocess
import sys
import time

REPO = Path(__file__).resolve().parents[4]
CAPTURE = REPO / "tools/test-ledger/profile_capture.py"
FAMILY = ("dotnet", "testhost", "msbuild", "vbcscompiler")
IDLE_FLOOR = 90.0
FAMILY_CPU_CEILING = 1.0
CONSECUTIVE = 3
TIMEOUT_SECONDS = 1200


def observe():
    top = subprocess.check_output(["top", "-l", "2", "-s", "2", "-n", "0"], text=True)
    idle = float(re.findall(r"CPU usage:.*?([\d.]+)% idle", top)[-1])
    rows = subprocess.check_output(["ps", "-axo", "pid,pcpu,comm"], text=True).splitlines()[1:]
    family, busy = [], []
    for row in rows:
        pid, cpu, command = row.split(None, 2)
        name = Path(command).name
        if any(part in name.lower() for part in FAMILY):
            family.append([int(pid), float(cpu), name])
        elif float(cpu) >= 5:
            busy.append([int(pid), float(cpu), name])
    return {"unix": time.time(), "idle_percent": idle, "dotnet_family": family, "busy_other": busy}


def gate(label, directory):
    begin = time.time()
    samples, streak = [], 0
    while streak < CONSECUTIVE and time.time() - begin < TIMEOUT_SECONDS:
        sample = observe()
        samples.append(sample)
        streak = streak + 1 if sample["idle_percent"] >= IDLE_FLOOR and all(row[1] < FAMILY_CPU_CEILING for row in sample["dotnet_family"]) else 0
    record = {"schema": 1, "label": label, "idle_floor_percent": IDLE_FLOOR, "family_cpu_ceiling_percent": FAMILY_CPU_CEILING, "consecutive_required": CONSECUTIVE,
              "timeout_seconds": TIMEOUT_SECONDS, "quiet": streak >= CONSECUTIVE, "waited_seconds": time.time() - begin,
              "samples": samples}
    (directory / (label + ".gate.json")).write_text(json.dumps(record, indent=1) + "\n")
    return record["quiet"]


def main():
    directory = Path(sys.argv[1])
    directory.mkdir(parents=True, exist_ok=True)
    for spec in sys.argv[2:]:
        parts = spec.split(":")
        label, stratum = parts[0], parts[1]
        quiet = gate(label, directory)
        print(f"series: {label} gate quiet={quiet}", flush=True)
        command = [sys.executable, str(CAPTURE), str(directory), stratum, label] + (["--warmup"] if "warmup" in parts[2:] else [])
        status = subprocess.run(command).returncode
        print(f"series: {label} capture exit={status}", flush=True)


if __name__ == "__main__":
    main()
