#!/usr/bin/env python3
"""Losslessly normalize survey JSON; validate raw extraction and recompute Git inputs."""
import argparse
from collections import Counter
from copy import deepcopy
import gzip
import hashlib
import json
from pathlib import Path
import statistics
import shutil
import subprocess
import tempfile

BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
SOURCE = '145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2'
INVENTORY_SOURCE = 'e96cffad89ff93547eb76c90e9b298da4ede3c16'

def packed(value):
    return gzip.compress(json.dumps(value, sort_keys=True, separators=(',', ':')).encode(), mtime=0)

def load(path):
    return json.loads(gzip.decompress(path.read_bytes()))

def sha(data):
    return hashlib.sha256(data).hexdigest()

def file_digest(path):
    data = path.read_bytes()
    return dict(path=str(path.relative_to(REPO)), bytes=len(data), sha256=sha(data))

def strip_wrappers(rows, producer, semantic=False):
    def visit(value):
        if isinstance(value, dict):
            return {k: visit(v) for k, v in value.items() if k not in ('id', 'predicate', 'assembly')}
        if isinstance(value, list):
            return [visit(v) for v in value]
        return value
    result = []
    for row in deepcopy(rows):
        row.pop('id')
        if producer == 'predicates':
            row['site'].pop('id')
        result.append(visit(row) if semantic else row)
    return result


def validate_graph(graph):
    ids = [r['id'] for r in graph['rows']]
    assert len(ids) == len(set(ids))
    allowed = set(ids)
    def visit(value):
        if isinstance(value, dict):
            if set(value) == {'reference'}:
                assert value['reference'] in allowed
            for v in value.values():
                visit(v)
        elif isinstance(value, list):
            for v in value:
                visit(v)
    visit(graph)

def derive(data):
    assert data['schema'] == 'mist-survey-ownership-v1'
    assert len(data['captures']) == 8 and len(data['measurements']) == 84
    for graph in data['inputs'] + data['after']:
        validate_graph(graph)
    def canonical_graph(graph):
        indices = {row['id']: i + 1 for i, row in enumerate(graph['rows'])}
        def visit(value):
            if isinstance(value, dict):
                return {key: indices[item] if key in ('id', 'reference') else visit(item) for key, item in value.items()}
            if isinstance(value, list):
                return [visit(item) for item in value]
            if isinstance(value, str) and (value.startswith('A/') or value.startswith('B/')):
                return value[2:]
            return value
        return visit(graph)
    assert canonical_graph(data['inputs'][0]) == canonical_graph(data['inputs'][1])
    identities = []
    rule_counts = []
    for capture in data['captures']:
        enums = capture['enumerations']
        expected = {'conversion': (6, 1), 'program': (39, 21), 'clone': (6, 2), 'empty': (0, 0)}
        assert (len(enums[0]['declarations']), len(enums[0]['predicates'])) == expected[capture['scope']]
        assert len(enums) == 3
        assert len({e['context'] for e in enums}) == 3
        assert len({e['model'] for e in enums}) == 1
        for producer in ('declarations', 'predicates'):
            values = [strip_wrappers(e[producer], producer) for e in enums]
            assert all(v == values[0] for v in values)
            wrapper_sets = [{r['id'] for r in e[producer]} for e in enums]
            assert all(not a & b for i, a in enumerate(wrapper_sets) for b in wrapper_sets[i + 1:])
            if producer == 'predicates':
                site_sets = [{r['site']['id'] for r in e[producer]} for e in enums]
                assert all(not a & b for i, a in enumerate(site_sets) for b in site_sets[i + 1:])
            identities.append(dict(fixture=capture['fixture'], scope=capture['scope'], producer=producer,
                cardinality=len(enums[0][producer]), stable_value_order=True, fresh_wrappers=True,
                distinct_predicate_objects=len({r['predicate'] for r in enums[0][producer]}) if producer == 'predicates' else None,
                distinct_sites=len({r['site']['id'] for r in enums[0][producer]}) if producer == 'predicates' else None))
        rules = capture['rules']
        assert len(rules) == 12
        for i in range(0, len(rules), 2):
            assert rules[i]['rule'] == rules[i + 1]['rule']
            assert rules[i]['diagnostics'] == rules[i + 1]['diagnostics']
            rule_counts.append(dict(fixture=capture['fixture'], scope=capture['scope'], rule=rules[i]['rule'],
                count=len(rules[i]['diagnostics']), numbers=dict(Counter(d['number'] for d in rules[i]['diagnostics']))))
    assert len({row['kind'] for row in data['captures'][1]['enumerations'][0]['declarations']}) == 15
    for index in range(4):
        a, b = data['captures'][index], data['captures'][index + 4]
        assert a['scope'] == b['scope']
        for producer in ('declarations', 'predicates'):
            assert strip_wrappers(a['enumerations'][0][producer], producer, True) == strip_wrappers(b['enumerations'][0][producer], producer, True)
            assert not {r['id'] for r in a['enumerations'][0][producer]} & {r['id'] for r in b['enumerations'][0][producer]}
        assert a['rules'] == b['rules']
        assert a['scopeId'] != b['scopeId'] and not set(a['nodes']) & set(b['nodes'])
    for capture, lifetime in zip(data['captures'], data['lifetime']):
        assert lifetime['resurveyDeclarationsEqual'] and lifetime['resurveyPredicatesEqual']
        assert lifetime['declarations'] == capture['retainedDeclarations']
        assert lifetime['predicates'] == capture['retainedPredicates']
    allocations = []
    for measure in data['measurements']:
        rows = measure['rows']
        assert len(rows) == 6 and [r['sample'] for r in rows] == list(range(-1, 5))
        assert all(r['thread'] == data['ownerThread'] and r['repetitions'] == 16 for r in rows)
        assert [r['warmup'] for r in rows] == [True, False, False, False, False, False]
        valid = rows[1:]
        assert len({r['checksum'] for r in valid}) == 1
        bytes_per_call = [r['bytes'] / r['repetitions'] for r in valid]
        allocations.append(dict(scope=measure['scope'], operation=measure['operation'],
            bytes_per_call=bytes_per_call, median_bytes=statistics.median(bytes_per_call),
            min_bytes=min(bytes_per_call), max_bytes=max(bytes_per_call),
            checksum=valid[0]['checksum'], ticks_per_call=[r['ticks'] / r['repetitions'] for r in valid],
            gc_samples=[r['collections'] for r in valid]))
    graph_changes = []
    if 'graphControls' in data:
        assert data['graphScopeRestored']
        assert data['graphControls'][0]['graph'] != data['graphControls'][1]['graph']
        for row in data['graphControls']:
            assert row['graph'] == row['repeatedGraph'] and row['graph'] != row['priorModelGraph']
        for before, after in zip(data['inputs'], data['after']):
            assert {k: v for k, v in before.items() if k != 'rows'} == {k: v for k, v in after.items() if k != 'rows'}
            b = {r['id']: r for r in before['rows']}
            a = {r['id']: r for r in after['rows']}
            assert set(a) == set(b)
            changes = []
            for key in b:
                if a[key] == b[key]:
                    continue
                assert a[key]['type'] == b[key]['type'] == 'Mist.Common.Source.SourceText'
                field = 'SourceText.<ContentHash>k__BackingField'
                original, final = deepcopy(b[key]), deepcopy(a[key])
                assert original['fields'][field] is None
                assert final['fields'][field] == sha(final['fields']['SourceText.<Contents>k__BackingField'].encode())
                changes.append(dict(id=key, type=final['type'], field=field, before=None, after=final['fields'][field]))
                original['fields'].pop(field)
                final['fields'].pop(field)
                assert original == final
            graph_changes.append(changes)
    assert all(r['max_bytes'] == 0 for r in allocations if r['operation'] == 'empty-delegate')
    bounds = []
    for producer in ('declarations', 'predicates'):
        relevant = [r for r in allocations if r['operation'] == producer + '-stream' and r['scope'] != 'empty']
        arrays = [r for r in allocations if r['operation'] == producer + '-array' and r['scope'] != 'empty']
        materialized = [r for r in allocations if r['operation'] == producer + '-materialize' and r['scope'] != 'empty']
        for row in arrays:
            assert row['max_bytes'] == 0
        three_streams = 3 * sum(r['median_bytes'] for r in relevant)
        once_materialized = sum(r['median_bytes'] for r in materialized)
        bounds.append(dict(producer=producer, fixture='A; conversion/program/clone only',
            three_stream_enumerations_bytes=three_streams, one_materialization_bytes=once_materialized,
            conditional_bytes_avoided=three_streams - once_materialized,
            whole_suite_saving=None, status='Supported bounded repeated allocation; no retained optimization'))
    return dict(schema=1, identities=identities, rule_counts=rule_counts, allocations=allocations,
                source_graph_changes=graph_changes, conditional_bounds=bounds,
                counts=dict(scope_captures=8, identity_enumerations_per_producer=24, measurement_groups=84,
                    rows_including_warmups=504, measured_invocations=6720, warmup_invocations=1344,
                    source_equivalent_independent_models=2, isomorphic_complete_input_graphs=True))

def collect(scratch, output):
    output.mkdir(parents=True, exist_ok=True)
    if output.resolve() != BUNDLE:
        (output / 'probe').mkdir(exist_ok=True)
        for path in (BUNDLE / 'probe').iterdir():
            if path.is_file():
                shutil.copyfile(path, output / 'probe' / path.name)
        shutil.copyfile(BUNDLE / 'initial-probe-sources.json.gz', output / 'initial-probe-sources.json.gz')
    attempts = []
    validations = []
    for path in sorted(scratch.glob('*/attempt.json')):
        record = json.loads(path.read_text())
        if 'raw' in record:
            raw_path = REPO / record['raw']['path']
            assert file_digest(raw_path) == record['raw']
            raw = json.loads(raw_path.read_text())
            encoded = packed(raw)
            decoded = json.loads(gzip.decompress(encoded))
            assert decoded == raw
            derived = derive(decoded)
            name = record['label'] + '.json.gz'
            (output / name).write_bytes(encoded)
            record['normalized'] = dict(path=name, bytes=len(encoded), sha256=sha(encoded), schema=raw['schema'], extractor=file_digest(Path(__file__).resolve()))
            validations.append(dict(attempt=record['label'], exact_json_roundtrip=True, all_fields_retained=True,
                captures=len(raw['captures']), measurement_rows=sum(len(m['rows']) for m in raw['measurements']),
                input_graph_rows=[len(g['rows']) for g in raw['inputs']], raw=record['raw'], normalized=record['normalized']))
            (output / (record['label'] + '-derived.json.gz')).write_bytes(packed(derived))
        attempts.append(record)
    (output / 'attempts.json.gz').write_bytes(packed(attempts))
    (output / 'extraction-validation.json').write_text(json.dumps(dict(schema=1, projection='Lossless JSON of standalone probe; no TRX or XML is produced', validations=validations), indent=2) + '\n')
    print(json.dumps(validations, indent=2))

def manifest(output):
    def git(*args):
        return subprocess.check_output(['git', *args], cwd=REPO, text=True).strip()
    paths = sorted(p for root in ('Source/Mist/ProgramAnalysis', 'Source/Mist/ProgramModel', 'Source/Mist/Common/Source', 'Source/Mist/Common/Diagnostics')
                   for p in (REPO / root).rglob('*.cs'))
    extras = ['Directory.Build.props', 'Directory.Packages.props', 'NuGet.Config', 'Source/Mist/Mist.csproj', 'global.json', '.editorconfig', 'Mist.slnx', 'Source/Mist/Grammar/Mist.storm', 'specs/local-functions/requirements.md']
    rows = [file_digest(p) for p in paths + [REPO / p for p in extras if (REPO / p).exists()]]
    package_inputs = []
    for project in ('Source/Mist', 'Source/Storm.SourceGenerator', str(BUNDLE.relative_to(REPO) / 'probe')):
        path = REPO / project / 'obj/project.assets.json'
        assets = json.loads(path.read_text())
        package_inputs.append(dict(project=project, raw=file_digest(path),
            libraries={name: {key: value for key, value in library.items() if key in ('type', 'sha512')}
                       for name, library in assets['libraries'].items()}, frameworks=list(assets['targets'])))
    identities = dict(schema=1, source=SOURCE, origin_main=git('rev-parse', 'origin/main'), inventory_source=INVENTORY_SOURCE,
        submodule=git('ls-tree', 'HEAD', 'Source/Storm.SourceGenerator'), status=git('status', '--porcelain'),
        sdk=subprocess.check_output(['/Users/lynxstar/.dotnet/dotnet', '--version'], text=True).strip(),
        packages=package_inputs, runtimes=subprocess.check_output(['/Users/lynxstar/.dotnet/dotnet', '--list-runtimes'], text=True).strip(),
        hardware={k: subprocess.check_output(['sysctl', '-n', k], text=True).strip() for k in ('hw.model', 'hw.memsize', 'hw.ncpu', 'machdep.cpu.brand_string')},
        os=subprocess.check_output(['sw_vers'], text=True).strip(), sources=rows, absent_inputs=[p for p in extras if not (REPO / p).exists()],
        inventory_delta=git('diff', '--name-status', INVENTORY_SOURCE, SOURCE).splitlines(),
        production_delta=git('diff', '--name-status', INVENTORY_SOURCE, SOURCE, '--', 'Source').splitlines(),
        accepted=dict(profile='9c9f8dee34ee02a30b250b3aecb74d0223ce3651:tools/test-ledger/results/2f66b1d1-cea02fd4/',
            inventory='e46ddd5777a9901026bde8fe317607fa295f9872:tools/test-ledger/results/9c9f8dee-f3717105/',
            roslyn='2c26f37de73fa752b5bc1c99b37a9ffbde4df1e7:tools/test-ledger/results/44314c04-5601f3bf/'))
    assert not identities['production_delta']
    (output / 'manifest.json.gz').write_bytes(packed(identities))

def check(bundle, checkpoint=None):
    if checkpoint:
        names = subprocess.check_output(['git', 'ls-tree', '-r', '--name-only', checkpoint, '--', str(bundle.relative_to(REPO))], cwd=REPO, text=True).splitlines()
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            for name in names:
                path = root / Path(name).relative_to(bundle.relative_to(REPO))
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(subprocess.check_output(['git', 'show', checkpoint + ':' + name], cwd=REPO))
            check(root)
            # The verifier itself also executes from Git bytes, not a working-tree import.
            process = subprocess.run(['python3', str(root / 'audit.py'), 'check', '--bundle', str(root)], cwd=REPO)
            assert process.returncode == 0
            for row in load(root / 'manifest.json.gz')['sources']:
                data = subprocess.check_output(['git', 'show', SOURCE + ':' + row['path']], cwd=REPO)
                assert len(data) == row['bytes'] and sha(data) == row['sha256']
        print('Git readback, independent Git-script execution, source hashes and derived bytes verified:', checkpoint)
        return
    attempts = load(bundle / 'attempts.json.gz')
    initial_sources = load(bundle / 'initial-probe-sources.json.gz')
    for record in attempts:
        if 'normalized' not in record:
            assert record['status'].startswith('busy-deferred') or record['status'].endswith('failed')
            continue
        normalized = bundle / record['normalized']['path']
        assert sha(normalized.read_bytes()) == record['normalized']['sha256']
        assert sha((bundle / 'audit.py').read_bytes()) == record['normalized']['extractor']['sha256'] if (bundle / 'audit.py').exists() else sha(Path(__file__).read_bytes()) == record['normalized']['extractor']['sha256']
        data = load(normalized)
        assert packed(derive(data)) == (bundle / (record['label'] + '-derived.json.gz')).read_bytes()
        assert record['status'] == 'finished' and record['exit'] == 0
        assert all(p['exit'] == 0 and p['zero_warnings'] for p in record['preparations'])
        assert not record['before'] and not record['beforeProbe'] and not record['after']
        assert all(not sample['outsiders'] for sample in record['samples'])
        for row in record['probeSources']:
            name = Path(row['path']).name
            data = (bundle / 'probe' / name).read_bytes()
            if sha(data) != row['sha256']:
                data = initial_sources[name].encode()
            assert sha(data) == row['sha256'] and len(data) == row['bytes']
    print('All normalized rows, identities/order/lifetime, fresh diagnostics, controls, graphs and source identities verified.')

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=('collect', 'manifest', 'check', 'readback'))
    parser.add_argument('--scratch', type=Path, default=REPO / 'TestResults/survey2509')
    parser.add_argument('--bundle', type=Path, default=BUNDLE)
    parser.add_argument('--checkpoint', default='HEAD')
    args = parser.parse_args()
    if args.mode == 'collect':
        collect(args.scratch, args.bundle)
    elif args.mode == 'manifest':
        manifest(args.bundle)
    else:
        check(args.bundle, args.checkpoint if args.mode == 'readback' else None)
