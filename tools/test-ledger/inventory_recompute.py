#!/usr/bin/env python3
"""Recompute the exhaustive MIST-2467 inventory from accepted and new normalized inputs."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import itertools
import json
from pathlib import Path
import re
import subprocess
import sys
sys.dont_write_bytecode = True
from profile_analyze import analyze, counter_attribution, identity, union
from profile_codec import unpack, ticks
from profile_extract import expand

BASE = '9c9f8dee34ee02a30b250b3aecb74d0223ce3651'
ACCEPTED = 'tools/test-ledger/results/2f66b1d1-cea02fd4/'


def accepted(name):
    return json.loads(gzip.decompress(subprocess.check_output(['git', 'show', BASE + ':' + ACCEPTED + name])))


def write(path, value):
    path.write_bytes(gzip.compress(json.dumps(value, sort_keys=True, separators=(',', ':')).encode(), mtime=0))


def compute(bundle):
    attempts = unpack(expand(accepted('executions.json.gz')))
    profile = analyze(attempts)
    attribution = counter_attribution(accepted('attribution.json.gz')['groups']['probe-active-v3'])
    source = json.loads(gzip.decompress((bundle / 'source-index.json.gz').read_bytes()))
    methods = defaultdict(list)
    classes = defaultdict(list)
    for file in source:
        for member in file['members']:
            row = {'path': file['path'], **member}
            if member['kind'] in ('ClassDeclaration', 'RecordDeclaration', 'StructDeclaration'):
                classes[member['owner'] + '.' + member['name']].append(row)
            if member['kind'] == 'MethodDeclaration':
                methods[member['owner'], member['name']].append(row)
    population = []
    baseline = next(a for a in attempts if a['label'] == 'to-3')
    summary = defaultdict(lambda: {'executions': 0, 'definitions': 0, 'classes': set(), 'methods': set(), 'tiers': Counter(), 'kinds': Counter(), 'unmapped': []})
    for assembly in baseline['assemblies']:
        counts = Counter(result[0].get('testId') for result in assembly['results'])
        for definition in assembly['definitions']:
            display, cls, method = identity(definition)
            cls = cls.replace('+', '.')
            declarations = methods.get((cls, method), [])
            attrs = [a for row in declarations + classes.get(cls, []) for a in row['attributes']]
            tier_values = sorted(set(re.findall(r'Trait\("Tier",\s*"([1-6])"\)', '\n'.join(attrs))))
            tier = ','.join(tier_values) or 'unclassified'
            kinds = sorted(set(re.match(r'\w+', a).group() for row in declarations for a in row['attributes'] if re.match(r'(Fact|Theory|Property)\b', a)))
            count = counts[definition[1]['id']]
            row = {'assembly': assembly['assembly'], 'definition_id': definition[1]['id'], 'display': display, 'class': cls,
                   'method': method, 'executions': count, 'tier': tier, 'kinds': kinds,
                   'source': [{'path': d['path'], 'line': d['line']} for d in declarations]}
            population.append(row)
            s = summary[assembly['assembly']]
            s['executions'] += count
            s['definitions'] += 1
            s['classes'].add(cls)
            s['methods'].add((cls, method))
            s['tiers'][tier] += count
            s['kinds'][','.join(kinds) or 'unmapped'] += count
            if not declarations:
                s['unmapped'].append(row)
    for s in summary.values():
        s['classes'] = len(s['classes'])
        s['methods'] = len(s['methods'])
    analyzers = defaultdict(lambda: {'records': 0, 'ticks': 0, 'processes': Counter()})
    for metric in attribution['all_metrics']['analyzer']:
        name, duration = metric['values']
        d = analyzers[name]
        d['records'] += 1
        d['ticks'] += duration
        d['processes'][str(metric['pid'])] += 1
    for name, row in analyzers.items():
        row['kind'] = 'synthetic control' if name in ('First', 'Second', 'Probe') else 'runtime stopwatch'
        row['source'] = [{'path': d['path'], 'line': d['line'], 'calls': d['calls']} for (owner, method), declarations in methods.items() if owner.endswith('.' + name) and method == 'Analyze' for d in declarations]
    class_audit = []
    for (assembly, cls), rows in itertools.groupby(sorted(population, key=lambda r: (r['assembly'], r['class'])), key=lambda r: (r['assembly'], r['class'])):
        rows = list(rows)
        files = sorted({d['path'] for r in rows for d in r['source']})
        class_audit.append({'assembly': assembly, 'class': cls, 'files': files,
                            'source_families': sorted({str(Path(f).parent) for f in files}),
                            'executions': sum(r['executions'] for r in rows), 'definitions': len(rows),
                            'methods': sorted({r['method'] for r in rows}),
                            'tier_executions': dict(Counter({tier: sum(r['executions'] for r in rows if r['tier'] == tier) for tier in {r['tier'] for r in rows}}))})
    metric_distributions = {}
    for name, metrics in attribution['all_metrics'].items():
        if name == 'analyzer':
            continue
        distribution = Counter(json.dumps(m['values'], separators=(',', ':')) for m in metrics)
        metric_distributions[name] = [{'values': json.loads(k), 'count': v} for k, v in sorted(distribution.items())]
    sites = attribution['all_sites']
    lifetimes = {}
    for category, predicate in {
        'constructors': lambda s: s.endswith('.ctor') or s.endswith('.implicit-ctor'),
        'static_initializers': lambda s: '.static-init:' in s,
        'instance_initializers': lambda s: '.instance-init:' in s,
        'dispose': lambda s: '.Dispose' in s,
        'finalize': lambda s: s.endswith('.finalize'),
    }.items():
        selected = [s for s in sites if predicate(s['site'])]
        lifetimes[category] = {'invocations': sum(s['count'] for s in selected), 'observed_sites': len(selected),
                              'sites': selected}
    probe = json.loads(gzip.decompress((bundle / 'roslyn-probe.json.gz').read_bytes()))
    direct_counts = defaultdict(Counter)
    for process in probe['counts']:
        for row in process['rows']:
            path, line, call = row['site'].split(':', 2)
            direct_counts[path][call] += row['count']
    direct_totals = Counter()
    for counts in direct_counts.values():
        direct_totals.update(counts)
    assert dict(direct_totals) == probe['totals']
    baseline_cases = Counter()
    for assembly in baseline['assemblies']:
        definitions = {d[1]['id']: identity(d) for d in assembly['definitions']}
        for result, _ in assembly['results']:
            baseline_cases[(assembly['assembly'], *definitions[result['testId']])] += 1
    probed_cases = Counter()
    for attempt in probe['attempts']:
        for assembly in attempt['assemblies']:
            definitions = {d[1]['id']: identity(d) for d in assembly['definitions']}
            for result, _ in assembly['results']:
                probed_cases[(assembly['assembly'], *definitions[result['testId']])] += 1
    assert not (probed_cases - baseline_cases)
    source_features = []
    for file in source:
        if file['path'].startswith('Source/Mist/'):
            continue
        for member in file['members']:
            relevant = [c for c in member['calls'] if any(t in c['expression'] for t in ('StandardModelProbe', 'CSharpCompilation', 'MetadataReference', 'ParseText', 'Delay', 'Sleep', 'Wait', 'ProgramAnalysisRunner', 'CompilerDriver', 'ProjectTypes', 'BuildAndRegister', 'CreateOver'))]
            if relevant or any('Fixture' in a or 'Collection' in a or 'Property' in a for a in member['attributes']) or member.get('bases'):
                source_features.append({'path': file['path'], **member, 'selected_calls': relevant})
    spawns = []
    for spawn in attribution['all_spawns']:
        arguments = spawn['row'][5]
        site = spawn['row'][1]
        if 'SdkDiscovery' in site:
            purpose = 'SDK enumeration'
        elif 'DotnetRestoreProcess' in site:
            purpose = 'NuGet/reference restore'
        elif 'RepeatedCliInvocationTests' in site:
            purpose = 'repeated CLI lex/pipeline contract'
        elif 'SamplesCompileAndMatchBaseline' in site:
            purpose = 'nested Testing command' if ' test ' in arguments else 'sample CLI runtime'
        elif 'DotnetProcess' in site:
            purpose = 'project reference build/TargetPath' if arguments.startswith(('build ', 'msbuild ')) else 'process contract/version/error'
        else:
            purpose = 'runtime or generated-project build; inspect argument list/source'
        spawns.append({**spawn, 'purpose': purpose})
    gaps = []
    for attempt in attempts:
        intervals = []
        for assembly in attempt['assemblies']:
            times = assembly['times'] or {}
            start, finish = ticks(times.get('start', '')), ticks(times.get('finish', ''))
            if start and finish:
                intervals.append((start[0], finish[0]))
        gaps.append({'attempt': attempt['label'], 'assembly_interval_union_seconds': union(intervals) / 1e7,
                     'wrapper_minus_assembly_union_seconds': attempt['elapsed_seconds'] - union(intervals) / 1e7})
    delta = json.loads(gzip.decompress((bundle / 'main-delta.json.gz').read_bytes()))
    delta_assemblies = [a for attempt in delta['attempts'] for a in attempt['assemblies']]
    delta_count = sum(len(a['results']) for a in delta_assemblies)
    assert delta_count == 10 and all(r[0]['outcome'] == 'Passed' for a in delta_assemblies for r in a['results'])
    delta_population = [{'assembly': a['assembly'], 'identity': identity(d), 'source': [{'path': row['path'], 'line': row['line']} for row in methods[identity(d)[1], identity(d)[2]]]} for a in delta_assemblies for d in a['definitions']]
    result = {'schema': 1, 'accepted_checkpoint': BASE, 'accepted_path': ACCEPTED,
              'population': population, 'assembly_population': dict(summary), 'all_class_spans': profile['all_class_spans'],
              'all_attempts': profile['attempts'], 'strata': profile['strata'],
              'class_audit': class_audit, 'analyzers': dict(sorted(analyzers.items())), 'metric_distributions': metric_distributions,
              'lifetimes': lifetimes, 'source_features': source_features, 'spawns': spawns,
              'spawn_purposes': dict(Counter(s['purpose'] for s in spawns)), 'wrapper_residuals': gaps,
              'observed_source_sites': len(sites), 'completed_scopes': sum(s['count'] for s in sites),
              'source_file_count': len(source), 'current_main_delta': {'source': delta['source'], 'executions': delta_count, 'population': delta_population}, 'direct_roslyn_counts': dict(direct_counts), 'direct_roslyn_totals': dict(direct_totals), 'direct_roslyn_probe_cases': sum(probed_cases.values())}
    write(bundle / 'inventory.json.gz', result)
    families = defaultdict(lambda: {'classes': 0, 'definitions': 0, 'executions': 0, 'duration_work_seconds': 0})
    spans = {(r['assembly'], r['class']): r for r in profile['all_class_spans'] if r['attempt'] == 'to-3'}
    for row in class_audit:
        family = (row['assembly'], min(row['source_families']))
        summary = families[family]
        for key in ('definitions', 'executions'):
            summary[key] += row[key]
        summary['classes'] += 1
        summary['duration_work_seconds'] += spans[row['assembly'], row['class']]['duration_work_seconds']
    lines = ['# Complete source-family census', '',
             'Generated by inventory_recompute.py. Every accepted class is assigned once to its lexically first source directory; partial classes retain all files in inventory.json.gz.class_audit. No class or case is excluded. The join retains each method and runnable tier metadata. Work seconds sum last uninstrumented to-3 case durations; they overlap across classes and assemblies and do not estimate savings. Source-family labels identify owning code areas, not proof of test-tier validity.', '',
             '| Assembly | Source family | Classes | Definitions | Executions | Case work seconds |',
             '|---|---|---:|---:|---:|---:|']
    for (assembly, family), values in sorted(families.items()):
        lines.append(f"| {assembly} | {family} | {values['classes']} | {values['definitions']} | {values['executions']} | {values['duration_work_seconds']:.7f} |")
    lines += ['', 'Current-main supplement: e96cffad89ff93547eb76c90e9b298da4ede3c16 adds CastHiddenPurityDecisionTests in Test/Mist.Tests/ProgramAnalysis, one class/four methods/ten definitions/ten passing Tier 1 executions. It is separately retained in main-delta.json.gz; no accepted baseline timing is assigned to it. Expected union is 1,558 classes, 20,956 definitions and 20,992 executions, not a freshly profiled full-suite claim.']
    (bundle / 'FAMILIES.md').write_text('\n'.join(lines) + '\n')
    print(json.dumps({k: result[k] for k in ('assembly_population', 'spawn_purposes', 'observed_source_sites', 'completed_scopes', 'source_file_count')}, indent=2))
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path)
    compute(parser.parse_args().bundle)
