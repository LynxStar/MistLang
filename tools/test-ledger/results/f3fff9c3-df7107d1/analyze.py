#!/usr/bin/env python3
"""Losslessly extract owner JSON/TRX and recompute bounded metadata conclusions."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path
import statistics
import subprocess
import sys
import xml.etree.ElementTree as ET
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
SOURCE = 'f3fff9c39da10980a1a0c39a5585fe5f8cd72afb'
sys.path.insert(0, str(REPO / 'tools/test-ledger'))
from profile_extract import extract, NS, node, expand
from profile_codec import unpack
from census import packed
from capture import digest
from codec import pack as graph_pack, unpack as graph_unpack

def load(path):
    return graph_unpack(json.loads(gzip.decompress(path.read_bytes())))

def save(path, value):
    path.write_bytes(packed(value))

def sha(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(',', ':')).encode()).hexdigest()

def collect(scratch, output):
    output.mkdir(parents=True, exist_ok=True)
    attempts = []
    for path in sorted(scratch.glob('*/attempt.json'), key=lambda p: getattr(p.parent.stat(),'st_birthtime',p.parent.stat().st_ctime)):
        row = json.loads(path.read_text())
        assert json.loads(json.dumps(row)) == row
        row['attemptRaw'] = digest(path)
        if 'ledger' in row:
            ledger = REPO / row['ledger']
            projection, checks = extract(ledger, REPO)
            for assembly, trx in zip(projection['assemblies'], sorted((ledger / 'trx').glob('*.trx'))):
                raw = ET.parse(trx).getroot()
                assert assembly['definitions'] == [node(value) for value in raw.findall('t:TestDefinitions/t:UnitTest', NS)]
                assert assembly['entries'] == [dict(value.attrib) for value in raw.findall('t:TestEntries/t:TestEntry', NS)]
                assert [attrs for attrs, _ in assembly['results']] == [dict(value.attrib) for value in raw.findall('t:Results/t:UnitTestResult', NS)]
            assert all(check[key] for check in checks for key in ('counter_matches', 'all_definitions_resolve',
                'exact_result_attributes', 'exact_definition_nodes', 'outcomes_match'))
            row.update(projection)
            row['validation'] = checks
            row['summary'] = (ledger / 'summary.txt').read_text()
            row['failures'] = (ledger / 'failures.txt').read_text()
            row['ledgerRaw'] = [digest(ledger / name) for name in ('summary.txt', 'failures.txt', 'env.txt', 'test.log') if (ledger / name).exists()]
        row['events'] = []
        for event_path in sorted((path.parent / 'events').glob('*')):
            if event_path.suffix not in ('.json','.jsonl'):
                continue
            raw = [json.loads(line) for line in event_path.read_text().splitlines()] if event_path.suffix == '.jsonl' else json.loads(event_path.read_text())
            assert json.loads(json.dumps(raw)) == raw
            row['events'].append(dict(pid=int(event_path.stem), raw=digest(event_path), rows=raw))
        if (path.parent / 'probe.json').exists():
            raw = json.loads((path.parent / 'probe.json').read_text())
            assert json.loads(json.dumps(raw)) == raw
            row['owner'] = raw
        attempts.append(row)
    patch = scratch / 'patch'
    data = dict(schema='metadata-observations-v1', attempts=attempts,
        patch=json.loads((patch / 'patch.json').read_text()) if patch.exists() else None,
        patchDiff=(patch / 'patch.diff').read_text() if patch.exists() else None,
        extractor={name: digest(REPO / 'tools/test-ledger' / name) for name in ('profile_extract.py', 'profile_codec.py')})
    save(output / 'observations.json.gz', graph_pack(data))
    assert load(output / 'observations.json.gz') == data
    print('PASS: exact JSON roundtrip and every TRX definition/entry/execution attribute/counter/outcome; attempts:', len(attempts))

def method_identity(definition):
    child = next(child for child in definition[3] if child[0] == 'TestMethod')
    return child[1]['className'] + '.' + child[1]['name']

def population(attempt):
    definitions = {definition[1]['id']: definition for assembly in attempt.get('assemblies', []) for definition in assembly['definitions']}
    cases = Counter()
    for assembly in attempt.get('assemblies', []):
        for attrs, _ in assembly['results']:
            cases[(method_identity(definitions[attrs['testId']]), attrs['testName'], attrs['outcome'])] += 1
    return sorted([list(key) + [count] for key, count in cases.items()])

def derive(data):
    attempts = []
    for attempt in data['attempts']:
        summary = {key: attempt.get(key) for key in ('label', 'mode', 'status', 'instrument', 'source', 'exit', 'ledger')}
        summary['busy'] = attempt.get('before', [])
        summary['competition'] = [sample for sample in attempt.get('samples', []) if sample['outsiders']]
        summary['after'] = attempt.get('after', [])
        summary['cases'] = population(attempt)
        summary['caseCount'] = sum(row[-1] for row in summary['cases'])
        phases = Counter()
        callers = Counter()
        builds = []
        projections = []
        providers = []
        input_sets = defaultdict(list)
        for process in attempt['events']:
            rows = sorted(process['rows'], key=lambda r: r['ordinal'])
            by_id = {row['ordinal']: row for row in rows}
            assert len(rows) == len(by_id)
            for row in rows:
                phases[row['phase']] += 1
                call = next((frame for frame in row['callers'] if frame['method'].startswith('Mist.Tests.') and not frame['method'].startswith('Mist.Tests.Backend.AmbientProviderTestHelper.')), None)
                callers[(row['phase'], call['method'] if call else '(no active test owner)', call['file'] if call else None, call['line'] if call else None)] += 1
                if row['parent']:
                    assert by_id[row['parent']]['thread'] == row['thread']
                if row['phase'].endswith('/end'):
                    assert by_id[row['input']['begin']]['phase'] == row['phase'][:-4]
                if row['phase'] == 'construct':
                    providers.append(dict(pid=process['pid'], inputOrdinal=row['ordinal'], **{k:v for k,v in row['input'].items() if k!='assemblies'}, assemblies=[{k:v for k,v in assembly.items() if k!='exported'} for assembly in row['input']['assemblies']]))
                if row['phase'] == 'build':
                    builds.append(dict(pid=process['pid'], ordinal=row['ordinal'], **row['input']))
                if row['phase'] == 'project':
                    item = dict(pid=process['pid'], ordinal=row['ordinal'], parent=row['parent'],
                        nested=bool(row['parent'] and by_id[row['parent']]['phase'] == 'build'), **row['input'])
                    projections.append(item)
                    input_sets[sha(dict(types=row['input']['types'], aliases=[r['key'] for r in row['input']['aliases']]))].append(item)
            for provider in providers:
                if provider['pid'] != process['pid']:
                    continue
                identifier = provider['provider']
                provider['builds'] = sum(r['phase'] == 'build' and r['input']['provider'] == identifier for r in rows)
                provider['disposals'] = sum(r['phase'] == 'dispose' and r['input']['provider'] == identifier for r in rows)
        summary.update(phases=dict(phases), callers=[dict(phase=k[0], caller=k[1], file=k[2], line=k[3], count=v) for k,v in sorted(callers.items(), key=lambda kv: str(kv[0]))],
            providers=providers, builds=builds, projections=projections,
            projectionInputSets=[dict(hash=key, calls=len(items), nested=sum(i['nested'] for i in items),
                types=len(items[0]['types']), aliases=len(items[0]['aliases']),
                assemblies=dict(Counter(t['assembly'] for t in items[0]['types'])),
                distinctResolvers=len({i['resolver'] for i in items}), distinctShells=len({shell['identity'] for i in items for shell in i['shells']})) for key,items in sorted(input_sets.items())])
        if 'owner' in attempt:
            owner = attempt['owner']
            allocations = []
            for name in dict.fromkeys(row['name'] for row in owner['measurements']):
                rows = [row for row in owner['measurements'] if row['name'] == name]
                assert [r['sample'] for r in rows] == [-1,0,1,2,3,4]
                assert all(r['thread'] == owner['ownerThread'] for r in rows)
                valid = rows[1:]
                allocations.append(dict(operation=name, samples=valid, medianBytes=statistics.median(r['bytes'] for r in valid),
                    minBytes=min(r['bytes'] for r in valid), maxBytes=max(r['bytes'] for r in valid),
                    medianMilliseconds=statistics.median(r['ticks'] * 1000 / owner['stopwatchFrequency'] for r in valid)))
            a,b,c = owner['providerCaptures']
            direct = owner['directCaptures']
            summary['ownerSummary'] = dict(allocations=allocations, runtimeReferences=len(owner['runtimeInputs']), sdkReferences=len(owner['sdkInputs']),
                mergedReferences=len(owner['sdkMergedWithDuplicateFixture']),
                providerInputPopulations=[dict(label=r['label'], assemblies=[dict(name=a['assembly'], exported=len(a['exported']),
                    members=sum(len(t['members']) for t in a['exported'])) for a in r['loaded']], beforeTypes=len(r['before']), afterTypes=len(r['output']), hash=r['outputHash']) for r in owner['providerCaptures']],
                equivalentFreshOutputs=a['output'] == b['output'], distinctAdditionalAssemblyOutput=a['output'] != c['output'],
                freshProviderIdentities={key: [r[key] for r in owner['providerCaptures']] for key in ('model','interner','provider','context','resolver')},
                directEquivalentOutputs=all(r['output'] == direct[0]['output'] for r in direct), directPopulation=[dict(metadata=r['metadata'],reverse=r['reverse'],before=len(r['beforeNames']),after=len(r['survivors']),hash=r['outputHash']) for r in direct],
                referenceToolControls=[dict(label=c['label'],hash=c['outputHash'],types=len(c['output']))for c in owner['referenceToolControls']],
                lifetime=owner['lifetime'], factoryControls=owner['factoryControls'], lookupOnly=owner['lookupOnly'])
        attempts.append(summary)
    ledgers = [a for a in attempts if a['caseCount']]
    controls = [a for a in ledgers if not a['instrument']]
    instrumented = [a for a in ledgers if a['instrument']]
    def counter(rows):
        return Counter({tuple(row[:-1]): row[-1] for row in rows})
    union = Counter()
    for attempt in instrumented:
        if attempt['status']=='finished' and all(row[2]=='Passed' for row in attempt['cases']):
            union |= counter(attempt['cases'])
    control_union=Counter()
    for attempt in controls:
        control_union |= counter(attempt['cases'])
    preserved = bool(controls) and control_union==union
    inventory = {}
    inventory_errors = []
    for attempt in data['attempts']:
        for process in attempt['events']:
            for event in process['rows']:
                if event['phase'] != 'construct':
                    continue
                for assembly in event['input']['assemblies']:
                    flavor='runtime' if event['input']['context']==0 else 'metadata'
                    def add(types):
                        for item in types:
                            if 'error' in item:
                                inventory_errors.append(dict(label=attempt['label'], pid=process['pid'], ordinal=event['ordinal'], type=item))
                                continue
                            if 'assembly' in item:
                                key=(item['assembly'],item['mvid'],item['token'],flavor)
                                row=dict(type=item, label=attempt['label'], pid=process['pid'],ordinal=event['ordinal'])
                                if key in inventory:
                                    assert inventory[key]['type'] == item
                                inventory[key]=row
                            add(item.get('nested',[]))
                    add(assembly.get('exported',[]))
    reflection_variants=[]
    variant_lookup=defaultdict(list)
    for full,row in inventory.items():
        variant_lookup[full[:3]].append(row)
    for key,variants in variant_lookup.items():
        if len(variants)>1:
            populations=[Counter((m['kind'],m['token'],m['Name']) for m in row['type']['members']) for row in variants]
            reflection_variants.append(dict(assembly=key[0],mvid=key[1],token=key[2],sameMemberPopulation=all(p==populations[0] for p in populations),variantCount=len(variants)))
    member_coverage=[]
    for attempt in attempts:
        if attempt['instrument'] and attempt['caseCount']:
            rows=[]
            for projection in attempt['projections']:
                for item in projection['types']:
                    key=(item['assembly'],item['mvid'],item['token'])
                    variants=variant_lookup.get(key,[])
                    counts={len(row['type']['members']) for row in variants}
                    found=variants[0] if variants else None
                    rows.append(dict(projection=projection['ordinal'],pid=projection['pid'],key=item['key'],
                        assembly=item['assembly'],mvid=item['mvid'],token=item['token'],
                        memberCount=next(iter(counts)) if len(counts)==1 else None, memberCountVariants=sorted(counts), reflectionVariants=len(variants),
                        input=({key:found[key] for key in ('label','pid','ordinal')} if found else None)))
            member_coverage.append(dict(label=attempt['label'],rows=rows,missing=sum(row['memberCount'] is None for row in rows)))
    selected=[a for a in attempts if a['label'] in ('owning-stream','samples-complete','repeated-complete')]
    totals=Counter()
    for attempt in selected:
        totals.update(attempt['phases'])
    for attempt in attempts:
        for row in attempt['projections']:
            row['typeCount']=len(row.pop('types'))
            row['shellCount']=len(row.pop('shells'))
            row['aliasCount']=len(row.pop('aliases'))
        attempt['timingUsable']=not attempt['competition'] and not attempt['after']
    return dict(schema='metadata-derived-v1', attempts=attempts, memberCoverage=member_coverage,
        memberInventoryErrors=inventory_errors, inventoryTypeCount=len(inventory), reflectionVariants=reflection_variants,
        preservedCaseMultiset=preserved, observedUnionCases=sum(union.values()), decisiveLabels=[a['label'] for a in selected], nativeTotals=dict(totals), source=SOURCE)

def historical(output):
    baseline = REPO / 'tools/test-ledger/results/2f66b1d1-cea02fd4'
    accepted = unpack(expand(load(baseline / 'executions.json.gz')))
    classes = {term.split('~', 1)[1] for term in (BUNDLE / 'control-filter.txt').read_text().strip().split('|')}
    rows = []
    for attempt in accepted:
        original = population(attempt)
        filtered = [row for row in original if row[0].rsplit('.',1)[0] in classes]
        rows.append(dict(label=attempt['label'], cases=filtered, count=sum(r[-1] for r in filtered)))
    changes = []
    for row in load(BUNDLE / 'census.json.gz')['source']:
        process = subprocess.run(['git','show','2f66b1d1:'+row['path']],cwd=REPO,capture_output=True)
        state = 'absent-at-baseline' if process.returncode else ('changed' if hashlib.sha256(process.stdout).hexdigest() != row['sha256'] else 'identical')
        changes.append(dict(path=row['path'],state=state))
    attribution = load(baseline / 'attribution.json.gz')['groups']['probe-active-v3']
    counters = [row for row in attribution['site_counters'] if any(label in row[1] for label in ('AmbientTypeProviderV2.BuildAndRegister','AmbientTypeProviderV2.ProjectTypes','AmbientTypeProviderV2Factory.Create'))]
    save(output / 'historical.json.gz', dict(nativeCounters=counters, frequency=attribution['frequency'], source='2f66b1d1e3f758cd45e3281fde05699789ef8840', checkpoint='9c9f8dee34ee02a30b250b3aecb74d0223ce3651',
        path=str(baseline.relative_to(REPO)), populations=rows, sourceDelta=changes))

if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode',choices=['collect','recompute','historical'])
    parser.add_argument('--scratch',type=Path,default=REPO/'TestResults/metadata2512')
    parser.add_argument('--bundle',type=Path,default=BUNDLE)
    args=parser.parse_args()
    if args.mode == 'collect':
        collect(args.scratch.resolve(),args.bundle.resolve())
    elif args.mode == 'recompute':
        data=derive(load(args.bundle/'observations.json.gz'))
        save(args.bundle/'derived.json.gz',data)
        print(json.dumps({a['label']:dict(status=a['status'],caseCount=a['caseCount'],phases=a['phases'],owner=a.get('ownerSummary')) for a in data['attempts']},indent=2))
    else:
        historical(args.bundle)
