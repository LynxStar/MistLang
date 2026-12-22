#!/usr/bin/env python3
"""Record the MIST-3044 restoration checks. usage: checks.py <scratch-dir>

Reads the restored-tree build and format transcripts from ignored scratch and the current tree, and writes checks.json beside this file.
"""
import hashlib
import json
import pathlib
import re
import subprocess
import sys

here = pathlib.Path(__file__).resolve().parent
repo = here.parents[3]
scratch = (repo / sys.argv[1]).resolve()
START = "2a2b3f5ed8f06f2bf7184ba25d47defcfc34194f"
git = lambda *argv: subprocess.run(["git", *argv], cwd=repo, capture_output=True, text=True)
build = (scratch / "restored-build.txt").read_text()
fmt = (scratch / "format.txt").read_text()
core = hashlib.sha256((repo / "Test/Mist.Tests/bin/Debug/net10.0/Mist.Core.dll").read_bytes()).hexdigest()
attempts = {p.stem: json.loads(p.read_text()) for p in (scratch / "attempts").glob("*.json")}
report = {
    "schema": 1,
    "restored_build": {"command": "dotnet build Mist.slnx", "zero_warnings": bool(re.search(r"\b0 Warning\(s\)", build)), "zero_errors": bool(re.search(r"\b0 Error\(s\)", build)),
                       "exit_line": build.strip().splitlines()[-1], "transcript_sha256": hashlib.sha256(build.encode()).hexdigest()},
    "format": {"command": "dotnet format Mist.slnx --verify-no-changes", "exit_line": fmt.strip().splitlines()[-1],
               "transcript_sha256": hashlib.sha256(fmt.encode()).hexdigest()},
    "git_diff_check": {"command": "git diff --check " + START, "exit": git("diff", "--check", START).returncode},
    "source_test_diff_against_start": git("diff", "--stat", START, "--", "Source", "Test", "samples", "Mist.slnx").stdout,
    "source_test_status": git("status", "--porcelain", "--", "Source", "Test", "samples", "Mist.slnx").stdout,
    "storm_status": git("-C", "Source/Storm.SourceGenerator", "status", "--porcelain").stdout,
    "storm_head": git("-C", "Source/Storm.SourceGenerator", "rev-parse", "HEAD").stdout.strip(),
    "probe_state": subprocess.run([sys.executable, str(here / "probe.py"), "status"], capture_output=True, text=True).stdout.split()[0],
    "probe_file_exists": (repo / "Source/Mist/ProgramModel/Construction/M3044Probe.cs").exists(),
    "mist_core_sha256_after_restore": core,
    "mist_core_sha256_equals_unprobed_attempts": all(attempts[name]["mist_core_sha256"] == core for name in ("plain-1", "plain-2")),
    "mist_core_sha256_probed_attempts": sorted({a["mist_core_sha256"] for a in attempts.values() if a["variant"] != "plain" and a.get("mist_core_sha256")}),
}
(here / "checks.json").write_text(json.dumps(report, indent=1, sort_keys=True) + "\n")
print(json.dumps(report, indent=1, sort_keys=True))
