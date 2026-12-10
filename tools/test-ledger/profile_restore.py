#!/usr/bin/env python3
"""Restore only files backed up by the MIST-2459 reversible probe."""
import json
from pathlib import Path
import shutil

repo = Path(__file__).resolve().parents[2]
scratch = repo / "TestResults/profile/instrumentation"
for relative in json.loads((scratch / "changed.json").read_text()):
    shutil.copyfile(scratch / "backup" / relative, repo / relative)
if (scratch / "run.sh").exists():
    shutil.copyfile(scratch / "run.sh", repo / "tools/test-ledger/run.sh")
print("Restored all backed-up source/project files and ledger timer.")
