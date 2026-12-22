#!/usr/bin/env python3
"""Write BYTE-INVENTORY.md for this bundle: per-file bytes and SHA-256, and the task total.

  byte_inventory.py

Every file here is new in this task, so the total is also the cumulative new unique blob bytes;
tools/test-ledger/profile_size.py <base> <commit> confirms it from Git after the commit.
"""
import hashlib
from pathlib import Path

BUDGET = 8388608
here = Path(__file__).resolve().parent
target = here / "BYTE-INVENTORY.md"
files = sorted(p for p in here.iterdir() if p.is_file() and p != target and p.name != ".DS_Store")
rows = [(p.name, p.stat().st_size, hashlib.sha256(p.read_bytes()).hexdigest()) for p in files]
others = sum(size for _, size, _ in rows)
own = 0
for _ in range(5):
    total = others + own
    text = ("# Evidence blob inventory\n\n"
            f"Budget for MIST-3042 across all bundles and rework: **{BUDGET:,} bytes**.\n"
            f"New unique evidence blob bytes in this bundle, including this file: **{total:,}**"
            f" ({total / BUDGET * 100:.2f} % of the budget; {BUDGET - total:,} bytes remain).\n"
            "This is the task's first checkpoint, so it is also the cumulative total. No raw TRX, log, attempt record or build output is committed.\n\n"
            "| File | Bytes | SHA-256 |\n|---|---:|---|\n"
            + "".join(f"| `{name}` | {size:,} | `{digest}` |\n" for name, size, digest in rows)
            + f"| `BYTE-INVENTORY.md` | {own:,} | self: hash excluded to avoid recursion |\n")
    if len(text.encode()) == own:
        break
    own = len(text.encode())
target.write_text(text)
print(total, total <= BUDGET)
