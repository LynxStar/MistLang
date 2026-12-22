#!/usr/bin/env python3
"""Restore every file the MIST-3043 owner probe backed up. usage: owner_restore.py <scratch-dir>"""
import json
import pathlib
import shutil
import sys

repo = pathlib.Path(__file__).resolve().parents[4]
scratch = (repo / sys.argv[1]).resolve()
changed = json.loads((scratch / "changed.json").read_text())
for relative in changed:
    shutil.copyfile(scratch / "backup" / relative, repo / relative)
print(f"restored {len(changed)} files")
