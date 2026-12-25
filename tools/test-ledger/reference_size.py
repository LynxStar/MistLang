#!/usr/bin/env python3
"""Account for every new MIST-2497 evidence file before committing."""
from pathlib import Path

bundle = Path('tools/test-ledger/results/44314c04-5601f3bf')
output = bundle / 'BYTE-INVENTORY.md'
files = sorted([p for p in bundle.iterdir() if p.is_file() and p != output] +
    list(Path('tools/test-ledger').glob('reference_*.py')) +
    [p for root in ('reference-probe', 'reference-controls') for p in Path('tools/test-ledger', root).iterdir() if p.is_file()])
base_bytes = sum(p.stat().st_size for p in files)
self_bytes = 0
while True:
    content = '\n'.join([
        '# New evidence byte inventory', '',
        'MIST-2497 cap: 8,388,608 cumulative unique new evidence Git blob bytes across all checkpoints/rework. Accepted MIST-2459/MIST-2467 inputs and scripts are referenced by exact commit/path and are not copied. This table includes every new tool, normalized input, report and itself; no raw TRX/log or upload is included. Before the first commit there are no earlier MIST-2497 evidence blobs. After committing, profile_size.py measures actual cumulative unique blobs from base 44314c04628c6b68864c4110b6f78a50319fc22d; any additional versions remain charged.', '',
        '| File | Bytes |', '|---|---:|',
        *[f'| {p} | {p.stat().st_size} |' for p in files],
        f'| {output} | {self_bytes} |', '',
        f'Current new file bytes: **{base_bytes + self_bytes:,}**.',
        'Exact cumulative Git result and checkpoint are recorded in the Session completion evidence. No storage blocker or inherited exception applies.',
    ]) + '\n'
    if len(content.encode()) == self_bytes:
        break
    self_bytes = len(content.encode())
output.write_text(content)
assert base_bytes + self_bytes <= 8388608
print(f'{len(files) + 1} new files, {base_bytes + self_bytes} current bytes; cap 8388608')
