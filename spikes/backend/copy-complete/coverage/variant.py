#!/usr/bin/env python3
"""Writes a copy of samples/AllFeaturesV2 that leaves some samples out, for a coverage comparison.

usage: variant.py OUT_DIR SAMPLE...     (run from the repository root; OUT_DIR is created)
"""
import os
import sys

out, dropped = sys.argv[1], set(sys.argv[2:])
source = os.path.join("samples", "AllFeaturesV2")
os.makedirs(out, exist_ok=True)
samples = os.path.relpath("samples", out)

with open(os.path.join(source, "mist.toml")) as manifest, open(os.path.join(out, "mist.toml"), "w") as written:
    for line in manifest:
        name = line.split("=")[0].strip()
        if name not in dropped:
            written.write(line.replace('path = "../', f'path = "{samples}/'))

for name in os.listdir(source):
    if name.endswith(".mist"):
        with open(os.path.join(source, name)) as program, open(os.path.join(out, name), "w") as written:
            written.writelines(line for line in program if line.strip().split(".")[0] not in dropped)
