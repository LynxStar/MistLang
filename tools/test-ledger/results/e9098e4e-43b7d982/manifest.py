#!/usr/bin/env python3
"""Allowlisted source/config/tool/evidence inventory; no environment or process dumps."""
import gzip
import hashlib
import json
import os
from pathlib import Path
import platform
import subprocess
import sys
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
os.chdir(REPO)

def command(args):
    return subprocess.check_output(args, text=True).strip()

def digest(path):
    data = path.read_bytes()
    return dict(bytes=len(data), sha256=hashlib.sha256(data).hexdigest())

files = command(['git','ls-files','--','Source','Test','Mist.slnx','Directory.Build.props','Directory.Build.targets','.editorconfig']).splitlines()
source_files = {name:digest(Path(name)) for name in files if Path(name).is_file()}
inputs = [p for p in sorted(BUNDLE.rglob('*')) if p.is_file() and not any(part in ('bin','obj','__pycache__') for part in p.parts) and p.name not in ('manifest.json.gz','BYTE-INVENTORY.md')]
config_files = [p for pattern in ('Test/*/bin/Debug/net10.0/*.runtimeconfig.json','Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/*.runtimeconfig.json') for p in sorted(REPO.glob(pattern))]
manifest = dict(schema=1, task='MIST-2527', run='43b7d982-e8eb-4876-b21b-3e8e450f8e2a', session='36020686-f0af-480e-ba4d-96b7cef23f5b',
    mode='measured-helper-candidate-v1', native='opportunity-fresh-standard-models-test-inputs', nativeId='c0ae3545-a3c2-43b7-8d33-9bed7d3d96d1',
    base='e9098e4e533886ceac2b2734c17a5c3422ed6c14', candidate='d4de5857d542ff24bb602a4bed00a39bf197d536',
    source_checkpoint=command(['git','rev-parse','HEAD']), origin_main_at_start=command(['git','rev-parse','origin/main']),
    destination='origin refs/heads/main; publication belongs only to deliver',
    storm=command(['git','submodule','status']), storm_dirty=command(['git','-C','Source/Storm.SourceGenerator','status','--porcelain']),
    restored_source_test_diff=command(['git','diff','e9098e4e533886ceac2b2734c17a5c3422ed6c14','--','Source','Test']),
    caller_source_delta=command(['git','diff','--name-status','44314c04628c6b68864c4110b6f78a50319fc22d','e9098e4e533886ceac2b2734c17a5c3422ed6c14','--','Source','Test','Mist.slnx']),
    host=dict(platform=platform.platform(), machine=platform.machine(), processors=os.cpu_count(),
              memory_bytes=command(['sysctl','-n','hw.memsize']), cpu_brand=command(['sysctl','-n','machdep.cpu.brand_string'])),
    sdk=command(['/Users/lynxstar/.dotnet/dotnet','--version']), runtimes=command(['/Users/lynxstar/.dotnet/dotnet','--list-runtimes']),
    python=platform.python_version(), runtime_configs={str(p.relative_to(REPO)):json.loads(p.read_text()) for p in config_files},
    environment={key:os.environ.get(key) for key in ('DOTNET_GCServer','DOTNET_TieredCompilation','DOTNET_TieredPGO','COMPlus_gcServer','DOTNET_GCHeapHardLimit','MIST_PROFILE_ACTIVE','MIST_PROFILE_DIR')},
    enforced_child_environment=dict(DOTNET_USE_POLLING_FILE_WATCHER='1',MSBUILDDISABLENODEREUSE='1'),
    source_files=source_files, evidence_files={str(p.relative_to(REPO)):digest(p) for p in inputs},
    normalizer='extract.py normalization_schema=2; accepted projection schema 1 / relational schema 4',
    raw_provenance='Every ordered attempt retains path/bytes/SHA-256 of each raw ledger input or decisive probe. Original raw bytes stay ignored; complete normalized inputs are durable.',
    historical_reuse=[dict(commit='145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2',path='tools/test-ledger/results/44314c04-d5dead48/',scope='Caller/source ownership and freshness attribution only'),dict(commit='9c9f8dee34ee02a30b250b3aecb74d0223ce3651',path='tools/test-ledger/results/2f66b1d1-cea02fd4/',scope='Historical broad attribution/overhead/GC/process context only; no elapsed saving inference')])
assert not manifest['restored_source_test_diff'] and not manifest['storm_dirty']
(BUNDLE/'manifest.json.gz').write_bytes(gzip.compress(json.dumps(manifest,sort_keys=True,separators=(',',':')).encode(),mtime=0))
print(json.dumps(dict(source_files=len(source_files), evidence_files=len(inputs), manifest_bytes=(BUNDLE/'manifest.json.gz').stat().st_size)))
