#!/usr/bin/env python3
"""Verify the complete worker checkpoint using Git blobs only, with no raw files."""
import gzip
import hashlib
import json
from pathlib import Path
import re
import statistics
import subprocess
import sys
import types
sys.dont_write_bytecode = True
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
RELATIVE = BUNDLE.relative_to(REPO)
checkpoint = sys.argv[1] if len(sys.argv)>1 else 'HEAD'
BASE = 'e9098e4e533886ceac2b2734c17a5c3422ed6c14'
CANDIDATE = 'd4de5857d542ff24bb602a4bed00a39bf197d536'

def read(path, revision=checkpoint):
    return subprocess.check_output(['git','show',f'{revision}:{path}'],cwd=REPO)

def load(name):
    data=read(RELATIVE/name)
    if name.endswith('.gz'):
        assert data[4:8]==b'\0\0\0\0'
        data=gzip.decompress(data)
    return json.loads(data)

required=('PREDECLARATION.md','NOISE.md','PRESERVATION.md','SCHEMA.md','COMMANDS.md','REPORT.md','candidate-inputs.json',
          'capture.py','noise.py','collect_probes.py','campaign.py','switch.py','proof_capture.py','probe/Program.cs','probe/StandardModelProbe.cs','probe/Probe.csproj',
          'extract.py','analyze.py','verify.py','manifest.py','size.py','manifest.json.gz','checks.json','attempts.json.gz',
          'extraction-validation.json','preservation.json.gz','owner.json.gz','derived.json','exclusions.json','BYTE-INVENTORY.md')
for name in required:
    subprocess.run(['git','ls-files','--error-unmatch',str(RELATIVE/name)],cwd=REPO,check=True,stdout=subprocess.DEVNULL)
    assert read(RELATIVE/name)
manifest=load('manifest.json.gz')
for path,expected in manifest['evidence_files'].items():
    data=read(path)
    assert len(data)==expected['bytes'] and hashlib.sha256(data).hexdigest()==expected['sha256'], path
for path,expected in manifest['source_files'].items():
    data=read(path)
    assert len(data)==expected['bytes'] and hashlib.sha256(data).hexdigest()==expected['sha256'], path
subprocess.run(['git','diff','--exit-code',BASE,checkpoint,'--','Source','Test'],cwd=REPO,check=True)
for name,content in load('candidate-inputs.json').items():
    assert read(name,BASE)==read(name)==content['original'].encode()
    assert read(name,CANDIDATE)==content['candidate'].encode()
validation=load('extraction-validation.json')
assert validation['validated_against_raw']
assert sum(len(v['checks']) for v in validation['validations'])==98
assert all(c[k] for v in validation['validations'] for c in v['checks'] for k in ('counter_matches','all_definitions_resolve','exact_result_attributes','exact_definition_nodes','outcomes_match'))
for name in ('profile_codec','profile_extract'):
    module=types.ModuleType(name);module.__file__=str(REPO/'tools/test-ledger'/f'{name}.py');sys.modules[name]=module
    exec(compile(read(Path('tools/test-ledger')/f'{name}.py'),module.__file__,'exec'),module.__dict__)
expand=sys.modules['profile_extract'].expand
proof=expand(load('preservation.json.gz'))
assert len(proof['rows'])==20 and len(proof['controls'])==5 and proof['freshIdentityCount']==141
assert len(proof['all'])==38 and len(proof['subset'])==33
for row in proof['rows']:
    assert all(row['snapshotsA'][key]==value for key,value in row['snapshotsB'].items())
    assert row['diagnosticsA']==row['diagnosticsB'] and row['analysisA']==row['analysisB']
for control in proof['controls']:
    if control['kind']=='invalid-index':
        assert control['analysisA']==control['analysisB'] and any('MIST0157' in value for value in control['analysisA'])
    else:
        assert control['diagnostics']
owner=expand(load('owner.json.gz'))['owner3']
assert [row['variant'] for row in owner['observations']]==list('ABBAAB')
allocations={variant:[row['allocatedBytes'] for row in owner['observations'] if row['variant']==variant] for variant in ('A','B')}
assert all(len(row['typeNames'])==(78 if row['variant']=='A' else 69) for row in owner['observations'])
assert read(RELATIVE/'analyze.py')==(BUNDLE/'analyze.py').read_bytes(), 'Execute the checkpoint analyzer bytes'
computed=json.loads(subprocess.check_output(['python3',str(BUNDLE/'analyze.py'),checkpoint],cwd=REPO))
assert computed==load('derived.json')
assert computed['full_population_definitions']==21097 and computed['full_population_executions']==21133
assert len(computed['attempts'])==32 and len(computed['pairs'])==6
assert sum(sum(row['outcomes'].values()) for row in computed['attempts'])==507232
noise=json.loads(re.search(r'```json\n(.*?)\n```',read(RELATIVE/'NOISE.md').decode(),re.S)[1])
qualifies={}
for stratum in ('build-inclusive','test-only'):
    pairs=[p for p in computed['pairs'] if p['stratum']==stratum]
    assert len(pairs)==3
    qualifies[stratum]=all(p['saving_seconds']>0 for p in pairs) and statistics.median(p['saving_seconds'] for p in pairs)>noise[stratum]['useful_threshold_seconds']
assert not any(qualifies.values()), 'NoGain/reversion conclusion does not follow'
assert load('checks.json')['format']['exit']==0
size=json.loads(subprocess.check_output(['python3',str(REPO/'tools/test-ledger/profile_size.py'),BASE,checkpoint],cwd=REPO))
assert size['within_budget']
print(json.dumps(dict(checkpoint=subprocess.check_output(['git','rev-parse',checkpoint],cwd=REPO,text=True).strip(),
    tracked_required_files=len(required), raw_assemblies_reconciled=98, ordered_attempts=32, execution_rows=507232,
    full_population_definitions=21097, full_population_executions=21133, matched_pairs=6,
    preservation_cases=20, controls=5, fresh_identities=141, owner_allocations=allocations, result='NoGain; reverted',
    cumulative_unique_blob_bytes=size['cumulative_unique_blob_bytes'], budget=size['budget_bytes'], git_only_recomputation=True),indent=2))
