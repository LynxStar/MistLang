#!/usr/bin/env python3
"""Recompute MIST-2497 exclusively from complete retained identity, source and case inputs."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
sys.dont_write_bytecode = True


def load(path):
    return json.loads(gzip.decompress(path.read_bytes()))


def encode(data):
    return gzip.compress(json.dumps(data, sort_keys=True, separators=(',', ':')).encode(), mtime=0)


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'))


def ref_key(reference, process):
    return canonical({'roslyn': process['roslyn'], 'file': reference['file'],
        'image': process['files'].get(reference['file']),
        'kind': reference['kind'], 'aliases': reference['aliases'],
        'embed': reference['EmbedInteropTypes'], 'type': reference['type']})


def tree_key(tree):
    return canonical({k: v for k, v in tree.items() if k != 'id'})


def population(data):
    rows = []
    for attempt in data['attempts']:
        for assembly in attempt['assemblies']:
            definitions = {d[1]['id']: d for d in assembly['definitions']}
            for attrs, detail in assembly['results']:
                definition = definitions[attrs['testId']]
                method = next(n[1] for n in definition[3] if n[0] == 'TestMethod')
                rows.append({'assembly': assembly['assembly'], 'name': attrs['testName'],
                    'class': method['className'], 'method': method['name'], 'outcome': attrs['outcome']})
    return rows


def analyze(bundle):
    identities = load(bundle / 'identities.json.gz')
    audit = load(bundle / 'source-audit.json.gz')
    site_rows = {}
    file_rows = defaultdict(lambda: {'calls': Counter(), 'parses': [], 'compilations': []})
    reference_groups = defaultdict(list)
    parse_groups = defaultdict(list)
    calls = []
    for capture in identities['processes']:
        process = capture['data']
        pid = process['pid']
        for row in sorted(process['observations'], key=lambda o: o['sequence']):
            path, line, start, length, operation = row['site'].rsplit(':', 4)
            site = row['site']
            data = row['detail']
            file_rows[path]['calls'][operation] += 1
            call = {'pid': pid, 'sequence': row['sequence'], 'site': site,
                    'object': data['id'], 'callers': row['callers']}
            site_rows.setdefault(site, {'path': path, 'line': int(line), 'spanStart': int(start),
                'spanLength': int(length), 'operation': operation, 'calls': []})['calls'].append([pid, row['sequence']])
            if operation == 'MetadataReference.CreateFromFile':
                key = ref_key(data, process)
                reference_groups[key].append([pid, row['sequence'], data['id']])
                call['referenceKey'] = key
            elif operation == 'CSharpSyntaxTree.ParseText':
                key = tree_key(data)
                parse_groups[key].append([pid, row['sequence'], data['id']])
                call['treeKey'] = hashlib.sha256(key.encode()).hexdigest()
                file_rows[path]['parses'].append([pid, data['id'], call['treeKey']])
            else:
                call['trees'] = [[pid, t['id'], hashlib.sha256(tree_key(t).encode()).hexdigest()] for t in data['trees']]
                call['references'] = [[pid, r['id'], ref_key(r, process)] for r in data['references']]
                call['compilationKey'] = canonical({'trees': [tree_key(t) for t in data['trees']],
                    'references': [ref_key(r, process) for r in data['references']], 'options': data['options']})
                file_rows[path]['compilations'].append(call)
            calls.append(call)
    files = []
    for path, row in sorted(file_rows.items()):
        retained = {(t[0], t[1]) for c in row['compilations'] for t in c['trees']}
        duplicate_refs = sum(len(c['references']) - len({r[2] for r in c['references']}) for c in row['compilations'])
        files.append({'path': path, 'calls': dict(row['calls']),
            'parsedObjects': len(row['parses']), 'distinctParseInputs': len({t[2] for t in row['parses']}),
            'parsedObjectsRetainedByDirectCompilations': sum((t[0], t[1]) in retained for t in row['parses']),
            'compilationTreeCounts': dict(Counter(len(c['trees']) for c in row['compilations'])),
            'distinctCompilationInputsExcludingAssemblyName': len({c['compilationKey'] for c in row['compilations']}),
            'duplicateReferenceEntries': duplicate_refs})
    source_sites = set(s for c in audit['changed'] for s in c['sites'])
    assert set(site_rows) == source_sites
    assert len(source_sites) == 80 and len(file_rows) == 17
    source_map = []
    members = {}
    for f in audit['files']:
        for member in f['members']:
            if member['kind'] != 'MethodDeclaration':
                continue
            identity = member['owner'] + '.' + member['name']
            members[identity] = (f['path'], member)
            direct = [c for c in member['calls'] if c['expression'] in
                ('CSharpCompilation.Create', 'MetadataReference.CreateFromFile', 'CSharpSyntaxTree.ParseText')]
            source_map.append({'identity': identity, 'path': f['path'], 'line': member['line'],
                'attributes': member['attributes'], 'directCalls': direct,
                'assertions': [c for c in member['calls'] if c['expression'].startswith('Assert.')],
                'otherCalls': [c for c in member['calls'] if c not in direct and not c['expression'].startswith('Assert.')]})
    cases = population(load(bundle / 'identity-cases.json.gz'))
    accepted = json.loads(gzip.decompress(subprocess.check_output(['git', 'show',
        'e46ddd5777a9901026bde8fe317607fa295f9872:tools/test-ledger/results/9c9f8dee-f3717105/roslyn-probe.json.gz'])))
    assert Counter(canonical(c) for c in cases) == Counter(canonical(c) for c in population(accepted))
    if (bundle / 'restored-cases.json.gz').exists():
        restored = population(load(bundle / 'restored-cases.json.gz'))
        assert Counter(canonical(c) for c in cases) == Counter(canonical(c) for c in restored)
    class_attributes = {m['owner'] + '.' + m['name']: m['attributes'] for f in audit['files']
        for m in f['members'] if m['kind'] in ('ClassDeclaration', 'RecordDeclaration')}
    case_map = []
    for case in cases:
        identity = case['class'] + '.' + case['method']
        assert identity in members, identity
        path, member = members[identity]
        case_map.append(dict(case, path=path, line=member['line'], attributes=class_attributes.get(case['class'], []) + member['attributes'],
            directObservedCalls=[[c['pid'], c['sequence']] for c in calls if identity in c['callers']],
            attributionLimit='Caller method, not parameter/trial identity; shared lazy initialization belongs to every consumer in source map.'))
    for capture in identities['processes']:
        process = capture['data']
        assert len({o['sequence'] for o in process['observations']}) == len(process['observations'])
        for observation in process['observations']:
            detail = observation['detail']
            trees = [detail] if observation['site'].endswith('ParseText') else detail.get('trees', [])
            for tree in trees:
                assert hashlib.sha256(tree['source'].encode()).hexdigest() == tree['sha256']
    controls = json.loads((bundle / 'identity-controls.json').read_text())
    assert controls['samePathSamePropertiesSameObject'] is False
    assert not controls['plain']['diagnostics'] and not controls['aliasQualified']['diagnostics']
    assert {d['Id'] for d in controls['aliasAsPlain']['diagnostics']} == {'CS0103'}
    assert 'CS0430' in {d['Id'] for d in controls['plainAsQualified']['diagnostics']}
    assert 'CS1752' in {d['Id'] for d in controls['embedded']['diagnostics']}
    assert {d['Id'] for d in controls['differentVersion']['diagnostics']} == {'CS0029'}
    assert controls['disposal']['afterDispose']['exception'] == 'System.ObjectDisposedException'
    assert not controls['replacedPath']['oldSnapshot']['diagnostics']
    assert {d['Id'] for d in controls['replacedPath']['newSnapshot']['diagnostics']} == {'CS0029'}
    assert len(controls['enumeration']['lazy']) == 11 and sum(t['retained'] for t in controls['enumeration']['lazy']) == 5
    assert len(controls['enumeration']['eager']) == 5 and all(t['retained'] for t in controls['enumeration']['eager'])
    process_reference_keys = {(c['pid'], c['referenceKey']) for c in calls if 'referenceKey' in c}
    main_processes = [p['data'] for p in identities['processes'] if 'Version=5.0.0.0,' in p['data']['roslyn']]
    core_intersections = []
    for process in main_processes:
        sets = [{r['id'] for r in o['detail']['references']} for o in process['observations'] if o['site'].endswith('.Create')]
        core_intersections.append(len(set.intersection(*sets)))
    totals = Counter(c['site'].rsplit(':', 1)[1] for c in calls)
    assert totals == {'CSharpCompilation.Create': 74, 'MetadataReference.CreateFromFile': 324, 'CSharpSyntaxTree.ParseText': 416}
    assert len(cases) == 184 and {c['outcome'] for c in cases} == {'Passed'}
    return {'schema': 1, 'totals': totals, 'sourceSites': len(source_sites), 'observedSites': len(site_rows),
        'unobservedSites': sorted(source_sites - set(site_rows)), 'sites': site_rows,
        'files': files, 'calls': calls, 'referenceGroups': dict(reference_groups),
        'parseGroups': dict(parse_groups), 'sourceMethodMap': source_map, 'caseMap': case_map,
        'controlsChecked': True, 'cases': len(cases), 'processLocalReferenceGroups': len(process_reference_keys),
        'repeatedReferenceCreationsBeyondFirstPerProcessKey': totals['MetadataReference.CreateFromFile'] - len(process_reference_keys),
        'coreReferenceObjectIntersections': core_intersections}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=('analyze', 'readback'))
    parser.add_argument('bundle', type=Path)
    parser.add_argument('--checkpoint', default='HEAD')
    args = parser.parse_args()
    if args.mode == 'analyze':
        result = analyze(args.bundle)
        (args.bundle / 'analysis.json.gz').write_bytes(encode(result))
    else:
        import tempfile
        script_path = 'tools/test-ledger/reference_audit.py'
        assert Path(__file__).read_bytes() == subprocess.check_output(['git', 'show', args.checkpoint + ':' + script_path])
        tracked = subprocess.check_output(['git', 'ls-tree', '-r', '--name-only', args.checkpoint, '--', str(args.bundle)], text=True).splitlines()
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            for path in tracked:
                subprocess.run(['git', 'ls-files', '--error-unmatch', path], check=True, stdout=subprocess.DEVNULL)
                target = folder / Path(path).name
                target.write_bytes(subprocess.check_output(['git', 'show', args.checkpoint + ':' + path]))
            manifest = json.loads((folder / 'manifest.json').read_text())
            for row in manifest['scriptsAndProbeInputs']:
                subprocess.run(['git', 'ls-files', '--error-unmatch', row['path']], check=True, stdout=subprocess.DEVNULL)
                data = subprocess.check_output(['git', 'show', args.checkpoint + ':' + row['path']])
                assert hashlib.sha256(data).hexdigest() == row['sha256'], row['path']
            for name in ('identity-cases.json.gz', 'restored-cases.json.gz'):
                projected = load(folder / name)
                for attempt in projected['attempts']:
                    assert not attempt['failures']
                    for assembly, validation in zip(attempt['assemblies'], attempt['validation']):
                        assert len(assembly['results']) == int(assembly['counters']['total'])
                        assert all(validation[k] for k in ('counter_matches', 'all_definitions_resolve', 'exact_result_attributes', 'exact_definition_nodes', 'outcomes_match'))
            result = analyze(folder)
            assert encode(result) == (folder / 'analysis.json.gz').read_bytes()
            for file in load(folder / 'source-audit.json.gz')['files']:
                if file['path'].startswith('Source/Storm.SourceGenerator/'):
                    data = subprocess.check_output(['git', '-C', 'Source/Storm.SourceGenerator', 'show', 'b71f605438263e820b6271123f1eb703af458563:' + file['path'].removeprefix('Source/Storm.SourceGenerator/')])
                else:
                    data = subprocess.check_output(['git', 'show', args.checkpoint + ':' + file['path']])
                assert hashlib.sha256(data).hexdigest() == file['sha256']
    print(json.dumps({k: result[k] for k in ('totals', 'sourceSites', 'observedSites', 'unobservedSites', 'cases', 'controlsChecked')}, indent=2))


if __name__ == '__main__':
    main()
