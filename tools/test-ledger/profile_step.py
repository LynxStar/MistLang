#!/usr/bin/env python3
"""Reversible attribution-only component timer; child stdout/stderr stay inherited."""
import json
from pathlib import Path
import subprocess
import sys
import time

start = time.perf_counter()
code = subprocess.run(sys.argv[2:]).returncode
record = {"command": sys.argv[2:], "start": start, "finish": time.perf_counter(), "exit": code}
with (Path(sys.argv[1]) / "component-timings.jsonl").open("a") as stream:
    stream.write(json.dumps(record) + "\n")
raise SystemExit(code)
