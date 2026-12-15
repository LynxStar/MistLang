#!/usr/bin/env python3
"""Validate and recompute the inventory from tracked Git blobs, without worker raw inputs."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

BASE = '9c9f8dee34ee02a30b250b3aecb74d0223ce3651'
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('checkpoint')
parser.add_argument('bundle')
args = parser.parse_args()
checkpoint = subprocess.check_output(['git', 'rev-parse', args.checkpoint], text=True).strip()
paths = subprocess.check_output(['git', 'ls-tree', '-r', '--name-only', checkpoint, 'tools/test-ledger'], text=True).splitlines()
paths = [p for p in paths if p.startswith(args.bundle + '/') or Path(p).name.startswith(('inventory_', 'profile_')) or '/inventory-probe/' in p or p == 'tools/test-ledger/failures.py']
records = []
with tempfile.TemporaryDirectory(prefix='mist2467-readback-') as temporary:
    scratch = Path(temporary)
    for path in paths:
        subprocess.run(['git', 'ls-files', '--error-unmatch', path], check=True, stdout=subprocess.DEVNULL)
        data = subprocess.check_output(['git', 'show', checkpoint + ':' + path])
        output = scratch / path
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_bytes(data)
        if path.endswith('.gz'):
            gzip.decompress(data)
        records.append({'path': path, 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest()})
        if Path(path).name.startswith('profile_'):
            assert data == subprocess.check_output(['git', 'show', BASE + ':' + path])
    bundle = scratch / args.bundle
    original = (bundle / 'inventory.json.gz').read_bytes()
    families = (bundle / 'FAMILIES.md').read_bytes()
    subprocess.run([sys.executable, str(scratch / 'tools/test-ledger/inventory_recompute.py'), str(bundle)], check=True, stdout=subprocess.DEVNULL)
    assert original == (bundle / 'inventory.json.gz').read_bytes()
    assert families == (bundle / 'FAMILIES.md').read_bytes()
    source = json.loads(gzip.decompress((bundle / 'source-index.json.gz').read_bytes()))
    for row in source:
        if row['path'].startswith('Source/Storm.SourceGenerator/'):
            data = subprocess.check_output(['git', '-C', 'Source/Storm.SourceGenerator', 'show', 'b71f605438263e820b6271123f1eb703af458563:' + row['path'].removeprefix('Source/Storm.SourceGenerator/')])
        else:
            data = subprocess.check_output(['git', 'show', checkpoint + ':' + row['path']])
        assert hashlib.sha256(data).hexdigest() == row['sha256'], row['path']
    validations = {}
    for name in ('roslyn-probe.json.gz', 'survey-probe.json.gz', 'graph-control.json.gz', 'main-delta.json.gz'):
        probe = json.loads(gzip.decompress((bundle / name).read_bytes()))
        totals = {}
        for process in probe['counts']:
            for row in process['rows']:
                key = row['site'].rsplit(':', 1)[1]
                totals[key] = totals.get(key, 0) + row['count']
        assert totals == probe['totals']
        for attempt in probe['attempts']:
            for assembly, validation in zip(attempt['assemblies'], attempt['validation']):
                assert len(assembly['results']) == int(assembly['counters']['total'])
                assert all(validation[k] for k in ('counter_matches', 'all_definitions_resolve', 'exact_result_attributes', 'exact_definition_nodes', 'outcomes_match'))
        validations[name] = {'totals': totals, 'cases': sum(len(a['results']) for p in probe['attempts'] for a in p['assemblies'])}
    nested = (bundle / 'nested-transcript.json').read_bytes()
    (scratch / 'TestResults').mkdir()
    subprocess.run([sys.executable, str(scratch / 'tools/test-ledger/inventory_probes.py'), 'nested', str(bundle)], check=True, stdout=subprocess.DEVNULL, cwd=scratch)
    assert nested == (bundle / 'nested-transcript.json').read_bytes()
print(json.dumps({'checkpoint': checkpoint, 'unchanged_accepted_scripts': True, 'source_hashes_checked': len(source),
                  'exact_inventory_recomputation': True, 'probes': validations, 'files': records}, indent=2))
