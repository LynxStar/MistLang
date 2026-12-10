#!/usr/bin/env python3
"""Recompute evidence from Git blobs in an empty scratch directory, without raw ledger files."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("checkpoint")
parser.add_argument("bundle")
args = parser.parse_args()
paths = subprocess.check_output(["git", "ls-tree", "-r", "--name-only", args.checkpoint, "tools/test-ledger"], text=True).splitlines()
paths = [p for p in paths if p.startswith(args.bundle + "/") or Path(p).name.startswith("profile_")]
inventory = []
with tempfile.TemporaryDirectory(prefix="mist2459-git-readback-") as temporary:
    root = Path(temporary)
    for path in paths:
        subprocess.run(["git", "ls-files", "--error-unmatch", path], check=True, stdout=subprocess.DEVNULL)
        data = subprocess.check_output(["git", "show", args.checkpoint + ":" + path])
        target = root / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        inventory.append({"path": path, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()})
        if path.endswith(".gz"):
            gzip.decompress(data)
    bundle = root / args.bundle
    output = root / "analysis.json"
    subprocess.run([sys.executable, str(root / "tools/test-ledger/profile_analyze.py"),
                    str(bundle / "executions.json.gz"), str(output),
                    "--probes", str(bundle / "attribution.json.gz")], check=True)
    analysis = json.loads(output.read_text())
    print(json.dumps({"checkpoint": args.checkpoint, "files": inventory,
                      "analysis_sha256": hashlib.sha256(output.read_bytes()).hexdigest(),
                      "matching_populations": all(row["matches_first_population_and_outcomes"] for row in analysis["population_reconciliation"]),
                      "attempts": len(analysis["attempts"]),
                      "probe_processes": len(analysis["attribution"]["processes"])}, indent=2))
