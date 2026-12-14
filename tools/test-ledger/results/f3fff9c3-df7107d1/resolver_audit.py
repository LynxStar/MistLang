#!/usr/bin/env python3
"""Validate the bounded R1 recapture and expose historical descriptor gaps without backfilling identities."""
import argparse
from collections import Counter, defaultdict
import copy
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
sys.dont_write_bytecode = True
from analyze import BUNDLE, REPO, SOURCE, collect, load, population, save
from capture import digest
from codec import pack

PRIOR = 'c6f7955416f82710ebe1a445cb3979e7fc599fe8'
SESSION = '4bac96d2-1c6e-4bb4-95c4-6f130507e19e'
LABELS = ('owning-stream', 'samples-complete', 'repeated-complete')
EXPECTED = {
    ('owning-stream', 40349, 364),
    ('owning-stream', 40349, 440),
    ('samples-complete', 46832, 2),
}


def descriptors(value, location=()):
    if isinstance(value, dict):
        if {'path', 'bytes', 'sha256'} <= value.keys():
            yield dict(location=list(location), **{k: value[k] for k in ('path', 'bytes', 'sha256')})
        for key, child in value.items():
            yield from descriptors(child, (*location, key))
    elif isinstance(value, list):
        for index, child in enumerate(value):
            yield from descriptors(child, (*location, index))


def validate_file(item):
    assert isinstance(item['path'], str) and item['path']
    if item['bytes'] == -1:
        assert item['sha256'] is None
        return 'explicit-absence'
    assert isinstance(item['bytes'], int) and item['bytes'] >= 0
    assert isinstance(item['sha256'], str) and re.fullmatch('[0-9a-f]{64}', item['sha256'])
    return 'identity'


def validate_event(event):
    assert event['phase'] == 'resolver-inputs'
    data = event['input']
    assert data['context'] > 0 and data['resolver'] > 0 and data['context'] != data['resolver']
    files = data['resolvable']
    assert files
    states = [validate_file(item) for item in files]
    assert files[:len(data['assemblies'])] == data['assemblies'], 'Ordered explicit inputs must lead the resolver list'
    assert len({item['path'].lower() for item in files}) == len(files)
    return Counter(states)


def role(event):
    data = event['input']
    paths = [item['path'] if isinstance(item, dict) else item for item in data['resolvable']]
    if any('/mist-shadowing-' in path for path in paths):
        return 'closure-declared' if data['unregistered'] == ['App'] else 'closure-unregistered'
    if any(path.endswith('/CSharpReferences/Bridge/bin/Debug/net10.0/Lib.dll') for path in paths):
        return 'sample-bridge-closure'
    return None


def derive(bundle):
    historical = load(bundle / 'observations.json.gz')
    manifest = load(bundle / 'manifest.json.gz')
    supplemental = load(bundle / 'resolver-observations.json.gz')
    index = defaultdict(list)
    for name, value in [('observations.json.gz', historical), ('manifest.json.gz', manifest)]:
        for item in descriptors(value):
            validate_file(item)
            index[item['path']].append(dict(document=name, **item))
    history_rows = []
    gaps = []
    for attempt in historical['attempts']:
        if attempt['label'] not in LABELS:
            continue
        for process in attempt['events']:
            for event in process['rows']:
                if event['phase'] not in ('create-over', 'runtime-resolver'):
                    continue
                paths = event['input'].get('resolvable', event['input'].get('paths', []))
                row = dict(label=attempt['label'], pid=process['pid'], ordinal=event['ordinal'], phase=event['phase'], paths=[])
                for ordinal, path in enumerate(paths):
                    variants = index.get(path, [])
                    row['paths'].append(dict(ordinal=ordinal, path=path, descriptors=variants,
                        status='recorded-reference' if variants else 'historical-identity-not-captured'))
                    if not variants:
                        gaps.append(dict(label=attempt['label'], pid=process['pid'], ordinal=event['ordinal'],
                            pathOrdinal=ordinal, path=path, role=role(event), callers=event['callers']))
                history_rows.append(row)
    assert {(g['label'], g['pid'], g['ordinal']) for g in gaps} == EXPECTED and len(gaps) == 3
    events = []
    case_counts = Counter()
    case_populations = {True: Counter(), False: Counter()}
    for attempt in supplemental['attempts']:
        if attempt['mode'] != 'ledger' or attempt['status'] != 'finished':
            continue
        assert attempt['exit'] == 0 and all(p['exit'] == 0 and p['zero_warnings'] for p in attempt['preparations'])
        assert not attempt['before'] and not attempt['beforeProbe']
        assert not attempt['failures']
        cases = population(attempt)
        assert all(row[2] == 'Passed' for row in cases)
        case_counts[bool(attempt['instrument'])] += sum(row[-1] for row in cases)
        case_populations[bool(attempt['instrument'])].update({tuple(row[:3]): row[3] for row in cases})
        if not attempt['instrument']:
            assert not attempt['sourceState']
        for process in attempt['events']:
            for event in process['rows']:
                states = validate_event(event)
                events.append(dict(label=attempt['label'], pid=process['pid'], ordinal=event['ordinal'],
                    role=role(event), states=dict(states), input=event['input'], callers=event['callers']))
    assert case_counts[True] == case_counts[False] == 3
    names = [term.split('=', 1)[1] for term in (bundle / 'resolver-filter.txt').read_text().strip().split('|')]
    expected_cases = Counter((name, name, 'Passed') for name in names)
    assert case_populations[True] == case_populations[False] == expected_cases
    positives = [e for e in events if e['role']]
    assert Counter(e['role'] for e in positives) == Counter(g['role'] for g in gaps)
    replacements = []
    for gap in gaps:
        event = next(e for e in positives if e['role'] == gap['role'])
        files = event['input']['resolvable']
        closure = next(item for item in files if item['path'].endswith('/Lib.dll') and
            (('/mist-shadowing-' in item['path']) == (gap['role'] != 'sample-bridge-closure')))
        assert closure not in event['input']['assemblies']
        assert validate_file(closure) == 'identity'
        replacements.append(dict(historical=gap, recapture=dict(label=event['label'], pid=event['pid'],
            ordinal=event['ordinal'], pathOrdinal=files.index(closure), file=closure,
            context=event['input']['context'], resolver=event['input']['resolver']),
            relation='same owning case and input role; fresh file lifetime, never a historical hash backfill'))
    assert len({(e['pid'], e['input']['context']) for e in events}) == len(events)
    return dict(schema='metadata-resolver-coverage-v1', task='MIST-2512', run='df7107d1-493d-4c9d-8255-d421515981e5',
        session=SESSION, parent='opportunity-metadata-provider-loading-tests', priorCheckpoint=PRIOR,
        historicalResolverEvents=history_rows, historicalGaps=gaps, recaptureEvents=events, replacements=replacements,
        caseCounts=dict(instrumented=case_counts[True], restored=case_counts[False]),
        limits=['Historical reference coverage is a descriptor lookup, not proof of identical file lifetimes.',
            'The three original identities are unavailable; only fresh recaptures establish their owning input roles.',
            'No elapsed/allocation/GC/overhead or optimization claim uses these observer runs.'])


def check(bundle):
    current_manifest = bundle / 'resolver-manifest.json'
    if current_manifest.exists():
        for item in json.loads(current_manifest.read_text())['retainedInputs']:
            raw = (bundle / Path(item['path']).relative_to(BUNDLE.relative_to(REPO))).read_bytes()
            assert len(raw) == item['bytes'] and hashlib.sha256(raw).hexdigest() == item['sha256'], item['path']
    actual = derive(bundle)
    assert load(bundle / 'resolver-coverage.json.gz') == actual
    data = load(bundle / 'resolver-observations.json.gz')
    positive = next(e for a in data['attempts'] for p in a['events'] for e in p['rows'])
    for mutate in ('missing-hash', 'reordered', 'invalid-absence'):
        event = copy.deepcopy(positive)
        if mutate == 'missing-hash':
            event['input']['resolvable'][-1]['sha256'] = None
        elif mutate == 'reordered':
            event['input']['resolvable'].reverse()
        else:
            event['input']['resolvable'][-1].update(bytes=-1, sha256='0' * 64)
        try:
            validate_event(event)
        except AssertionError:
            pass
        else:
            raise AssertionError('Negative control accepted: ' + mutate)
    absent = dict(path='/explicitly-absent.dll', bytes=-1, sha256=None)
    assert validate_file(absent) == 'explicit-absence'
    print('PASS: all recaptured resolver descriptors, ordered input/context associations, three fresh closure roles, '
        '3/3 instrumented and restored cases; missing-hash/order/absence negative controls; historical gaps explicit')



def manifest(bundle):
    relative = str(bundle.relative_to(REPO))
    names = subprocess.check_output(['git', 'ls-files', '--cached', '--others', '--exclude-standard', '--', relative],
        cwd=REPO, text=True).splitlines()
    retained = [digest(REPO / name) for name in sorted(set(names))
        if Path(name).name not in ('resolver-manifest.json', 'BYTE-INVENTORY.md')]
    changes = subprocess.check_output(['git', 'diff', SOURCE, '--', 'Source', 'Test', 'samples'], cwd=REPO, text=True)
    assert not changes
    value = dict(schema='metadata-resolver-manifest-v1', task='MIST-2512', session=SESSION,
        run='df7107d1-493d-4c9d-8255-d421515981e5', priorCheckpoint=PRIOR,
        preparationCheckpoint=subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=REPO, text=True).strip(),
        originMainAtPreparation='641bf008ffb9976abe63e730bc9156b1bb955b48',
        source=SOURCE, sourceDelta=changes,
        submodule=subprocess.check_output(['git', 'submodule', 'status'], cwd=REPO, text=True).strip(),
        originalManifest=dict(checkpoint=PRIOR, path=relative + '/manifest.json.gz',
            scope='Frozen historical inputs and checks; current hashes are in this supplement.'),
        retainedInputs=retained)
    (bundle / 'resolver-manifest.json').write_text(json.dumps(value, indent=2) + '\n')
    print('PASS: supplemental current-file manifest; production/test/sample source unchanged')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['collect', 'recompute', 'check', 'manifest'])
    parser.add_argument('--scratch', type=Path, default=REPO / 'TestResults/rework2512')
    parser.add_argument('--bundle', type=Path, default=BUNDLE)
    args = parser.parse_args()
    if args.mode == 'collect':
        output = args.scratch / 'normalized'
        collect(args.scratch.resolve(), output.resolve())
        (args.bundle / 'resolver-observations.json.gz').write_bytes((output / 'observations.json.gz').read_bytes())
    elif args.mode == 'recompute':
        save(args.bundle / 'resolver-coverage.json.gz', pack(derive(args.bundle)))
    elif args.mode == 'manifest':
        manifest(args.bundle)
    else:
        check(args.bundle)


if __name__ == '__main__':
    main()
