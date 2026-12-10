#!/usr/bin/env python3
"""Inventory cumulative unique evidence blobs introduced since an assigned source commit."""
import argparse
import json
import subprocess

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("base")
parser.add_argument("checkpoint", nargs="?", default="HEAD")
parser.add_argument("--budget-bytes", type=int, default=8388608)
args = parser.parse_args()
objects = subprocess.check_output(["git", "rev-list", "--objects", args.checkpoint, "^" + args.base], text=True)
paths = {}
for line in objects.splitlines():
    parts = line.split(" ", 1)
    if len(parts) == 2:
        paths[parts[0]] = parts[1]
data = subprocess.check_output(["git", "cat-file", "--batch-check=%(objectname) %(objecttype) %(objectsize)"], input="\n".join(paths) + "\n", text=True)
blobs = []
for line in data.splitlines():
    oid, kind, size = line.split()
    if kind == "blob":
        blobs.append({"oid": oid, "path": paths[oid], "bytes": int(size)})
total = sum(row["bytes"] for row in blobs)
report = {"base": args.base, "checkpoint": subprocess.check_output(["git", "rev-parse", args.checkpoint], text=True).strip(),
          "budget_bytes": args.budget_bytes, "cumulative_unique_blob_bytes": total, "within_budget": total <= args.budget_bytes,
          "blobs": sorted(blobs, key=lambda row: (row["path"], row["oid"]))}
print(json.dumps(report, indent=2))
raise SystemExit(0 if report["within_budget"] else 1)
