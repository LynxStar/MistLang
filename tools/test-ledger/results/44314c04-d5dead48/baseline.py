#!/usr/bin/env python3
"""Reconcile current callers with the exact accepted historical population."""
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
sys.path.insert(0, str(REPO / 'tools/test-ledger'))
from profile_extract import expand
from profile_codec import unpack
from probe import save
from analyze import method_identity, load

profile = REPO / 'tools/test-ledger/results/2f66b1d1-cea02fd4'
accepted = unpack(expand(load(profile / 'executions.json.gz')))
source = load(BUNDLE / 'source.json.gz')
classes = {term.split('~', 1)[1] for term in (BUNDLE / 'filter.txt').read_text().strip().split('|')}
rows = []
for attempt in accepted:
    cases = Counter()
    for assembly in attempt['assemblies']:
        definitions = {definition[1]['id']: definition for definition in assembly['definitions']}
        for attrs, _ in assembly['results']:
            method = method_identity(definitions[attrs['testId']])
            if method.rsplit('.', 1)[0] in classes:
                cases[(method, attrs['testName'], attrs['outcome'])] += 1
    rows.append(dict(label=attempt['label'], cases=sum(cases.values()), population=sorted([list(key)+[count] for key,count in cases.items()])))
changes = []
for row in source:
    before = subprocess.check_output(['git','show','2f66b1d1:'+row['path']], cwd=REPO)
    if hashlib.sha256(before).hexdigest() != row['sha256']:
        changes.append(row['path'])
attribution = load(profile / 'attribution.json.gz')
counters = [dict(attempt=label, row=row, frequency=group['frequency']) for label, group in attribution['groups'].items()
            for row in group['site_counters'] if 'StandardModelProbe.Build' in row[1]]
result = dict(schema=1, references=dict(source='2f66b1d1e3f758cd45e3281fde05699789ef8840',
    checkpoint='9c9f8dee34ee02a30b250b3aecb74d0223ce3651', paths=[str(p.relative_to(REPO)) for p in (profile/'executions.json.gz',profile/'attribution.json.gz')]),
    caller_source_changes=changes,historical_populations=rows,standard_build_counters=counters)
save(BUNDLE / 'historical.json.gz', result)
print(json.dumps(dict(caller_source_changes=changes,populations=[dict(label=r['label'],cases=r['cases']) for r in rows],counters=counters),indent=2))
