#!/usr/bin/env python3
"""Collect complete identity observations before restoring a reversible reference probe."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
sys.dont_write_bytecode = True
from inventory_probes import normalize


def raw(path):
    data = path.read_bytes()
    return {'path': str(path), 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest()}


def save(path, value):
    path.write_bytes(gzip.compress(json.dumps(value, sort_keys=True, separators=(',', ':')).encode(), mtime=0))
    assert json.loads(gzip.decompress(path.read_bytes())) == value


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path)
    parser.add_argument('scratch', type=Path)
    parser.add_argument('ledger', type=Path)
    parser.add_argument('capture', type=Path)
    args = parser.parse_args()
    args.bundle.mkdir(parents=True, exist_ok=True)
    processes = []
    for path in sorted((args.scratch / 'observations').glob('*.json')):
        data = json.loads(path.read_text())
        sequences = [o['sequence'] for o in data['observations']]
        assert len(sequences) == len(set(sequences))
        for row in data['observations']:
            assert row['detail'] is not None
            detail = row['detail']
            trees = detail.get('trees', [])
            if row['site'].endswith('ParseText'):
                trees = [detail]
            for tree in trees:
                assert hashlib.sha256(tree['source'].encode()).hexdigest() == tree['sha256']
        processes.append({'raw': raw(path), 'data': data})
    save(args.bundle / 'identities.json.gz', {'schema': 1, 'processes': processes,
        'capture': json.loads(args.capture.read_text())})
    changed = json.loads((args.scratch / 'changed.json').read_text())
    paths = {r['path'] for r in changed}
    index = json.loads((args.scratch / 'source-index.json').read_text())
    audit = {'schema': 1, 'changed': changed, 'files': [f for f in index if f['path'] in paths],
             'sourceIndexRaw': raw(args.scratch / 'source-index.json'), 'restorationInputs': []}
    for row in changed:
        original = args.scratch / 'backup' / row['path']
        audit['restorationInputs'].append({'path': row['path'], 'originalSha256': raw(original)['sha256'],
            'instrumentedSha256': raw(Path(row['path']))['sha256']})
    audit['patches'] = {'main': subprocess.check_output(['git', 'diff', '--', 'Test'], text=True),
        'storm': subprocess.check_output(['git', '-C', 'Source/Storm.SourceGenerator', 'diff'], text=True)}
    save(args.bundle / 'source-audit.json.gz', audit)
    normalize(args.scratch, args.bundle, [args.ledger], 'identity-cases.json.gz')


if __name__ == '__main__':
    main()
