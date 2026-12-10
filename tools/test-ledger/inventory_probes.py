#!/usr/bin/env python3
"""Preserve bounded inventory probes using the accepted extractor without modifying it."""
import argparse
import base64
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
sys.dont_write_bytecode = True
from profile_extract import extract, node, NS


def digest(path):
    data = path.read_bytes()
    return {'path': str(path), 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest()}


def save(path, data):
    path.write_bytes(gzip.compress(json.dumps(data, sort_keys=True, separators=(',', ':')).encode(), mtime=0))


def normalize(scratch, bundle, ledgers, name):
    repo = Path.cwd()
    attempts = []
    for ledger in ledgers:
        per_file = []
        validations = []
        for trx in sorted((ledger / 'trx').glob('*.trx')):
            with tempfile.TemporaryDirectory(dir=repo / 'TestResults') as temporary:
                folder = Path(temporary)
                (folder / 'trx').mkdir()
                (folder / 'trx' / trx.name).symlink_to(trx.resolve())
                projected, checks = extract(folder, repo)
            item = projected['assemblies'][0]
            item['raw'] = digest(trx)
            raw = ET.parse(trx).getroot()
            assert item['definitions'] == [node(d) for d in raw.findall('t:TestDefinitions/t:UnitTest', NS)]
            assert item['results'] == [[dict(r.attrib), node(r.find('t:Output', NS)) if r.get('outcome') != 'Passed' or r.find('t:Output/t:ErrorInfo', NS) is not None else None] for r in raw.findall('t:Results/t:UnitTestResult', NS)]
            assert all(c['counter_matches'] and c['all_definitions_resolve'] and c['exact_result_attributes'] and c['exact_definition_nodes'] and c['outcomes_match'] for c in checks)
            per_file.append(item)
            validations.extend(checks)
        attempts.append({'ledger': str(ledger), 'assemblies': per_file, 'validation': validations,
                         'summary': (ledger / 'summary.txt').read_text(), 'failures': (ledger / 'failures.txt').read_text(),
                         'raw_text_provenance': [digest(ledger / name) for name in ('test.log', 'env.txt')],
                         'outcome': [l for l in (ledger / 'env.txt').read_text().splitlines() if l.startswith('outcome:')]})
    counts = []
    for directory in ('counts', 'missing-counts'):
        for path in sorted((scratch / directory).glob('*.txt')):
            rows = []
            for line in path.read_text().splitlines():
                encoded, count = line.split('\t')
                rows.append({'site': base64.b64decode(encoded).decode(), 'count': int(count)})
            counts.append({'partition': directory, 'pid': int(path.stem), 'raw': digest(path), 'rows': rows})
    totals = Counter()
    for process in counts:
        for row in process['rows']:
            totals[row['site'].rsplit(':', 1)[1]] += row['count']
    changed = json.loads((scratch / 'changed.json').read_text())
    output = {'schema': 1, 'source': subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip(),
              'changes': changed, 'attempts': attempts, 'counts': counts, 'totals': totals,
              'limitations': 'Counts cover successful wrapped calls or executed iterator entries in the supplied probe capture. The report identifies each population and patch. Zero-case TRX remains assembly=null. This is no whole-suite timing or descendant count; source scans are syntactic, not semantic resolution.'}
    save(bundle / name, output)
    print(json.dumps({'totals': totals, 'cases': [sum(len(a['results']) for a in p['assemblies']) for p in attempts],
                      'source_sites': sum(len(c['sites']) for c in changed)}, indent=2))


def restore(scratch):
    for row in json.loads((scratch / 'changed.json').read_text()):
        shutil.copyfile(scratch / 'backup' / row['path'], row['path'])


def nested(bundle):
    names = ['mist.tests.dll', 'mist.cli.tests.dll', 'storm.sourcegenerator.tests.dll', 'storm.consumerintegration.tests.dll']
    text = '\n'.join('Test run for /fixture/' + name + ' (.NETCoreApp,Version=v10.0)' for name in names + ['Testing.dll']) + '\nPassed! - Failed: 0, Passed: 5, Skipped: 0, Total: 5 - Testing.dll\n'
    fixtures = []
    for i, name in enumerate(names):
        xml = f'<TestRun xmlns="{NS["t"]}"><Times start="2026-12-10T00:00:00.0000000Z" finish="2026-12-10T00:00:01.0000000Z"/><TestDefinitions><UnitTest id="{i}" storage="/fixture/{name}"/></TestDefinitions><Results><UnitTestResult testName="fixture-{i}" outcome="Passed" startTime="2026-12-10T00:00:00.0000000Z" duration="00:00:01.0000000"/></Results><ResultSummary><Counters total="1" passed="1" failed="0"/></ResultSummary></TestRun>'
        fixtures.append({'name': str(i) + '.trx', 'text': xml})
    with tempfile.TemporaryDirectory(dir=Path.cwd() / 'TestResults') as temporary:
        scratch = Path(temporary)
        (scratch / 'trx').mkdir()
        for row in fixtures:
            (scratch / 'trx' / row['name']).write_text(row['text'])
        (scratch / 'test.log').write_text(text)
        (scratch / 'env.txt').write_text('outcome: test exit 0 after 1s\n')
        process = subprocess.run([sys.executable, 'tools/test-ledger/failures.py', str(scratch)], capture_output=True, text=True)
        summary = (scratch / 'summary.txt').read_text()
        assert process.returncode == 0 and 'no trx: Testing.dll started and never finished' in summary
        result = {'schema': 1, 'fixtures': fixtures, 'test_stdout': text, 'env': 'outcome: test exit 0 after 1s\n',
                  'command': 'python3 tools/test-ledger/failures.py <fixture>', 'exit': process.returncode,
                  'stdout': process.stdout, 'stderr': process.stderr, 'summary': summary,
                  'failures': (scratch / 'failures.txt').read_text(), 'subject': digest(Path('tools/test-ledger/failures.py'))}
    (bundle / 'nested-transcript.json').write_text(json.dumps(result, indent=2) + '\n')
    print(summary)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=('normalize', 'restore', 'nested'))
    parser.add_argument('bundle', type=Path)
    parser.add_argument('--scratch', type=Path, default=Path('TestResults/inventory2467/roslyn-probe'))
    parser.add_argument('--ledgers', nargs='*', type=Path)
    parser.add_argument('--name', default='roslyn-probe.json.gz')
    args = parser.parse_args()
    if args.mode == 'normalize':
        normalize(args.scratch, args.bundle, args.ledgers, args.name)
    elif args.mode == 'restore':
        restore(args.scratch)
    else:
        nested(args.bundle)
