#!/usr/bin/env python3
"""Normalize raw owner-domain probes; recompute every caller from retained inputs."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
sys.path.insert(0, str(REPO / 'tools/test-ledger'))
from profile_extract import extract, NS, node
from probe import digest, save


def load(path):
    return json.loads(gzip.decompress(path.read_bytes()))


def census(index):
    selected = {row['path'] for row in index if any(call['expression'] == 'StandardModelProbe.Build'
                for member in row['members'] for call in member['calls'])}
    while True:
        classes = {member['name'] for row in index if row['path'] in selected
                   for member in row['members'] if member['kind'] == 'ClassDeclaration'}
        added = {row['path'] for row in index if row['path'].startswith('Test/') and
                 any(any(call['expression'].startswith(name + '.') for name in classes)
                     for member in row['members'] for call in member['calls'])}
        if added <= selected:
            break
        selected |= added
    rows = [row for row in index if row['path'] in selected]
    save(BUNDLE / 'source.json.gz', rows)
    types = sorted({member['owner'] + '.' + member['name'] for row in rows for member in row['members']
                    if member['kind'] == 'ClassDeclaration' and any(
                        any(attribute.startswith(('Fact', 'Theory', 'Property')) for attribute in test['attributes'])
                        for test in row['members'] if test['owner'] == member['owner'] + '.' + member['name'])})
    (BUNDLE / 'filter.txt').write_text('|'.join('FullyQualifiedName~' + name for name in types) + '\n')


def normalize(scratch):
    attempts = []
    for folder in sorted(scratch.iterdir(), key=lambda path: path.stat().st_mtime):
        path = folder / 'attempt.json'
        if not path.exists():
            if (folder / 'deferred.json').exists():
                attempts.append(dict(label=folder.name, deferred=json.loads((folder / 'deferred.json').read_text())))
            continue
        attempt = json.loads(path.read_text())
        ledger = REPO / attempt['ledger']
        projected, checks = extract(ledger, REPO)
        assert len(projected['assemblies']) == 1 and projected['assemblies'][0]['assembly'] == 'mist.tests.dll'
        for assembly, trx in zip(projected['assemblies'], sorted((ledger / 'trx').glob('*.trx'))):
            raw = ET.parse(trx).getroot()
            assert assembly['definitions'] == [node(value) for value in raw.findall('t:TestDefinitions/t:UnitTest', NS)]
            assert assembly['entries'] == [dict(value.attrib) for value in raw.findall('t:TestEntries/t:TestEntry', NS)]
            assert [attrs for attrs, _ in assembly['results']] == [dict(value.attrib) for value in raw.findall('t:Results/t:UnitTestResult', NS)]
        assert all(check[key] for check in checks for key in ('counter_matches', 'all_definitions_resolve',
                   'exact_result_attributes', 'exact_definition_nodes', 'outcomes_match'))
        attempt.update(projected)
        attempt.update(validation=checks, summary=(ledger / 'summary.txt').read_text(), failures=(ledger / 'failures.txt').read_text(),
                       raw_text_provenance=[digest(ledger / name) for name in ('test.log', 'env.txt', 'summary.txt', 'failures.txt')])
        attempt['processes'] = []
        for path in sorted((folder / 'events').glob('*.jsonl')):
            rows = [json.loads(line) for line in path.read_text().splitlines()]
            attempt['processes'].append(dict(pid=int(path.stem), raw=digest(path), rows=rows))
        attempts.append(attempt)
    save(BUNDLE / 'observations.json.gz', dict(schema=1, attempts=attempts,
        patch=json.loads((scratch / 'patch.json').read_text()), patch_diff=(scratch / 'patch.diff').read_text(),
        extractor={name: digest(REPO / 'tools/test-ledger' / name) for name in ('profile_extract.py', 'profile_codec.py')}))


def method_identity(definition):
    child = next(child for child in definition[3] if child[0] == 'TestMethod')
    return child[1]['className'] + '.' + child[1]['name']


def recompute():
    source = load(BUNDLE / 'source.json.gz')
    observations = load(BUNDLE / 'observations.json.gz')
    sites = []
    for row in source:
        for member in row['members']:
            for call in member['calls']:
                if call['expression'] == 'StandardModelProbe.Build':
                    sites.append(dict(path=row['path'], line=call['line'], owner=member['owner'], member=member['name'],
                                      kind=member['kind'], arguments=call['arguments'], loop_depth=call['loops'], lambda_context=call['lambda']))
    case_maps = {}
    summaries = []
    all_calls = []
    for attempt in observations['attempts']:
        if 'deferred' in attempt:
            summaries.append(dict(label=attempt['label'], deferred=True))
            continue
        definitions = {definition[1]['id']: definition for assembly in attempt['assemblies'] for definition in assembly['definitions']}
        population = Counter()
        for assembly in attempt['assemblies']:
            for ordinal, (attrs, details) in enumerate(assembly['results']):
                definition = definitions[attrs['testId']]
                method = method_identity(definition)
                population[(method, attrs['testName'], attrs['outcome'])] += 1
                case_maps.setdefault(method, []).append(dict(attempt=attempt['label'], ordinal=ordinal,
                    test_id=attrs['testId'], execution_id=attrs['executionId'], name=attrs['testName'], outcome=attrs['outcome']))
        count = 0
        flags = Counter()
        for process in attempt['processes']:
            calls = defaultdict(dict)
            for ordinal, row in enumerate(process['rows']):
                assert row['kind'] not in calls[row['call']]
                calls[row['call']][row['kind']] = row
                calls[row['call']].setdefault('ordinals', []).append(ordinal)
            for call, rows in sorted(calls.items()):
                assert set(rows) == {'begin', 'units', 'end', 'ordinals'}, (attempt['label'], call, set(rows))
                begin, end = rows['begin'], rows['end']
                stack = [frame for frame in begin['frames'] if frame['type'] not in ('MistCallerProbe', 'Mist.Tests.Helpers.StandardModelProbe')]
                immediate = stack[0]
                candidates = [site for site in sites if site['path'] == immediate['path'] and site['line'] == immediate['line']]
                if not candidates:
                    candidates = [site for site in sites if site['path'] == immediate['path'] and site['member'] == immediate['method']]
                if not candidates:
                    # Compiler-generated lazy lambdas carry their enclosing field's source line.
                    candidates = [site for site in sites if site['path'] == immediate['path']]
                assert len(candidates) == 1, (immediate, candidates)
                site = candidates[0]
                tests = [frame['type'] + '.' + frame['method'] for frame in stack
                         if any(attribute['type'] in ('Xunit.FactAttribute', 'Xunit.TheoryAttribute', 'FsCheck.Xunit.PropertyAttribute')
                                for attribute in frame['attributes'])]
                flag = ('statements' if begin['statements'] else 'empty-statements') + '/' + ('types' if begin['extraTypes'] else 'empty-types') + '/' + str(begin['ambientType'])
                flags[flag] += 1
                all_calls.append(dict(attempt=attempt['label'], pid=process['pid'], call=call, site=site,
                    test_methods=tests, statement=begin['statements'], extra_types=begin['extraTypes'],
                    stack=stack, ids={key: value for key, value in end.items() if key.endswith('Id')},
                    ast_ids=rows['units']['astIds'], standard_types=end['standardTypes'], diagnostics=end['diagnostics'],
                    type_count=end['typeCount']))
                count += 1
        summaries.append(dict(label=attempt['label'], exit=attempt['exit'], cases=sum(population.values()),
            outcomes=dict(Counter({outcome: sum(n for (_, _, result), n in population.items() if result == outcome)
                                   for outcome in {key[2] for key in population}})),
            calls=count, flags=dict(flags), elapsed_seconds=attempt['elapsed_seconds'],
            contamination=any(sample['outsiders'] for sample in attempt['samples']) or bool(attempt['before'] or attempt['after']),
            population=sorted([list(key) + [count] for key, count in population.items()])))
    attributed = [call for call in all_calls if call['attempt'] == 'attribution']
    by_site = []
    for site in sites:
        calls = [call for call in attributed if call['site'] == site]
        by_site.append(dict(**site, observed_calls=len(calls), test_methods=sorted({method for call in calls for method in call['test_methods']}),
                            runtime_call_ids=[call['call'] for call in calls]))
    freshness = []
    for attempt in observations['attempts']:
        for process in attempt.get('processes', []):
            calls = [call for call in all_calls if call['attempt'] == attempt['label'] and call['pid'] == process['pid']]
            ast_sequences = {tuple(call['ast_ids']) for call in calls}
            freshness.append(dict(attempt=attempt['label'], pid=process['pid'], calls=len(calls),
                distinct_ast_sequences=len(ast_sequences), ast_counts=sorted({len(ids) for ids in ast_sequences}),
                distinct_ids={key: len({call['ids'][key] for call in calls}) for key in ('modelId', 'providerId', 'standardAssemblyId', 'internerId')},
                standard_type_counts=sorted({len(call['standard_types']) for call in calls}),
                shared_standard_type_ids=[name for name in sorted({row['name'] for call in calls for row in call['standard_types']})
                    if len([row['id'] for call in calls for row in call['standard_types'] if row['name'] == name]) !=
                    len({row['id'] for call in calls for row in call['standard_types'] if row['name'] == name})]))
    ownership = load(BUNDLE / 'ownership.json.gz')
    assert {row['path'] for row in ownership} == {row['path'] for row in source}
    ownership_by_path = {row['path']: row for row in ownership}
    source_by_path = {row['path']: row for row in source}
    for site in by_site:
        members = source_by_path[site['path']]['members']
        consumers = sorted({member['owner'] + '.' + member['name'] for member in members
                            if any(attribute.startswith(('Fact', 'Theory', 'Property')) for attribute in member['attributes'])})
        if site['path'].endswith('ParenthesesMethodBodies.cs'):
            consumers = sorted({method for method in case_maps if method.rsplit('.', 1)[0].endswith(
                ('.AwaitedCallParenthesesTests', '.OperandParenthesesEmissionTests'))})
        if site['path'].endswith('RefinedReturnContractDecisionTests.cs'):
            consumers = sorted({method for method in case_maps if method.rsplit('.', 1)[0].endswith(
                ('.RefinedReferenceContractDecisionTests', '.RefinedReturnDispatchDecisionTests'))})
        site['consumer_case_candidates'] = {method: case_maps.get(method, []) for method in consumers}
        site['ownership'] = ownership_by_path[site['path']]
    for call in all_calls:
        call['active_method_case_candidates'] = {method: case_maps.get(method, []) for method in call['test_methods']}
    historical = load(BUNDLE / 'historical.json.gz')
    populations = [row for row in summaries if 'population' in row]
    reference = historical['historical_populations'][-1]['population']
    preservation = dict(historical_cases=historical['historical_populations'][-1]['cases'],
        all_current_populations_equal_historical=all(row['population'] == reference for row in populations),
        caller_source_changes=historical['caller_source_changes'],
        source_only_properties=[dict(path=row['path'], member=member['name'], attributes=member['attributes'])
            for row in source for member in row['members'] if any(attribute.startswith('Property') for attribute in member['attributes'])])
    observed_labels = sorted({call['attempt'] for call in all_calls})
    input_populations = {label: Counter((call['site']['path'], call['site']['line'], call['statement'], call['extra_types'])
                        for call in all_calls if call['attempt'] == label) for label in observed_labels}
    preservation['observed_input_multisets_equal'] = all(value == input_populations[observed_labels[0]] for value in input_populations.values())
    assert preservation['observed_input_multisets_equal']
    assert preservation['all_current_populations_equal_historical']
    result = dict(schema=1, sites=by_site, cases=case_maps, calls=all_calls, attempts=summaries, freshness=freshness,
                  preservation=preservation)
    save(BUNDLE / 'derived.json.gz', result)
    printable = dict(sites=len(sites), observed_sites=sum(bool(row['observed_calls']) for row in by_site),
                     preservation=preservation, attempts=[{key: value for key, value in row.items() if key != 'population'} for row in summaries], freshness=freshness)
    print(json.dumps(printable, indent=2))
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['census', 'normalize', 'recompute'])
    parser.add_argument('--scratch', type=Path, default=REPO / 'TestResults/caller2496')
    parser.add_argument('--output', type=Path, default=BUNDLE)
    args = parser.parse_args()
    BUNDLE = args.output.resolve()
    BUNDLE.mkdir(parents=True, exist_ok=True)
    if args.mode == 'census':
        census(json.loads((args.scratch / 'source/source-index.json').read_text()))
    elif args.mode == 'normalize':
        normalize(args.scratch)
    else:
        recompute()
