#!/usr/bin/env python3
"""Inventory the new task evidence before commit; use profile_size.py for cumulative Git history."""
import argparse
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('bundle', type=Path)
args = parser.parse_args()
bundle = args.bundle
output = bundle / 'BYTE-INVENTORY.md'
paths = sorted(set([p for p in bundle.rglob('*') if p.is_file() and p != output] +
                   list(Path('tools/test-ledger').glob('inventory_*.py')) +
                   [p for p in Path('tools/test-ledger/inventory-probe').glob('*') if p.is_file()]))
base_bytes = sum(p.stat().st_size for p in paths)
self_bytes = 0
while True:
    lines = ['# New evidence byte inventory', '',
             'MIST-2467 cumulative cap: 8,388,608 bytes. Accepted MIST-2459 inputs are referenced by Git commit/path, not copied or charged. This table counts every new evidence/script file, including this table. Cumulative unique Git blobs across rework are independently checked with profile_size.py from current base e96cffad89ff93547eb76c90e9b298da4ede3c16. No evidence commit precedes this bundle in this task.', '',
             '| File | Bytes |', '|---|---:|']
    lines.extend(f'| {p} | {p.stat().st_size} |' for p in paths)
    lines += [f'| {output} | {self_bytes} |', '', f'Current new file bytes: **{base_bytes + self_bytes:,}**.',
              'All raw TRX, stdout, build logs and unabridged environment/process observations remain ignored scratch; they are excluded from Git. No uploads or storage exception are used.']
    text = '\n'.join(lines) + '\n'
    size = len(text.encode())
    if size == self_bytes:
        break
    self_bytes = size
output.write_text(text)
assert base_bytes + self_bytes <= 8388608
print(f'{len(paths) + 1} files, {base_bytes + self_bytes} bytes of new evidence; cap 8388608')
