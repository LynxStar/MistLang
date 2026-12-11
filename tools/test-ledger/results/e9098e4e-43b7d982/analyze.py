#!/usr/bin/env python3
"""Recompute measurements and complete population comparisons from normalized Git inputs."""
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import statistics
import subprocess
import sys
import types
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
RELATIVE = BUNDLE.relative_to(REPO)
checkpoint = sys.argv[1] if len(sys.argv) > 1 else None

def read(path):
    return subprocess.check_output(['git', 'show', f'{checkpoint}:{path}'], cwd=REPO) if checkpoint else (REPO / path).read_bytes()

for name in ('profile_codec', 'profile_extract'):
    module = types.ModuleType(name)
    module.__file__ = str(REPO / 'tools/test-ledger' / (name + '.py'))
    sys.modules[name] = module
    exec(compile(read(Path('tools/test-ledger') / (name + '.py')), module.__file__, 'exec'), module.__dict__)

module = types.ModuleType('candidate_extract')
module.__file__ = str(BUNDLE / 'extract.py')
exec(compile(read(RELATIVE / 'extract.py'), module.__file__, 'exec'), module.__dict__)

package = json.loads(gzip.decompress(read(RELATIVE / 'attempts.json.gz')))
attempts = sys.modules['profile_codec'].unpack(module.restore_execution_ids(sys.modules['profile_extract'].expand(package)))

def population(attempt):
    return Counter((a['assembly'], attrs.get('testId'), attrs.get('testName'), attrs.get('outcome'))
                   for a in attempt.get('assemblies', []) for attrs, _ in a['results'])

def interval_metrics(assembly, class_name=None):
    ids = {}
    for definition in assembly['definitions']:
        method = next((child for child in definition[3] if child[0] == 'TestMethod'), None)
        ids[definition[1]['id']] = method[1].get('className') if method else None
    spans = []
    duration = 0
    count = 0
    for attrs, _ in assembly['results']:
        if class_name is not None and ids.get(attrs.get('testId')) != class_name:
            continue
        count += 1
        elapsed = sys.modules['profile_codec'].duration_ticks(attrs.get('duration', ''))
        if elapsed is not None:
            duration += elapsed
        start = sys.modules['profile_codec'].ticks(attrs.get('startTime', ''))
        end = sys.modules['profile_codec'].ticks(attrs.get('endTime', ''))
        if start and end:
            spans.append((start[0], end[0]))
    events = sorted([(start, 1) for start,end in spans] + [(end, -1) for start,end in spans])
    active = maximum = occupied = 0
    previous = None
    for clock, delta in events:
        if active and previous is not None:
            occupied += clock - previous
        active += delta
        maximum = max(maximum, active)
        previous = clock
    times = assembly.get('times') or {}
    begin = sys.modules['profile_codec'].ticks(times.get('start', ''))
    finish = sys.modules['profile_codec'].ticks(times.get('finish', ''))
    return dict(executions=count, clocks=len(spans), test_duration_work_seconds=duration/10000000,
                test_interval_union_seconds=occupied/10000000, maximum_concurrent_intervals=maximum,
                test_envelope_seconds=(max(end for start,end in spans)-min(start for start,end in spans))/10000000 if spans else None,
                assembly_wall_seconds=(finish[0]-begin[0])/10000000 if begin and finish else None)

full = [a for a in attempts if a.get('command', [None, None])[1] == 'Mist.slnx']
reference = population(full[0]) if full else Counter()
rows = []
for attempt in attempts:
    counts = Counter(attrs.get('outcome') for a in attempt.get('assemblies', []) for attrs, _ in a['results'])
    if attempt.get('command', [None, None])[1] == 'Mist.slnx':
        assert population(attempt) == reference, f"Population/outcome mismatch: {attempt['label']}"
        assert len(attempt['assemblies']) == 4 and not attempt['missing_assemblies']
    rows.append({k: attempt.get(k) for k in ('label', 'variant', 'stratum', 'utc', 'elapsed_seconds', 'exit', 'exclusion', 'ledger')} | {'outcomes': dict(counts), 'assembly_metrics': {a['assembly']: interval_metrics(a) for a in attempt.get('assemblies', [])}, 'affected': [interval_metrics(a, 'Mist.Tests.ProgramAnalysis.IntrinsicIndexDecisionTests') for a in attempt.get('assemblies', []) if a['assembly']=='mist.tests.dll']})

pairs = []
for stratum in ('build-inclusive', 'test-only'):
    for i in range(1, 4):
        selected = [a for a in full if a.get('pair') == i and a['stratum'] == stratum]
        if not selected:
            selected = [a for a in full if a['label'].startswith(('BI' if stratum == 'build-inclusive' else 'TO') + f'-p{i}-') and a.get('exclusion') is None and a.get('exit') == 0]
        if len(selected) != 2:
            continue
        assert [a['variant'] for a in selected] == (['B', 'A'] if i == 2 else ['A', 'B'])
        a = next(a for a in selected if a['variant'] == 'A')
        b = next(a for a in selected if a['variant'] == 'B')
        assert all(a.get('exclusion') is None and a['exit'] == 0 for a in selected)
        delta = a['elapsed_seconds'] - b['elapsed_seconds']
        pairs.append(dict(stratum=stratum, pair=i, baseline=a['elapsed_seconds'], candidate=b['elapsed_seconds'], saving_seconds=delta, saving_percent=100 * delta / a['elapsed_seconds']))

summary = {}
for stratum in ('build-inclusive', 'test-only'):
    selected = [p for p in pairs if p['stratum'] == stratum]
    if selected:
        summary[stratum] = {key: dict(median=statistics.median(p[key] for p in selected), minimum=min(p[key] for p in selected), maximum=max(p[key] for p in selected)) for key in ('baseline', 'candidate', 'saving_seconds', 'saving_percent')}
        summary[stratum]['pairs'] = len(selected)
result = dict(schema=1, attempts=rows, full_population_executions=sum(reference.values()), full_population_definitions=sum(len(a['definitions']) for a in full[0]['assemblies']) if full else 0, full_population_execution_identities=len(reference), pairs=pairs, summary=summary,
              extractor_sha256={name: hashlib.sha256(read(Path('tools/test-ledger') / (name + '.py'))).hexdigest() for name in ('profile_extract', 'profile_codec')})
print(json.dumps(result, indent=2))
