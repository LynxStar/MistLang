#!/usr/bin/env python3
"""Hash every built dll, runtime config, deps file and copied stdlib file under the solution's bin folders.

usage: binary_manifest.py <output.json>
"""
import hashlib
import json
import pathlib
import subprocess
import sys

repo = pathlib.Path(__file__).resolve().parents[4]
rows = {}
for path in sorted(repo.glob("**/bin/Debug/**/*")):
    relative = str(path.relative_to(repo))
    if path.is_file() and not relative.startswith(("TestResults/", "tools/test-ledger/results/")) and path.suffix in (".dll", ".json", ".mist", ".exe"):
        rows[relative] = hashlib.sha256(path.read_bytes()).hexdigest()
tree = subprocess.run(["git", "status", "--porcelain", "--", "Source", "Test", "samples", "book", "Mist.slnx"], cwd=repo, capture_output=True, text=True).stdout
storm = subprocess.run(["git", "-C", "Source/Storm.SourceGenerator", "status", "--porcelain"], cwd=repo, capture_output=True, text=True).stdout
pathlib.Path(sys.argv[1]).write_text(json.dumps({"files": rows, "count": len(rows), "git_status_source_test": tree, "git_status_storm": storm}, indent=0, sort_keys=True) + "\n")
print(len(rows), "files hashed; dirty:", repr(tree), repr(storm))
