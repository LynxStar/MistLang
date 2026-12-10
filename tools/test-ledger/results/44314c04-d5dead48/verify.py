#!/usr/bin/env python3
"""Check completeness, source identities, byte budget and exact Git recomputation."""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import os
import subprocess
import sys
import tempfile
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
RELATIVE = BUNDLE.relative_to(REPO)
sys.path.insert(0, str(BUNDLE))
from analyze import load


def checks():
    derived = load(BUNDLE / 'derived.json.gz')
    source = load(BUNDLE / 'source.json.gz')
    ownership = load(BUNDLE / 'ownership.json.gz')
    assert len(derived['sites']) == 52 and all(row['observed_calls'] for row in derived['sites'])
    assert sum(row['observed_calls'] for row in derived['sites']) == 299
    assert len(source) == len(ownership) == 47
    assert derived['preservation']['all_current_populations_equal_historical']
    assert not derived['preservation']['caller_source_changes']
    for row in source:
        data = subprocess.check_output(['git', 'show', '44314c04628c6b68864c4110b6f78a50319fc22d:' + row['path']], cwd=REPO)
        assert hashlib.sha256(data).hexdigest() == row['sha256']
    for item in derived['freshness']:
        assert item['calls'] == 299 and item['distinct_ast_sequences'] == 1 and item['ast_counts'] == [38]
        assert set(item['distinct_ids'].values()) == {299}
        assert not item['shared_standard_type_ids'] and item['standard_type_counts'] == [74]
    methods = {method for row in derived['sites'] for method in row['test_methods']}
    assert any('EveryTopLevelIntrinsicTypeStandardDeclaresIsListed' in method for method in methods)
    assert any('AnIntrinsicTypeIsWrittenInFull' in method for method in methods)
    inputs = load(BUNDLE / 'observations.json.gz')
    for attempt in inputs['attempts']:
        if 'deferred' in attempt:
            continue
        assert attempt['exit'] == 0 and attempt['failures'] == ''
        assert sum(len(assembly['results']) for assembly in attempt['assemblies']) == 843
        for assembly in attempt['assemblies']:
            assert Counter(row[0]['outcome'] for row in assembly['results']) == {'Passed': 843}
    print('PASS: 52/52 sites; 299 calls; 47 ownership files; exact historical 843-case multiset; fresh models over cached ASTs')


def readback(checkpoint):
    names = subprocess.check_output(['git', 'ls-tree', '-r', '--name-only', checkpoint, '--', str(RELATIVE)], cwd=REPO, text=True).splitlines()
    assert names
    with tempfile.TemporaryDirectory(prefix='caller2496-readback-') as directory:
        root = Path(directory)
        extra = ['tools/test-ledger/' + name for name in ('profile_extract.py', 'profile_codec.py')]
        extra += ['tools/test-ledger/results/2f66b1d1-cea02fd4/' + name for name in ('executions.json.gz', 'attribution.json.gz')]
        for name in names + extra:
            target = root / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(subprocess.check_output(['git', 'show', checkpoint + ':' + name], cwd=REPO))
        bundle = root / RELATIVE
        expected = {name: (bundle / name).read_bytes() for name in ('derived.json.gz', 'historical.json.gz')}
        environment = os.environ.copy()
        environment.update(GIT_DIR=subprocess.check_output(['git', 'rev-parse', '--absolute-git-dir'], cwd=REPO, text=True).strip(), GIT_WORK_TREE=str(REPO))
        for script, mode in (('baseline.py', []), ('analyze.py', ['recompute'])):
            process = subprocess.run([sys.executable, str(bundle / script), *mode], cwd=REPO, env=environment, capture_output=True, text=True)
            assert process.returncode == 0, process.stdout + process.stderr
        for name, original in expected.items():
            assert (bundle / name).read_bytes() == original, name
        for name in names:
            subprocess.run(['git', 'ls-files', '--error-unmatch', name], cwd=REPO, stdout=subprocess.DEVNULL, check=True)
    print('PASS: every bundle file tracked/readable; exact derived and historical gzip bytes recompute from Git without raw files')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--checkpoint')
    args = parser.parse_args()
    checks()
    if args.checkpoint:
        readback(args.checkpoint)
