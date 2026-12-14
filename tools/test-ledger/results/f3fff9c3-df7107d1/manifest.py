#!/usr/bin/env python3
"""Record allowlisted source, dependency, configuration and evidence identities."""
import gzip
import hashlib
import json
from pathlib import Path
import platform
import subprocess
import sys
sys.dont_write_bytecode=True
from census import packed
from analyze import load, SOURCE
from capture import digest

BUNDLE=Path(__file__).resolve().parent
REPO=BUNDLE.parents[3]


def main():
    inputs=[]
    names=subprocess.check_output(['git','ls-files','Source/Standard','samples'],cwd=REPO,text=True).splitlines()
    names += ['Mist.slnx','.editorconfig','Source/Mist/Mist.csproj','Source/Mist.CLI/Mist.CLI.csproj',
        'Test/Mist.Tests/Mist.Tests.csproj','Test/Mist.Tests.InteropFixtures/Mist.Tests.InteropFixtures.csproj',
        'tools/test-ledger/profile_extract.py','tools/test-ledger/profile_codec.py','tools/test-ledger/run.sh']
    for name in sorted(set(names)):
        path=REPO/name
        if path.is_file():
            inputs.append(digest(path))
    restored=[]
    for row in load(BUNDLE/'census.json.gz')['source']:
        current=digest(REPO/row['path'])
        assert current['sha256']==row['sha256']
        restored.append(current)
    observations=load(BUNDLE/'observations.json.gz')
    build_checks=[]
    for attempt in observations['attempts']:
        build_checks.append({key:attempt.get(key) for key in ('label','status','exit','preparations','sdkVersion','platform','environment','binaries','harnessSources','transcript','transcriptRaw')})
    raw=[]
    def visit(value):
        if isinstance(value,dict):
            if all(k in value for k in ('path','bytes','sha256')):
                raw.append({k:value[k] for k in ('path','bytes','sha256')})
            else:
                for item in value.values():visit(item)
        elif isinstance(value,list):
            for item in value:visit(item)
    visit(observations)
    files=[digest(p) for p in sorted(BUNDLE.rglob('*')) if p.is_file() and 'bin' not in p.parts and 'obj' not in p.parts and '__pycache__' not in p.parts and p.name not in ('manifest.json.gz','BYTE-INVENTORY.md')]
    value=dict(schema='metadata-manifest-v1', task='MIST-2512',run='df7107d1-493d-4c9d-8255-d421515981e5',session='6ac7b93e-49a8-4249-aab6-69ba9cd3e213',
        mode='phase-ownership-v1',nativeKeys=['opportunity-metadata-provider-loading-tests','opportunity-metadata-type-projection-tests'],
        source=SOURCE, destination='origin refs/heads/main', baselineSource='2f66b1d1e3f758cd45e3281fde05699789ef8840',
        baselineCheckpoint='9c9f8dee34ee02a30b250b3aecb74d0223ce3651',baselinePath='tools/test-ledger/results/2f66b1d1-cea02fd4/',
        acceptedInventory='e46ddd5777a9901026bde8fe317607fa295f9872:tools/test-ledger/results/9c9f8dee-f3717105/',
        acceptedCallerAudit='145ebc6f58e9cda49c879d18ea6b5bdf0f0b79f2:tools/test-ledger/results/44314c04-d5dead48/',
        candidate=None, retainedOptimization=False, revertedSource=SOURCE,
        submodule=subprocess.check_output(['git','submodule','status'],cwd=REPO,text=True).strip(),
        submoduleClean=subprocess.run(['git','-C','Source/Storm.SourceGenerator','diff','--exit-code'],cwd=REPO,capture_output=True).returncode==0,
        sourceClean=subprocess.run(['git','diff','--exit-code','--','Source','Test','samples'],cwd=REPO,capture_output=True).returncode==0,
        python=sys.version,platform=dict(system=platform.system(),release=platform.release(),machine=platform.machine(),cpus=__import__('os').cpu_count()),
        configurationAndSampleInputs=inputs, restoredSource=restored,checks=build_checks,rawProvenance=raw,retainedInputs=files,
        attachments=[],storageLimitBytes=8388608,
        limits=['Representative owner-thread allocation/GC/tick observations are not elapsed savings.',
            'No retained production/test/Storm/dependency optimization; no full-suite reprofile.',
            'Raw provenance hashes do not promise durable access to original XML/JSON/log bytes.',
            'Fixture events lack exact active theory-case identity; caller ambiguity is retained.'])
    assert value['sourceClean'] and value['submoduleClean']
    (BUNDLE/'manifest.json.gz').write_bytes(packed(value))
    print('PASS: source/dependency restoration, allowlisted manifest, input/config/sample/script/binary/raw identities')

if __name__=='__main__':main()
