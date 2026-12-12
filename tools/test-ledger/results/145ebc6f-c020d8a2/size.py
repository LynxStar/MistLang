#!/usr/bin/env python3
"""Inventory every task evidence file and cumulative unique committed blob."""
import argparse
import hashlib
from pathlib import Path
import subprocess

BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
SOURCE = '145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2'
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--write', action='store_true')
parser.add_argument('--checkpoint', default='HEAD')
args = parser.parse_args()
files = sorted(p for p in BUNDLE.rglob('*') if p.is_file() and not {'bin', 'obj', '__pycache__'} & set(p.relative_to(BUNDLE).parts))
report = BUNDLE / 'BYTE-INVENTORY.md'
if args.write and report not in files:
    files = sorted(files + [report])
blobs = {}
objects = subprocess.check_output(['git', 'rev-list', '--objects', args.checkpoint, '^' + SOURCE], cwd=REPO, text=True)
for line in objects.splitlines():
    parts = line.split(' ', 1)
    if len(parts) != 2:
        continue
    kind = subprocess.check_output(['git', 'cat-file', '-t', parts[0]], cwd=REPO, text=True).strip()
    if kind == 'blob':
        data = subprocess.check_output(['git', 'cat-file', 'blob', parts[0]], cwd=REPO)
        blobs[hashlib.sha256(data).hexdigest()] = len(data)
for _ in range(10):
    sizes = [(str(p.relative_to(BUNDLE)), p.stat().st_size if p.exists() else 0) for p in files]
    current = sum(n for _, n in sizes)
    combined = dict(blobs)
    for path in files:
        if path.exists():
            data = path.read_bytes()
            combined[hashlib.sha256(data).hexdigest()] = len(data)
    cumulative = sum(combined.values())
    assert cumulative <= 8388608
    text = '# MIST-2509 evidence bytes\n\nAll paths are relative to this bundle. Raw JSON/build/format logs and bin/obj files are ignored scratch and excluded. Existing accepted captures are referenced without copying.\n\n| File | Bytes |\n| --- | ---: |\n'
    text += ''.join(f'| {name} | {size:,} |\n' for name, size in sizes)
    text += f'\nCurrent bundle: **{current:,} bytes**. Cumulative unique evidence blobs, including local files and prior task checkpoints: **{cumulative:,} / 8,388,608 bytes**.\n'
    text += '\nBefore the first task commit, current and cumulative bytes coincide. After commit, run size.py again: Git blobs are deduplicated by content. This inventory includes its own byte length; revising it introduces a distinct historical blob and must be counted at later checkpoints.\n'
    if not args.write:
        print(text)
        break
    old = report.read_text() if report.exists() else ''
    if text == old:
        break
    report.write_text(text)
else:
    raise SystemExit('Byte inventory did not converge')
