#!/usr/bin/env python3
"""Lossless probe extraction, complete checks and Git-readback recomputation, schema 1."""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import statistics
import subprocess
import sys
import tempfile
sys.dont_write_bytecode = True

def encode(value):
    return gzip.compress(json.dumps(value, sort_keys=True, separators=(',', ':')).encode(), mtime=0)

def load(path):
    return json.loads(gzip.decompress(path.read_bytes()))

def diagnostic_multiset(rows):
    return Counter(json.dumps(row, sort_keys=True) for row in rows)

def analyze(bundle, include_history=True):
    inputs = load(bundle / 'inputs.json.gz')
    outputs = [load(bundle / ('probe' + version + '.json.gz')) for version in ('4', '5')]
    expected_keys = set(inputs['keys'])
    seen = set()
    counts = Counter()
    deltas = []
    parse_deltas = []
    adversaries = {}
    for output in outputs:
        assert output['schema'] == 1 and output['architecture'] == 'Arm64'
        assert output['emptyHarnessBytes'] == [0] * 10
        for row in output['keySnapshots']:
            key, snapshot = row['key'], row['snapshot']
            original = inputs['keys'][key]
            assert row['shared'] and row['unchanged']
            assert snapshot['sourceHash'] == original['sha256']
            for field in ('FilePath', 'encoding', 'checksumAlgorithm', 'languageVersion', 'specifiedLanguageVersion',
                          'documentationMode', 'kind', 'symbols', 'features'):
                assert snapshot[field] == original[field], (key, field)
            seen.add(key)
        for row in output['replays']:
            source = next(i for i in inputs['inputs'] if i['id'] == row['id'])
            assert row['orderedTreesEqual'] and row['originalUnchanged']
            assert row['sharedReferencesIdentical'] and row['distinctCompilation'] and row['changedIsNew']
            assert row['lazy'] == row['eager']
            assert row['lazyEmit']['Success'] and row['eagerEmit']['Success']
            assert diagnostic_multiset(row['lazyEmit']['diagnostics']) == diagnostic_multiset(row['eagerEmit']['diagnostics'])
            assert diagnostic_multiset(row['lazyDiagnostics']) == diagnostic_multiset(row['eagerDiagnostics'])
            assert diagnostic_multiset(row['lazyDiagnostics']) == diagnostic_multiset(row['sharedDiagnostics'])
            counts['diagnosticOrderDifferences'] += not row['diagnosticsEqual']
            for snapshot, tree in zip(row['eager'], source['trees'], strict=True):
                assert snapshot['sourceHash'] == tree['sha256']
            counts['replaySets'] += 1
            counts['replayTrees'] += len(row['eager'])
        for row in output['allocations']:
            assert row['thread'] == row['threadAfter'] == output['ownerThread']
            assert row['trees'] == 5 and row['bytes'] > 0
        pairs = {}
        for row in output['allocations']:
            pairs.setdefault((row['id'], row['pair']), {})[row['arm']] = row
        for (ident, pair), arms in pairs.items():
            assert set(arms) == {'lazy', 'eager'}
            delta = arms['lazy']['bytes'] - arms['eager']['bytes']
            assert delta > 0
            deltas.append({'id': ident, 'pair': pair, 'lazy': arms['lazy']['bytes'],
                           'eager': arms['eager']['bytes'], 'difference': delta})
        parse_pairs = {}
        for row in output['parseOnlyAllocations']:
            assert row['thread'] == output['ownerThread']
            assert len(row['order']) == (11 if row['arm'] == 'lazy' else 5)
            if not row['executeParser']:
                assert row['bytes'] == 0
            else:
                parse_pairs.setdefault((row['id'], row['pair']), {})[row['arm']] = row['bytes']
        for (ident, pair), arms in parse_pairs.items():
            assert arms['lazy'] > arms['eager'] > 0
            parse_deltas.append({'id': ident, 'pair': pair, 'lazy': arms['lazy'], 'eager': arms['eager'],
                                 'difference': arms['lazy'] - arms['eager']})
        modes = {}
        for row in output['adversaries']:
            modes.setdefault(row['mode'], {})[row['arm']] = row
        assert len(modes) == 8
        for name, arms in modes.items():
            assert arms['lazy']['trace'] != arms['eager']['trace']
            if name in ('single-use', 'throw-second', 'cancel-second'):
                assert arms['lazy']['failure'] and arms['eager']['failure'] is None
            elif name == 'stateful':
                assert arms['lazy']['result']['trees'] != arms['eager']['result']['trees']
            elif name in ('throw-first', 'null-first', 'cancel-parse'):
                assert arms['lazy']['failure']['type'] == arms['eager']['failure']['type']
                assert arms['lazy']['failure']['phase'] == arms['eager']['failure']['phase']
                assert 'create-enter' in arms['lazy']['trace'] and 'create-enter' not in arms['eager']['trace']
            elif name == 'stable':
                assert arms['lazy']['result'] == arms['eager']['result']
                assert arms['lazy']['enumeration'] > arms['eager']['enumeration'] == 1
        adversaries[output['roslyn']] = {name: {arm: {'enumerations': r['enumeration'], 'failure': r['failure']}
            for arm,r in arms.items()} for name,arms in modes.items()}
        variants = output['keyVariants']
        assert len({json.dumps(v['snapshot'], sort_keys=True) for v in variants}) == 9
        assert next(v for v in variants if v['name'] == 'malformed')['diagnostics']
        assert any(d['Id'] == 'CS0246' for d in variants[0]['compilationDiagnostics'])
        assert not any(d['Id'] == 'CS0246' for d in next(v for v in variants if v['name'] == 'symbols')['compilationDiagnostics'])
        assert all(r['first'] == 1 and r['second'] == 2 and r['sameTree'] for r in output['freshRuntime'])
    assert seen == expected_keys, (len(seen), len(expected_keys))
    assert counts['replaySets'] == len(inputs['inputs']) == 16
    assert len(deltas) == 36
    assert len(parse_deltas) == 36
    attempts = json.loads((bundle / 'attempts.json').read_text())
    assert len([a for a in attempts if a['status'] == 'finished' and a['exit'] == 0]) == (6 if include_history else 2)
    assert not any(a.get('during') for a in attempts if a['status'] == 'finished')
    assert len([a for a in attempts if a['status'] == 'contaminated' and a['exclusionReason']]) == (1 if include_history else 0)
    initial = []
    for version in ('4-initial', '5-initial', '4-diagnostic', '5-diagnostic', '4-overlap') if include_history else ():
        capture = load(bundle / ('probe' + version + '.json.gz'))
        assert len(capture['adversaries']) == 16
        assert all(row['orderedTreesEqual'] and row['originalUnchanged'] for row in capture['replays'])
        initial.append({'capture': version, 'roslyn': capture['roslyn'], 'replaySets': len(capture['replays']),
            'diagnosticOrderDifferences': sum(not r['diagnosticsEqual'] for r in capture['replays']),
            'allocationRows': len(capture['allocations']), 'adversaryRows': len(capture['adversaries']),
            'limitation': ('Initial projection lacks treeHash; all fields retained.' if version.endswith('initial')
                else 'Allocation excluded: concurrent SDK identity command.' if version.endswith('overlap')
                else 'Complete diagnostic identity, no parse-only allocation isolation yet.')})
    constants = []
    for key, row in inputs['keyMap'].items():
        if row['constantCandidate']:
            retained = [(c['pid'], key) for f in inputs['files'].values() for c in f['compilations'] for k in c['keys'] if k == key]
            constants.append({'key': key, 'roles': row['roles'], 'parses': len(row['observations']),
                'retained': len(retained), 'withinCallUnretained': len(row['observations']) - len(retained),
                'processLocalFirsts': len(set(retained)), 'crossCompilationRepeats': len(retained) - len(set(retained))})
    return {'schema': 1, 'partition': inputs['partition'], 'keysChecked': len(seen), 'counts': counts,
            'allocationPairs': deltas, 'differenceRange': [min(d['difference'] for d in deltas), max(d['difference'] for d in deltas)],
            'parseOnlyPairs': parse_deltas, 'parseOnlyDifferenceRange': [min(d['difference'] for d in parse_deltas), max(d['difference'] for d in parse_deltas)],
            'medianDifference': statistics.median(d['difference'] for d in deltas),
            'adversaries': adversaries, 'initial': initial, 'constantKeys': constants, 'allChecksPassed': True}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['extract', 'analyze', 'probe-check', 'readback'])
    parser.add_argument('bundle', type=Path)
    parser.add_argument('--scratch', type=Path)
    parser.add_argument('--checkpoint', default='HEAD')
    parser.add_argument('--versions', nargs='+', default=['4', '5', '4-initial', '5-initial', '4-diagnostic', '5-diagnostic', '4-overlap'])
    args = parser.parse_args()
    if args.mode == 'extract':
        provenance = []
        for version in args.versions:
            raw = args.scratch / ('probe' + version + '.json')
            data = raw.read_bytes()
            parsed = json.loads(data)
            target = args.bundle / ('probe' + version + '.json.gz')
            target.write_bytes(encode(parsed))
            assert load(target) == parsed
            provenance.append({'rawPath': str(raw), 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest(),
                'extraction': target.name, 'schema': 1, 'omittedFields': [], 'losslessComparison': True,
                'replayRows': len(parsed['replays']), 'allocationRows': len(parsed['allocations']),
                'parseOnlyRows': len(parsed.get('parseOnlyAllocations', [])),
                'adversaryRows': len(parsed['adversaries']), 'keyRows': len(parsed['keySnapshots'])})
        (args.bundle / 'extraction-validation.json').write_text(json.dumps(provenance, indent=2) + '\n')
    elif args.mode in ('analyze', 'probe-check'):
        result = analyze(args.bundle, include_history=args.mode == 'analyze')
        (args.bundle / 'derived.json.gz').write_bytes(encode(result))
        print(json.dumps({k:v for k,v in result.items() if k not in ('adversaries', 'allocationPairs')}, indent=2))
    else:
        with tempfile.TemporaryDirectory() as temporary:
            target = Path(temporary)
            names = subprocess.check_output(['git','ls-tree','-r','--name-only',args.checkpoint,'--',str(args.bundle)],text=True).splitlines()
            for name in names:
                subprocess.run(['git','ls-files','--error-unmatch',name],check=True,stdout=subprocess.DEVNULL)
                (target / Path(name).name).write_bytes(subprocess.check_output(['git','show',args.checkpoint + ':' + name]))
            assert encode(analyze(target)) == (target / 'derived.json.gz').read_bytes()
            for row in json.loads((target / 'manifest.json').read_text())['scripts']:
                data = subprocess.check_output(['git','show',args.checkpoint + ':' + row['path']])
                assert hashlib.sha256(data).hexdigest() == row['sha256']
                assert Path(row['path']).read_bytes() == data
            for row in json.loads((target / 'manifest.json').read_text())['retainedFiles']:
                data = subprocess.check_output(['git','show',args.checkpoint + ':' + row['path']])
                assert len(data) == row['bytes'] and hashlib.sha256(data).hexdigest() == row['sha256']
            inputs = load(target / 'inputs.json.gz')
            for path, detail in inputs['files'].items():
                if path.startswith('Source/Storm.SourceGenerator/'):
                    data = subprocess.check_output(['git','-C','Source/Storm.SourceGenerator','show',inputs['storm'] + ':' + path.removeprefix('Source/Storm.SourceGenerator/')])
                else:
                    data = subprocess.check_output(['git','show',args.checkpoint + ':' + path])
                assert hashlib.sha256(data).hexdigest() == detail['sha256']
            import importlib.util
            spec = importlib.util.spec_from_file_location('lifetime_prepare', Path(__file__).with_name('prepare.py'))
            module = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(module)
            recomputed = module.derive()
            recomputed['source'] = inputs['source']
            assert encode(recomputed) == (target / 'inputs.json.gz').read_bytes()
            print('Git-only recomputation, script hashes and all 17 source hashes passed.')

if __name__ == '__main__':
    main()
