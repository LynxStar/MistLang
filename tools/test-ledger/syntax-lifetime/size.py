#!/usr/bin/env python3
"""Account every unique task evidence blob across reachable checkpoints and working files."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess

BASE = '145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2'
BUNDLE = 'tools/test-ledger/results/145ebc6f-577847ce'
PATHS = [BUNDLE, 'tools/test-ledger/syntax-lifetime']
LIMIT = 8388608

def blob(data):
    return hashlib.sha1(b'blob ' + str(len(data)).encode() + b'\0' + data).hexdigest()

def inventory():
    paths = subprocess.check_output(['git', 'ls-files', '--cached', '--others', '--exclude-standard', '--', *PATHS], text=True).splitlines()
    rows = [{'path': p, 'bytes': Path(p).stat().st_size, 'blob': blob(Path(p).read_bytes())} for p in sorted(set(paths))]
    unique = {r['blob']: r['bytes'] for r in rows}
    commits = subprocess.check_output(['git', 'rev-list', BASE + '..HEAD', '--', *PATHS], text=True).splitlines()
    for commit in commits:
        for line in subprocess.check_output(['git', 'ls-tree', '-rl', commit, '--', *PATHS], text=True).splitlines():
            metadata, path = line.split('\t', 1)
            _, kind, ident, size = metadata.split()
            if kind == 'blob':
                unique[ident] = int(size)
    total = sum(unique.values())
    assert total <= LIMIT
    return {'schema': 1, 'task': 'MIST-2508', 'base': BASE, 'files': rows,
            'currentFileBytes': sum(r['bytes'] for r in rows), 'cumulativeUniqueBlobBytes': total,
            'uniqueBlobs': len(unique), 'limit': LIMIT, 'acceptedBundlesCopied': False}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write-inventory', action='store_true')
    args = parser.parse_args()
    if args.write_inventory:
        target = Path(BUNDLE) / 'BYTE-INVENTORY.md'
        target.touch()
        for _ in range(10):
            data = inventory()
            text = '# Evidence byte inventory\n\nMIST-2508; all introduced reproducibility files, including this inventory. '
            text += 'Accepted bundles are referenced by reachable Git commit/path. Newly derived replay source inputs are charged here. '
            text += 'Raw scratch, bin and obj files remain ignored. No uploads or storage exception.\n\n'
            text += '| File | Bytes |\n| --- | ---: |\n'
            text += ''.join('| ' + r['path'] + ' | ' + str(r['bytes']) + ' |\n' for r in data['files'])
            text += '\nCurrent file bytes: **' + str(data['currentFileBytes']) + '**. '
            text += 'Cumulative unique evidence blob bytes at inventory generation: **' + str(data['cumulativeUniqueBlobBytes']) + '** / 8,388,608.\n\n'
            text += 'Run `python3 tools/test-ledger/syntax-lifetime/size.py` at each checkpoint to include any later historical blob versions. '
            text += 'The implement checkpoint is the first task commit; no earlier task checkpoint blobs exist at generation.\n'
            if target.read_text() == text:
                break
            target.write_text(text)
        else:
            raise AssertionError('Inventory size did not stabilize')
    print(json.dumps(inventory(), indent=2))

if __name__ == '__main__':
    main()
